using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Scheduling;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>The nightly memory check against a fake proxy that keeps notes per store like the real one.</summary>
public class MemoryCheckTests
{
    private const string Today = "2026-12-06";
    private const string Maxime = "c16df7175a0a4188bf51028bdbc0d729";

    /// <summary>A proxy: answers maintenance requests from in-memory stores, and the review request with <see cref="Review"/>.</summary>
    private sealed class Proxy
    {
        public Dictionary<string, List<MemoryNote>> Stores { get; } = [];
        public Func<string?, string> Review { get; set; } = _ => """{"add": [], "remove": [], "comment": ""}""";
        public bool Down { get; set; }
        public List<FakeRequest> Reviews { get; } = [];
        public int MaintainCalls { get; private set; }

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this)
            {
                if (Down) return Task.FromResult(Json(HttpStatusCode.BadGateway, "{}"));
                var store = req.Header(MemoryHeaders.Speaker) ?? "";
                if (req.Header(MemoryHeaders.Maintain) is not { } op)
                {
                    Reviews.Add(req);
                    return Task.FromResult(Completion(Review(req.Header(MemoryHeaders.Speaker))));
                }
                MaintainCalls++;
                var notes = Stores.TryGetValue(store, out var n) ? n : Stores[store] = [];
                var argument = JsonNode.Parse(req.Json["messages"]!.AsArray().Last()!["content"]!.GetValue<string>())!.AsObject();
                object answer = op switch
                {
                    "list" => new { notes = notes.Select(x => new { id = x.Id, text = x.Text, date = x.Date }) },
                    "add" => AddNote(notes, argument["text"]!.GetValue<string>()),
                    "delete" => notes.RemoveAll(x => x.Id == argument["id"]!.GetValue<string>()) > 0 ? new { deleted = true } : new { deleted = false },
                    _ => new { error = "unknown" },
                };
                return Task.FromResult(Completion(JsonSerializer.Serialize(answer)));
            }
        });

        private static object AddNote(List<MemoryNote> notes, string text)
        {
            notes.Add(new MemoryNote(Guid.NewGuid().ToString("N"), text, Today));
            return new { added = true };
        }

        public void Seed(string? store, string id, string text, string date = Today) =>
            (Stores.TryGetValue(store ?? "", out var n) ? n : Stores[store ?? ""] = []).Add(new MemoryNote(id, text, date));
    }

    private static MemoryCheck Check(Proxy proxy)
    {
        var llm = new LiteLlmClient(new HttpClient(proxy.Handler), "http://llm:4000/v1", "sk");
        return new MemoryCheck(new MemoryMaintenanceClient(llm, "big"), llm, "big");
    }

    private static DayExchange Said(string? store, string question) => new(store, question, null, new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));

    private static readonly DateTime Day = new(2026, 12, 6);

    private static Task<MemoryCheckResult> Run(Proxy p, params DayExchange[] exchanges) =>
        Check(p).RunAsync(exchanges, Day, s => s ?? "François", default);

    [Fact]
    public async Task A_fact_said_today_and_missing_is_added_to_that_person_s_store()
    {
        var p = new Proxy { Review = _ => """{"add": ["The user's dog is called Pistache"], "remove": [], "comment": "x"}""" };
        var result = await Run(p, Said(Maxime, "Mon chien s'appelle Pistache."));
        Assert.Equal(["The user's dog is called Pistache"], p.Stores[Maxime].Select(n => n.Text));
        Assert.False(p.Stores.ContainsKey(""));
        Assert.Equal(1, result.Changes);
        Assert.Contains("ajouté : The user's dog is called Pistache", result.Report);
        Assert.Contains("**" + Maxime + "**", result.Report);
    }

    [Fact]
    public async Task Noise_noted_today_is_removed_and_an_old_note_is_kept()
    {
        var p = new Proxy { Review = _ => """{"add": [], "remove": [{"id": "noise", "reason": "question"}, {"id": "old", "reason": "?"}], "comment": ""}""" };
        p.Seed(null, "noise", "The user asked what time it is");
        p.Seed(null, "old", "The user lives in Québec", date: "2026-11-02");
        var result = await Run(p, Said(null, "Quelle heure est-il ?"));
        Assert.Equal(["old"], p.Stores[""].Select(n => n.Id));
        Assert.Contains("retiré : The user asked what time it is", result.Report);
    }

    [Fact]
    public async Task A_fact_already_in_the_store_is_not_added_again_whatever_its_wording()
    {
        var p = new Proxy { Review = _ => """{"add": ["The user's dog is called Pistache!", "Pistache is the dog"], "remove": [], "comment": ""}""" };
        p.Seed(Maxime, "a", "Maxime's dog is called Pistache");
        p.Seed(Maxime, "b", "The user's dog is called pistache", date: "2026-11-01");
        var result = await Run(p, Said(Maxime, "Pistache, mon chien."));
        Assert.Equal(["Pistache is the dog"], result.Stores.Single().Added);
    }

    [Fact]
    public async Task Changes_are_capped_per_store()
    {
        var facts = string.Join(",", Enumerable.Range(1, 30).Select(i => $"\"The user likes thing number {i}\""));
        var p = new Proxy { Review = _ => $$"""{"add": [{{facts}}], "remove": [], "comment": ""}""" };
        var result = await Run(p, Said(null, "J'aime plein de choses."));
        Assert.Equal(MemoryCheck.MaxChangesPerStore, result.Changes);
    }

    [Fact]
    public async Task Nobody_spoke_means_no_call_at_all()
    {
        var p = new Proxy();
        var result = await Run(p);
        Assert.Equal(0, p.MaintainCalls);
        Assert.Empty(p.Reviews);
        Assert.Contains("rien à vérifier", result.Report);
        Assert.False(result.Failed);
    }

    [Fact]
    public async Task Memory_unreachable_changes_nothing_and_is_reported_as_failed()
    {
        var p = new Proxy { Down = true };
        var result = await Run(p, Said(null, "Je m'appelle François."));
        Assert.True(result.Failed);
        Assert.Equal(0, result.Changes);
        Assert.Contains("Échec", result.Report);
    }

    [Fact]
    public async Task A_reply_that_is_not_json_changes_nothing()
    {
        var p = new Proxy { Review = _ => "Je ne sais pas." };
        p.Seed(null, "n", "The user asked something");
        var result = await Run(p, Said(null, "Bonjour"));
        Assert.True(result.Failed);
        Assert.Single(p.Stores[""]);
    }

    [Fact]
    public async Task Each_store_is_reviewed_alone_with_only_its_own_questions_and_the_review_keeps_no_memory()
    {
        var p = new Proxy();
        await Run(p, Said(null, "Question de Francois"), Said(Maxime, "Question de Maxime"));
        Assert.Equal(2, p.Reviews.Count);
        var review = p.Reviews.Single(r => r.Body.Contains("Question de Maxime"));
        Assert.Contains("Question de Maxime", review.Body);
        Assert.DoesNotContain("Question de Francois", review.Body);
        Assert.All(p.Reviews, r => Assert.Equal("1", r.Header(MemoryHeaders.Skip)));
        Assert.Contains("Question de Francois", p.Reviews.Single(r => !r.Body.Contains("Question de Maxime")).Body);
    }

    [Fact]
    public void The_day_is_collected_without_control_questions_empty_ones_other_days_and_the_tasks_conversation()
    {
        SavedEntry Entry(string? q, DateTimeOffset at, bool control = false, string? store = null) => new()
        {
            Kind = SavedEntry.ExchangeKind, Question = q, Time = at, FromControl = control,
            Stats = new MessageStats(Server: new AnswerStats { MemorySpeaker = store }),
        };
        var noon = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var chat = new SavedConversation
        {
            Id = "c1", Entries =
            [
                Entry("Bonjour", noon), Entry("Du pilote", noon, control: true), Entry("  ", noon), Entry("Hier", noon.AddDays(-1)),
                Entry("Maxime ici", noon.AddHours(1), store: Maxime),
            ],
        };
        var tasks = new SavedConversation { Id = "tasks", Entries = [Entry("Une tâche", noon)] };
        var day = MemoryCheck.Collect([chat, tasks], Day, TimeZoneInfo.Utc, "tasks");
        Assert.Equal(["Bonjour", "Maxime ici"], day.Select(d => d.Question));
        Assert.Equal([null, Maxime], day.Select(d => d.Store));
    }

    [Fact]
    public void Normalize_ignores_case_accents_punctuation_and_a_leading_the_user()
    {
        Assert.Equal(MemoryCheck.Normalize("The user's café is Léa!"), MemoryCheck.Normalize("the USER's cafe is lea"));
        Assert.Equal("likes tea", MemoryCheck.Normalize("The user likes tea."));
    }

    // ---- instruction tasks

    [Fact]
    public async Task An_instruction_is_answered_like_a_question_and_stores_nothing()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big" });
        var requests = new List<FakeRequest>();
        var handler = new FakeHandler((req, _) =>
        {
            lock (requests) requests.Add(req);
            return Task.FromResult(req.IsStream
                ? Stream(new ScriptedStream(Sse(["Voici ton résumé. ", "Bonne soirée."])))
                : Completion("NON"));
        });
        var pipeline = new AnswerPipeline(new LiteLlmClient(new HttpClient(handler), s.LiteLlmBaseUrl, ""), s, null);
        var task = new ScheduledTask
        {
            Id = "t1", Name = "Résumé", Kind = ScheduledTask.InstructionKind, Instruction = "Résume ma journée.",
            Schedule = TaskSchedule.Daily("22:00"), Created = Day,
        };
        var request = InstructionRun.Request(task, null, relay: true, webSearch: true, browsePages: false, notebooks: false);
        Assert.True(request.AutoSearch);
        Assert.True(request.StoreNothing);
        Assert.Null(request.History);
        Assert.Equal("Résume ma journée.", request.QuestionText);

        var answer = await InstructionRun.AnswerAsync(pipeline, request, default);
        Assert.Equal("Voici ton résumé. Bonne soirée.", answer);
        var streams = requests.Where(r => r.IsStream).ToList();
        Assert.NotEmpty(streams);
        Assert.All(streams, r => Assert.Equal("1", r.Header(MemoryHeaders.Readonly)));
    }
}

/// <summary>Running a task, the « Tâches » conversation and what is said about a result.</summary>
public class TaskRunTests
{
    private static readonly DateTime Night = new(2026, 12, 6, 23, 30, 0);

    private static ScheduledTask Instruction(string name = "Météo") => new()
    {
        Id = "t", Name = name, Kind = ScheduledTask.InstructionKind, Instruction = "Quel temps ?", Schedule = TaskSchedule.Daily("07:00"), Created = Night,
    };

    private static TaskExecutor Executor(Func<ScheduledTask, CancellationToken, Task<string>> instruct, Func<DateTime, IReadOnlyList<DayExchange>>? day = null)
    {
        var handler = new Fakes.FakeHandler((_, _) => Task.FromResult(Fakes.Responses.Completion("""{"add": ["The user has a cat"], "remove": [], "comment": ""}""")));
        var llm = new Core.Llm.LiteLlmClient(new HttpClient(handler), "http://llm/v1", "k");
        var check = new MemoryCheck(new MemoryMaintenanceClient(llm, "big"), llm, "big");
        return new TaskExecutor(check, day ?? (_ => []), instruct, s => s ?? "François", new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(Night, TimeSpan.Zero)));
    }

    [Fact]
    public async Task An_instruction_run_gives_the_answer_and_a_short_summary()
    {
        var run = await Executor((_, _) => Task.FromResult("Il fait beau. " + new string('x', 400))).RunAsync(Instruction(), null, default);
        Assert.Equal(RunOutcome.Ok, run.Outcome);
        Assert.StartsWith("Il fait beau.", run.Result);
        Assert.True(run.Summary.Length <= TaskExecutor.SummaryMaxChars + 1);
        Assert.Equal("Il fait beau.", run.Summary[..13]);
    }

    [Fact]
    public async Task A_failing_instruction_is_a_failed_run_not_an_exception()
    {
        var run = await Executor((_, _) => throw new Core.Llm.ModelException("LiteLLM injoignable")).RunAsync(Instruction(), null, default);
        Assert.Equal(RunOutcome.Failed, run.Outcome);
        Assert.Contains("injoignable", run.Result);
        Assert.Contains("a échoué", run.Summary);
    }

    [Fact]
    public async Task The_memory_check_reviews_the_day_that_was_due_not_today()
    {
        DateTime? asked = null;
        var executor = Executor((_, _) => Task.FromResult(""), d => { asked = d; return []; });
        var check = ScheduledTask.NewMemoryCheck(Night);
        var run = await executor.RunAsync(check, new DateTime(2026, 12, 4, 23, 30, 0), default);
        Assert.Equal(new DateTime(2026, 12, 4), asked);
        Assert.Equal(RunOutcome.Ok, run.Outcome);
        Assert.Contains("aucune conversation", run.Summary);
    }

    [Fact]
    public void The_check_summary_counts_what_was_added_and_removed()
    {
        StoreOutcome Store(int added, int removed) => new(null, [.. Enumerable.Repeat("a", added)], [.. Enumerable.Repeat("r", removed)], null);
        Assert.Equal("j'ai vérifié la mémoire : tout était en ordre.", new MemoryCheckResult("", [Store(0, 0)]).Summary);
        Assert.Equal("j'ai vérifié la mémoire : une note ajoutée, 2 notes retirées.", new MemoryCheckResult("", [Store(1, 1), Store(0, 1)]).Summary);
        Assert.Equal("je n'ai pas pu vérifier la mémoire.", new MemoryCheckResult("", [new StoreOutcome(null, [], [], "x")]).Summary);
    }

    [Fact]
    public void The_tasks_conversation_is_created_on_first_result_and_keeps_its_title()
    {
        var library = new ConversationLibrary(null, new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(Night, TimeSpan.Zero)));
        var first = library.AppendEntry(ConversationLibrary.TasksConversationId, ConversationLibrary.TasksTitle,
            new SavedEntry { Kind = SavedEntry.ExchangeKind, Question = "Météo — 23:30", Answer = "Il fait beau." });
        var second = library.AppendEntry(ConversationLibrary.TasksConversationId, ConversationLibrary.TasksTitle,
            new SavedEntry { Kind = SavedEntry.ExchangeKind, Question = "Autre", Answer = "ok" });
        Assert.Equal(1, first.Number);
        Assert.Equal(2, second.Number);
        var item = Assert.Single(library.Items);
        Assert.Equal("Tâches", item.Title);
        Assert.Equal(2, item.ExchangeCount);
        Assert.False(library.IsCurrent(ConversationLibrary.TasksConversationId));
    }

    [Fact]
    public void Results_are_worded_by_when_they_ran()
    {
        var morning = new DateTime(2026, 12, 7, 8, 0, 0);
        Assert.Equal("Cette nuit", TaskDelivery.When(Night, morning));
        Assert.Equal("Tout à l'heure", TaskDelivery.When(new DateTime(2026, 12, 7, 7, 0, 0), morning));
        Assert.Equal("Hier", TaskDelivery.When(new DateTime(2026, 12, 6, 15, 0, 0), morning));
        Assert.Equal("Le 01/12", TaskDelivery.When(new DateTime(2026, 12, 1, 15, 0, 0), morning));
        var unread = new[]
        {
            new UnreadResult("memory-check", "Vérifier la mémoire", null, "j'ai vérifié la mémoire : une note ajoutée.", Night),
            new UnreadResult("t", "Météo", null, "la tâche « Météo » est terminée : Il fait beau.", new DateTime(2026, 12, 7, 7, 0, 0)),
        };
        Assert.Equal("Cette nuit, j'ai vérifié la mémoire : une note ajoutée. Tout à l'heure, la tâche « Météo » est terminée : Il fait beau.",
            TaskDelivery.UnreadSentence(unread, morning));
        Assert.Null(TaskDelivery.UnreadSentence([], morning));
    }
}

/// <summary>Creating a task by voice: what looks like a request, how the model's JSON is read, and the oui / non reply.</summary>
public class TaskRequestTests
{
    [Theory]
    [InlineData("Chaque soir à 22 h, résume-moi ma journée.", true)]
    [InlineData("Tous les lundis à 8 h, rappelle-moi de sortir les poubelles.", true)]
    [InlineData("Rappelle-moi d'appeler Maxime demain.", true)]
    [InlineData("Quelle heure est-il à Tokyo ?", false)]
    [InlineData("Raconte-moi une histoire.", false)]
    public void Only_sentences_that_may_ask_for_a_schedule_are_sent_to_the_model(string said, bool expected) =>
        Assert.Equal(expected, TaskRequests.LooksScheduled(said));

    [Theory]
    [InlineData("Oui.", Confirmation.Yes)]
    [InlineData("oui, vas-y", Confirmation.Yes)]
    [InlineData("D'accord !", Confirmation.Yes)]
    [InlineData("Non, laisse tomber.", Confirmation.No)]
    [InlineData("Annule", Confirmation.No)]
    [InlineData("Quelle heure est-il ?", Confirmation.Other)]
    public void The_reply_is_yes_no_or_something_else(string reply, Confirmation expected) =>
        Assert.Equal(expected, TaskRequests.Confirm(reply));

    [Fact]
    public void A_task_in_the_model_s_json_becomes_a_proposal_that_is_repeated()
    {
        var fenced = "```json\n{\"task\": true, \"name\": \"Résumé de ma journée\", \"instruction\": \"Résume-moi ma journée.\", \"kind\": \"daily\", \"time\": \"22:00\", \"missing\": false}\n```";
        var reading = TaskRequests.Parse(fenced);
        var proposal = Assert.IsType<TaskProposal>(reading!.Proposal);
        Assert.Equal(TaskSchedule.Daily("22:00"), proposal.Schedule);
        Assert.Equal("Je programme « Résumé de ma journée », chaque jour à 22 h. D'accord ?", TaskRequests.Repeat(proposal));
    }

    [Fact]
    public void Days_and_hours_are_read_and_a_bad_schedule_asks_when_instead_of_creating()
    {
        var weekly = TaskRequests.Parse("""{"task": true, "name": "Poubelles", "instruction": "Rappelle-moi de sortir les poubelles.", "kind": "weekdays", "time": "08:00", "days": ["mon"]}""");
        Assert.Equal(TaskSchedule.OnDays("08:00", "mon"), weekly!.Proposal!.Schedule);

        Assert.Equal(TaskRequests.AskWhen, TaskRequests.Parse("""{"task": true, "missing": true}""")!.Ask);
        Assert.Equal(TaskRequests.AskWhen, TaskRequests.Parse("""{"task": true, "name": "x", "instruction": "y", "kind": "weekdays", "time": "08:00", "days": []}""")!.Ask);
        Assert.Equal(TaskRequests.AskWhen, TaskRequests.Parse("""{"task": true, "name": "x", "instruction": "y", "kind": "daily", "time": "25:99"}""")!.Ask);
    }

    [Theory]
    [InlineData("""{"task": false}""")]
    [InlineData("Je ne sais pas.")]
    [InlineData("")]
    public void Anything_that_is_not_a_task_gives_nothing(string reply) => Assert.Null(TaskRequests.Parse(reply));
}
