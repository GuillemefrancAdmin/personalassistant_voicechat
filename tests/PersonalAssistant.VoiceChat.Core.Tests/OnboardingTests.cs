using System.Text.Json;
using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Onboarding;
using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>The spoken onboarding (add-voice-onboarding): the flow, its three steps and the words that steer it.</summary>
public sealed class OnboardingTests
{
    private sealed class FakeHost : IOnboardingHost
    {
        public AssistantIdentity Identity { get; set; } = new("Georges", Sexes.Man, "Your character: warm.", true);
        public IReadOnlyList<VoiceOption> Voices { get; set; } = [new("v1", "female-standard"), new("v2", "Male-standard")];
        public bool CommandsAvailable { get; set; } = true;
        public Func<string, string?> Name { get; set; } = said => NameExtraction.Quick(said);
        public string? Character { get; set; }
        public List<string> Written { get; } = [];
        public List<string> Trained { get; } = [];
        /// <summary>Commands this host refuses to recognise (their samples never match).</summary>
        public HashSet<string> Deaf { get; } = [];
        private readonly CommandTraining _training = new();

        public Task<string?> ExtractNameAsync(string said, CancellationToken ct) => Task.FromResult(Name(said));

        public Task<string?> WriteCharacterAsync(string said, CancellationToken ct)
        {
            Written.Add(said);
            return Task.FromResult(Character);
        }

        public CommandTraining.Result TrainCommand(VoiceCommand command, IReadOnlyList<IReadOnlyList<RecognizedWord>> heard)
        {
            Trained.Add(command.Name);
            return _training.Train(command, heard);
        }
    }

    private static VoiceOnboarding Flow(FakeHost? host = null, Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string>();
        edit?.Invoke(v);
        return new VoiceOnboarding(AppSettings.FromValues(v), host ?? new FakeHost());
    }

    private static string Said(OnboardingTurn t) => string.Join(" | ", t.Say.Select(u => u.Text));

    private static IReadOnlyList<RecognizedWord> Heard(VoiceCommand command) =>
        [.. command.Phrases[0].Split(' ').Select(w => new RecognizedWord(w, 0.95))];

    private static IReadOnlyList<RecognizedWord> Mumble() => [new RecognizedWord(VoiceCommands.Unknown, 0.4)];

    private static T Effect<T>(OnboardingTurn t) where T : OnboardingEffect => t.Done.OfType<T>().Single();

    private static async Task<OnboardingTurn> Say(VoiceOnboarding f, string text) => await f.HearAsync(text);

    // ---- 3.1 the flow

    [Fact]
    public void It_starts_with_one_introduction_and_the_first_question_about_the_person()
    {
        var f = Flow();
        var turn = f.Start("p1", "Marie", null);
        Assert.True(f.IsRunning);
        Assert.Equal(OnboardingSteps.About, f.StepId);
        Assert.Contains("Faisons connaissance, Marie", turn.Say[0].Text);
        Assert.Contains("passer", turn.Say[0].Text);
        Assert.Contains("plus tard", turn.Say[0].Text);
        Assert.Equal("Tu es un homme ou une femme ?", turn.Question);
        Assert.Equal(turn.Question, turn.Say[^1].Text); // the question is the last thing said
        Assert.Equal("Tu es un homme ou une femme ?", f.Question);
    }

    [Fact]
    public async Task The_three_steps_run_in_order_and_end_completed_with_every_step_done()
    {
        var host = new FakeHost();
        var f = Flow(host);
        f.Start("p1", "Marie", null);
        var all = new List<OnboardingTurn>();
        async Task<OnboardingTurn> Reply(string text) { var t = await f.HearAsync(text); all.Add(t); return t; }

        var t = await Reply("une femme");
        Assert.Equal("femme", Effect<SetPersonSex>(t).Sex);
        Assert.Equal("Qu'est-ce que tu fais dans la vie ?", t.Question);
        await Reply("Je suis infirmière");
        await Reply("À Lévis");
        await Reply("Le vélo");
        t = await Reply("Non, rien");
        Assert.Contains(t.Done, e => e is StepFinished { Step: OnboardingSteps.About });
        Assert.Equal(OnboardingSteps.Assistant, f.StepId);
        Assert.Contains("je m'appelle Georges", t.Question);

        t = await Reply("Appelle-toi Léa");
        Assert.Equal("Je m'appellerai Léa, c'est bien ça ?", t.Question);
        t = await Reply("oui");
        Assert.Equal("Léa", Effect<SetAssistantName>(t).Name);
        t = await Reply("une femme");
        Assert.Equal("femme", Effect<SetAssistantSex>(t).Sex);
        t = await Reply("plutôt drôle");
        Assert.Contains("playful", Effect<SetAssistantCharacter>(t).Text);
        t = await Reply("vouvoie-moi");
        Assert.False(Effect<SetTutoiement>(t).Tutoiement);
        Assert.Contains("préférez-vous", t.Question);
        t = await Reply("la deuxième");
        Assert.Equal("v2", Effect<SetVoice>(t).VoiceId);
        Assert.Contains(t.Done, e => e is StepFinished { Step: OnboardingSteps.Assistant });
        Assert.Equal(OnboardingSteps.Commands, f.StepId);
        Assert.True(f.AwaitsCommandSample);

        OnboardingTurn last = t;
        foreach (var lesson in OnboardingLines.Lessons)
        {
            await f.HearCommandAsync(Heard(lesson.Command));
            last = await f.HearCommandAsync(Heard(lesson.Command));
        }
        Assert.Equal(OnboardingOutcome.Completed, last.Ended);
        Assert.False(f.IsOpen);
        Assert.Equal(OnboardingSteps.All, f.Progress.Done);
        Assert.Null(f.Progress.State);
        Assert.Equal(OnboardingLines.Lessons.Select(l => l.Command.Name), host.Trained);
        Assert.Contains("Marie", Said(last)); // the closing line names her
        Assert.Contains("vous", Said(last)); // and speaks as she chose
        Assert.Equal(["femme"], all.SelectMany(a => a.Done).OfType<SetPersonSex>().Select(e => e.Sex)); // her sex was saved once, at the start
    }

    [Fact]
    public async Task Passer_skips_the_question_and_saves_nothing_for_it()
    {
        var f = Flow();
        f.Start("p1", "Marie", null);
        var t = await Say(f, "Passer");
        Assert.DoesNotContain(t.Done, e => e is SetPersonSex);
        Assert.Equal("Qu'est-ce que tu fais dans la vie ?", t.Question);
        t = await Say(f, "passer s'il te plaît");
        Assert.Empty(t.Done.OfType<SaveAnswer>());
        Assert.Equal("Où habites-tu ?", t.Question);
        t = f.Skip(); // the button
        Assert.Equal("Qu'est-ce que tu aimes faire de ton temps libre ?", t.Question);
    }

    [Fact]
    public async Task A_sentence_that_contains_passer_is_an_answer()
    {
        var f = Flow();
        f.Start("p1", "Marie", null);
        await Say(f, "un homme");
        await Say(f, "Je vais passer l'été à Québec");
        // The first question was answered, not skipped.
        var t = await Say(f, "À Montréal");
        Assert.Equal("lieu", Effect<SaveAnswer>(t).Topic);
    }

    [Fact]
    public async Task Plus_tard_pauses_and_keeps_what_is_done()
    {
        var f = Flow();
        f.Start("p1", "Marie", null);
        await Say(f, "une femme");
        for (var i = 0; i < 4; i++) await Say(f, "réponse");
        Assert.Equal(OnboardingSteps.Assistant, f.StepId);
        var t = await Say(f, "Plus tard");
        Assert.Equal(OnboardingOutcome.Paused, t.Ended);
        Assert.Contains("une autre fois", Said(t));
        Assert.False(f.IsOpen);
        Assert.Equal([OnboardingSteps.About], f.Progress.Done);
        Assert.Equal(OnboardingProgress.Paused, f.Progress.State);
    }

    [Fact]
    public async Task Annuler_stops_for_good_and_is_not_offered_again()
    {
        var f = Flow();
        f.Start("p1", "Marie", null);
        var t = await Say(f, "Annuler");
        Assert.Equal(OnboardingOutcome.Cancelled, t.Ended);
        Assert.Equal(OnboardingProgress.Stopped, f.Progress.State);
        Assert.Contains("gardé", Said(t));
    }

    [Fact]
    public void Silence_pauses_without_a_word()
    {
        var f = Flow();
        f.Start("p1", "Marie", null);
        var t = f.TimedOut();
        Assert.Equal(OnboardingOutcome.Timeout, t.Ended);
        Assert.Empty(t.Say);
        Assert.Equal(OnboardingProgress.Paused, f.Progress.State);
        Assert.Equal(OnboardingTurn.Nothing, f.TimedOut()); // nothing open any more
    }

    [Fact]
    public async Task A_paused_onboarding_is_offered_again_and_resumes_at_the_first_unfinished_step()
    {
        var f = Flow();
        var progress = new OnboardingProgress { Done = [OnboardingSteps.About], State = OnboardingProgress.Paused };
        var offer = f.Offer("p1", "Marie", progress);
        Assert.True(f.IsOffering);
        Assert.Equal("On finit de faire connaissance ?", offer.Question);
        var yes = await Say(f, "oui");
        Assert.True(f.IsRunning);
        Assert.Equal(OnboardingSteps.Assistant, f.StepId);
        Assert.StartsWith("Très bien, on reprend.", yes.Say[0].Text);
        Assert.DoesNotContain("Faisons connaissance", Said(yes)); // no second introduction
        Assert.Equal([OnboardingSteps.About], f.Progress.Done);
    }

    [Theory]
    [InlineData("non", OnboardingOutcome.Paused, OnboardingProgress.Paused)]
    [InlineData("pas maintenant", OnboardingOutcome.Paused, OnboardingProgress.Paused)]
    [InlineData("ne me le demande plus", OnboardingOutcome.Never, OnboardingProgress.Never)]
    [InlineData("annuler", OnboardingOutcome.Cancelled, OnboardingProgress.Stopped)]
    [InlineData("Et la météo demain ?", OnboardingOutcome.Question, OnboardingProgress.Paused)]
    public async Task The_offer_to_resume_is_answered_yes_no_never_or_with_a_question(string reply, OnboardingOutcome outcome, string state)
    {
        var f = Flow();
        f.Offer("p1", "Marie", new OnboardingProgress { Done = [OnboardingSteps.About], State = OnboardingProgress.Paused });
        var t = await Say(f, reply);
        Assert.Equal(outcome, t.Ended);
        Assert.Equal(state, f.Progress.State);
        Assert.Equal([OnboardingSteps.About], f.Progress.Done);
        Assert.False(f.IsOpen);
    }

    [Fact]
    public void An_unanswered_offer_ends_silently_and_stays_paused()
    {
        var f = Flow();
        f.Offer("p1", "Marie", new OnboardingProgress { Done = [OnboardingSteps.About], State = OnboardingProgress.Paused });
        var t = f.TimedOut();
        Assert.Equal(OnboardingOutcome.Timeout, t.Ended);
        Assert.Empty(t.Say);
        Assert.Equal(OnboardingProgress.Paused, f.Progress.State);
    }

    [Fact]
    public void Starting_from_a_step_runs_it_and_every_later_one_even_when_done()
    {
        var f = Flow();
        var done = new OnboardingProgress { Done = [.. OnboardingSteps.All] };
        f.Start("p1", "Marie", done, OnboardingSteps.Assistant, announce: false);
        Assert.Equal(OnboardingSteps.Assistant, f.StepId);
        // With everything done and no step given, it starts again from the first.
        var g = Flow();
        g.Start("p1", "Marie", done);
        Assert.Equal(OnboardingSteps.About, g.StepId);
        Assert.Empty(g.Progress.Done);
        Assert.Throws<ArgumentException>(() => Flow().Start("p1", "Marie", null, "hobbies"));
    }

    [Fact]
    public async Task Nothing_happens_while_nothing_is_open()
    {
        var f = Flow();
        Assert.Equal(OnboardingTurn.Nothing, f.Pause());
        Assert.Equal(OnboardingTurn.Nothing, f.Cancel());
        Assert.Equal(OnboardingTurn.Nothing, f.Skip());
        Assert.Equal(OnboardingTurn.Nothing, await f.HearAsync("bonjour"));
    }

    // ---- 3.2 about you

    [Fact]
    public async Task The_sex_not_understood_twice_is_left_unset()
    {
        var f = Flow();
        f.Start("p1", "Marie", null);
        var t = await Say(f, "euh romantique");
        Assert.Contains("Je n'ai pas compris", Said(t));
        Assert.Equal("Tu es un homme ou une femme ?", t.Question);
        t = await Say(f, "peu importe");
        Assert.DoesNotContain(t.Done, e => e is SetPersonSex);
        Assert.Equal("Qu'est-ce que tu fais dans la vie ?", t.Question);
    }

    [Fact]
    public async Task The_default_questions_follow_tu_or_vous_and_custom_ones_replace_them()
    {
        var vous = Flow(new FakeHost { Identity = new("Georges", Sexes.Man, "", false) });
        var start = vous.Start("p1", "Marie", null);
        Assert.Equal("Êtes-vous un homme ou une femme ?", start.Question);
        Assert.Equal("Que faites-vous dans la vie ?", (await Say(vous, "une femme")).Question);

        var custom = Flow(edit: v => v["ONBOARDING_ABOUT_QUESTIONS"] = "chats=Tu as un animal ?|Quel est ton plat préféré ?");
        custom.Start("p1", "Marie", null);
        var t = await Say(custom, "un homme");
        Assert.Equal("Tu as un animal ?", t.Question);
        t = await Say(custom, "Deux chats");
        var saved = Effect<SaveAnswer>(t);
        Assert.Equal(("chats", "Tu as un animal ?", "Deux chats"), (saved.Topic, saved.Question, saved.Answer));
        Assert.Equal("Quel est ton plat préféré ?", t.Question);
        t = await Say(custom, "La poutine");
        Assert.Equal("Quel est ton plat préféré", Effect<SaveAnswer>(t).Topic); // a question alone is its own topic
        Assert.Equal(OnboardingSteps.Assistant, custom.StepId); // only those two were asked
    }

    [Fact]
    public async Task Each_answer_is_acknowledged_with_a_different_short_phrase()
    {
        var f = Flow();
        f.Start("p1", "Marie", null);
        var acks = new List<string>();
        foreach (var reply in new[] { "une femme", "infirmière", "Lévis", "le vélo" })
            acks.Add((await Say(f, reply)).Say[0].Text);
        Assert.Equal(acks.Count, acks.Distinct().Count());
        Assert.All(acks, a => Assert.True(a.Length < 20, a));
    }

    // ---- 4.x your assistant

    private static async Task<VoiceOnboarding> AtAssistantAsync(FakeHost? host = null, Action<Dictionary<string, string>>? edit = null)
    {
        var f = Flow(host, edit);
        f.Start("p1", "Marie", new OnboardingProgress { Done = [OnboardingSteps.About] }, announce: false);
        Assert.Equal(OnboardingSteps.Assistant, f.StepId);
        await Task.CompletedTask;
        return f;
    }

    [Fact]
    public async Task The_name_is_confirmed_and_a_no_asks_again_up_to_three_times_then_keeps_it()
    {
        var f = await AtAssistantAsync();
        var t = await Say(f, "Appelle-toi Léa");
        Assert.Equal("Je m'appellerai Léa, c'est bien ça ?", t.Question);
        t = await Say(f, "non");
        Assert.Contains("Comment veux-tu m'appeler", t.Question);
        Assert.Empty(t.Done.OfType<SetAssistantName>());
        t = await Say(f, "Jules");
        Assert.Equal("Je m'appellerai Jules, c'est bien ça ?", t.Question);
        t = await Say(f, "non");
        t = await Say(f, "Rita");
        t = await Say(f, "non"); // the third refusal: the name stays
        Assert.Contains("je reste Georges", Said(t));
        Assert.Empty(t.Done.OfType<SetAssistantName>());
        Assert.Contains("homme ou une femme", t.Question);
    }

    [Fact]
    public async Task Garde_le_and_passer_keep_the_current_name()
    {
        foreach (var keep in new[] { "garde-le", "ça me va", "passer" })
        {
            var f = await AtAssistantAsync();
            var t = await Say(f, keep);
            Assert.Empty(t.Done.OfType<SetAssistantName>());
            Assert.Contains("je reste Georges", Said(t));
        }
    }

    [Fact]
    public async Task A_name_the_model_cannot_find_is_asked_again_then_kept()
    {
        var f = await AtAssistantAsync(new FakeHost { Name = _ => null });
        var t = await Say(f, "mmh");
        Assert.Contains("Je n'ai pas compris le nom", t.Question);
        await Say(f, "mmh");
        t = await Say(f, "mmh");
        Assert.Contains("je reste Georges", Said(t));
    }

    [Fact]
    public async Task A_name_said_instead_of_yes_or_no_is_taken_as_another_name()
    {
        var f = await AtAssistantAsync();
        await Say(f, "Léa");
        var t = await Say(f, "Plutôt Jules");
        Assert.Equal("Je m'appellerai Jules, c'est bien ça ?", t.Question);
    }

    [Fact]
    public async Task The_assistants_sex_is_saved_and_passer_keeps_it()
    {
        var f = await AtAssistantAsync();
        await Say(f, "garde-le");
        var t = await Say(f, "Une femme");
        Assert.Equal(Sexes.Woman, Effect<SetAssistantSex>(t).Sex);
        Assert.Contains("une femme", Said(t));

        var g = await AtAssistantAsync();
        await Say(g, "garde-le");
        t = await Say(g, "passer");
        Assert.Empty(t.Done.OfType<SetAssistantSex>());
        Assert.Contains("Quel caractère", t.Question);
    }

    [Fact]
    public async Task A_character_is_a_preset_or_what_the_model_writes_or_the_persons_own_words()
    {
        var host = new FakeHost { Character = "Your character: patient, explaining simply." };
        var f = await AtAssistantAsync(host);
        await Say(f, "garde-le"); await Say(f, "garde-le");
        // A preset word.
        var t = await Say(f, "Plutôt drôle");
        Assert.Contains("playful", Effect<SetAssistantCharacter>(t).Text);
        Assert.Empty(host.Written);

        // Own words go to the model.
        var g = await AtAssistantAsync(host);
        await Say(g, "garde-le"); await Say(g, "garde-le");
        t = await Say(g, "Quelqu'un de patient qui m'explique simplement");
        Assert.Equal("Your character: patient, explaining simply.", Effect<SetAssistantCharacter>(t).Text);
        Assert.Equal(["Quelqu'un de patient qui m'explique simplement"], host.Written);

        // Two presets in one reply are not a preset: the model decides.
        var h = await AtAssistantAsync(host);
        await Say(h, "garde-le"); await Say(h, "garde-le");
        host.Written.Clear();
        await Say(h, "calme et drôle");
        Assert.Single(host.Written);
    }

    [Fact]
    public async Task A_model_that_fails_leaves_the_persons_own_words_as_the_character()
    {
        var f = await AtAssistantAsync(new FakeHost { Character = null });
        await Say(f, "garde-le"); await Say(f, "garde-le");
        var t = await Say(f, "sarcastique mais gentil");
        Assert.Equal("Your character: sarcastique mais gentil", Effect<SetAssistantCharacter>(t).Text);
    }

    private static async Task<OnboardingTurn> ToTutoiementAsync(VoiceOnboarding f)
    {
        await Say(f, "garde-le"); await Say(f, "garde-le");
        return await Say(f, "passer"); // the character
    }

    [Theory]
    [InlineData("vouvoie-moi", false)]
    [InlineData("on se vouvoie", false)]
    [InlineData("tutoie-moi", true)]
    [InlineData("plutôt tu", true)]
    public async Task Tu_or_vous_is_saved_and_the_next_lines_follow_it(string reply, bool tu)
    {
        var f = await AtAssistantAsync();
        var ask = await ToTutoiementAsync(f);
        Assert.Contains("tutoie", ask.Question);
        var t = await Say(f, reply);
        Assert.Equal(tu, Effect<SetTutoiement>(t).Tutoiement);
        Assert.Contains(tu ? "laquelle préfères-tu" : "laquelle préférez-vous", t.Question!.ToLowerInvariant());
    }

    [Fact]
    public async Task Tu_or_vous_not_understood_twice_is_left_as_it_was()
    {
        var f = await AtAssistantAsync();
        await ToTutoiementAsync(f);
        var t = await Say(f, "bof");
        Assert.Contains("Je n'ai pas compris", Said(t));
        t = await Say(f, "bof");
        Assert.Empty(t.Done.OfType<SetTutoiement>());
        Assert.Contains("laquelle", t.Question!.ToLowerInvariant()); // on to the voices
    }

    private static async Task<OnboardingTurn> ToVoicesAsync(VoiceOnboarding f)
    {
        await ToTutoiementAsync(f);
        return await Say(f, "tutoie-moi");
    }

    [Fact]
    public async Task The_voices_matching_the_assistants_sex_are_offered_first_and_each_is_heard_in_its_own_voice()
    {
        // A man: « Male-standard » first, although the host lists the other one first.
        var man = await AtAssistantAsync();
        var t = await ToVoicesAsync(man);
        var samples = t.Say.Where(u => u.VoiceId is not null).ToList();
        Assert.Equal(["v2", "v1"], samples.Select(s => s.VoiceId));
        Assert.StartsWith("Voix 1", samples[0].Text);
        Assert.StartsWith("Voix 2", samples[1].Text);
        Assert.Contains("2 voix", Said(t));

        // A woman: « female-standard » first.
        var woman = await AtAssistantAsync();
        await Say(woman, "garde-le"); await Say(woman, "une femme"); await Say(woman, "passer"); // name, sex, character
        t = await Say(woman, "tutoie-moi");
        Assert.Equal(["v1", "v2"], t.Say.Where(u => u.VoiceId is not null).Select(s => s.VoiceId));
        t = await Say(woman, "la deuxième");
        Assert.Equal("v2", Effect<SetVoice>(t).VoiceId);
    }

    [Theory]
    [InlineData("la deuxième", 2)]
    [InlineData("numéro 1", 1)]
    [InlineData("deux", 2)]
    [InlineData("la 1", 1)]
    public async Task A_voice_is_chosen_by_its_number(string reply, int number)
    {
        var f = await AtAssistantAsync(); // a man: v2 is voice 1, v1 is voice 2
        await ToVoicesAsync(f);
        var t = await Say(f, reply);
        Assert.Equal(number == 1 ? "v2" : "v1", Effect<SetVoice>(t).VoiceId);
        Assert.Equal(OnboardingSteps.Commands, f.StepId);
    }

    [Fact]
    public async Task Repete_plays_the_voices_again_and_an_unclear_reply_twice_keeps_the_voice()
    {
        var f = await AtAssistantAsync();
        await ToVoicesAsync(f);
        var again = await Say(f, "répète");
        Assert.Equal(2, again.Say.Count(u => u.VoiceId is not null));
        Assert.Equal(OnboardingSteps.Assistant, f.StepId);
        var t = await Say(f, "euh");
        Assert.Contains("Je n'ai pas compris", Said(t));
        t = await Say(f, "euh");
        Assert.Empty(t.Done.OfType<SetVoice>());
        Assert.Equal(OnboardingSteps.Commands, f.StepId);
    }

    [Fact]
    public async Task With_one_voice_or_none_the_voice_part_is_skipped()
    {
        foreach (VoiceOption[] voices in new[] { [new VoiceOption("v1", "female-standard")], Array.Empty<VoiceOption>() })
        {
            var f = await AtAssistantAsync(new FakeHost { Voices = voices });
            var t = await ToVoicesAsync(f);
            Assert.DoesNotContain(t.Say, u => u.VoiceId is not null);
            Assert.Contains(t.Done, e => e is StepFinished { Step: OnboardingSteps.Assistant });
            Assert.Equal(OnboardingSteps.Commands, f.StepId);
        }
    }

    // ---- 5.x voice commands

    private static VoiceOnboarding AtCommands(FakeHost? host = null)
    {
        var f = Flow(host);
        var turn = f.Start("p1", "Marie", new OnboardingProgress { Done = [OnboardingSteps.About, OnboardingSteps.Assistant] }, announce: false);
        Assert.Equal(OnboardingSteps.Commands, f.StepId);
        Assert.Contains("stop", turn.Question);
        return f;
    }

    [Fact]
    public async Task Each_command_is_explained_and_asked_twice_and_trained_when_heard_both_times()
    {
        var host = new FakeHost();
        var f = AtCommands(host);
        var first = await f.HearCommandAsync(Heard(VoiceCommands.Stop));
        Assert.Contains("Encore une fois", Said(first));
        Assert.Empty(host.Trained);
        var second = await f.HearCommandAsync(Heard(VoiceCommands.Stop));
        Assert.Equal(["stop"], host.Trained);
        Assert.Contains("Parfait", Said(second));
        Assert.Contains("pause", second.Question); // on to the next one
        Assert.Contains("elle met ma réponse en pause", Said(second));
    }

    [Fact]
    public async Task A_command_not_recognised_gets_one_suggestion_then_one_more_try_then_is_left()
    {
        var host = new FakeHost();
        var f = AtCommands(host);
        await f.HearCommandAsync(Mumble());
        var t = await f.HearCommandAsync(Mumble());
        Assert.Contains("Essaie plutôt « silence »", Said(t)); // a synonym of stop, suggested once
        Assert.Contains("stop", t.Question); // still the same command
        await f.HearCommandAsync(Mumble());
        t = await f.HearCommandAsync(Mumble());
        Assert.Contains("on passera", Said(t));
        Assert.Contains("pause", t.Question); // moved on
        Assert.Equal(["stop", "stop"], host.Trained);
    }

    [Fact]
    public async Task A_synonym_said_after_the_suggestion_trains_the_command()
    {
        var f = AtCommands();
        await f.HearCommandAsync(Mumble()); await f.HearCommandAsync(Mumble());
        var silence = new[] { new RecognizedWord("silence", 0.9) };
        await f.HearCommandAsync(silence);
        var t = await f.HearCommandAsync(silence);
        Assert.Contains("Parfait", Said(t));
    }

    [Fact]
    public async Task Passer_leaves_a_command_and_text_during_training_asks_to_say_it_aloud()
    {
        var f = AtCommands();
        var t = await Say(f, "stop");
        Assert.Contains("à voix haute", Said(t));
        Assert.Contains("stop", t.Question);
        t = await Say(f, "passer");
        Assert.Contains("pause", t.Question);
    }

    [Fact]
    public void Without_the_command_model_the_commands_are_only_explained()
    {
        var f = Flow(new FakeHost { CommandsAvailable = false });
        var turn = f.Start("p1", "Marie", new OnboardingProgress { Done = [OnboardingSteps.About, OnboardingSteps.Assistant] }, announce: false);
        Assert.Equal(OnboardingOutcome.Completed, turn.Ended);
        Assert.False(f.AwaitsCommandSample);
        var said = Said(turn);
        foreach (var lesson in OnboardingLines.Lessons) Assert.Contains(lesson.Command.Phrases[0], said);
        Assert.DoesNotContain("deux fois", said);
        Assert.Contains("quelles sont les commandes", said); // the help command's real phrase
        Assert.Equal(OnboardingSteps.All, f.Progress.Done);
    }

    [Fact]
    public async Task A_recording_is_ignored_when_no_command_sample_is_awaited()
    {
        var f = Flow();
        f.Start("p1", "Marie", null);
        Assert.False(f.AwaitsCommandSample);
        Assert.Equal(OnboardingTurn.Nothing, await f.HearCommandAsync(Heard(VoiceCommands.Stop)));
    }

    // ---- the words that steer it

    [Theory]
    [InlineData("passer", OnboardingControl.Skip)]
    [InlineData("Passez.", OnboardingControl.Skip)] // what Whisper writes for « Passer. »
    [InlineData("Passé.", OnboardingControl.Skip)]
    [InlineData("Sautez", OnboardingControl.Skip)]
    [InlineData("Je passe.", OnboardingControl.Skip)]
    [InlineData("on passe", OnboardingControl.Skip)]
    [InlineData("plus tard", OnboardingControl.Later)]
    [InlineData("pas maintenant", OnboardingControl.Later)]
    [InlineData("annuler", OnboardingControl.Cancel)]
    [InlineData("laisse tomber", OnboardingControl.Cancel)]
    [InlineData("garde-le", OnboardingControl.Keep)]
    [InlineData("répète", OnboardingControl.Repeat)]
    [InlineData("oui", OnboardingControl.Yes)]
    [InlineData("non merci", OnboardingControl.No)]
    [InlineData("ne me le demande plus", OnboardingControl.Never)]
    [InlineData("je vais passer à Québec", OnboardingControl.None)]
    [InlineData("je travaille à Québec, plus tard je voudrais déménager", OnboardingControl.None)]
    [InlineData("", OnboardingControl.None)]
    public void Control_words_count_only_when_they_are_the_whole_reply(string text, OnboardingControl expected) =>
        Assert.Equal(expected, OnboardingReplies.Control(text));

    [Theory]
    [InlineData("une femme", "femme")]
    [InlineData("Je suis un homme", "homme")]
    [InlineData("féminin", "femme")]
    [InlineData("masculin", "homme")]
    [InlineData("romantique", null)]
    [InlineData("autre chose", null)]
    public void The_sex_is_read_from_whole_words(string text, string? expected) => Assert.Equal(expected, OnboardingReplies.Sex(text));

    [Theory]
    [InlineData("la deuxième", 2)]
    [InlineData("celle-là, la trois", 3)]
    [InlineData("numéro 4", 4)]
    [InlineData("la une", 1)]
    [InlineData("la septième", null)]
    [InlineData("aucune", null)]
    public void A_number_is_read_from_the_reply(string text, int? expected) => Assert.Equal(expected, OnboardingReplies.Number(text));

    // ---- progress and the settings

    [Fact]
    public void Progress_is_kept_with_the_persons_settings_and_an_old_file_has_none()
    {
        var dir = Directory.CreateTempSubdirectory("pa-onb-").FullName;
        try
        {
            var path = Path.Combine(dir, ProfileSettingsStore.FileName);
            var store = new ProfileSettingsStore(path);
            store.Set("p1", new PersonalSettings { Onboarding = new OnboardingProgress { Done = [OnboardingSteps.About], State = OnboardingProgress.Paused } });
            var back = new ProfileSettingsStore(path).Get("p1")!.Onboarding!;
            Assert.Equal([OnboardingSteps.About], back.Done);
            Assert.Equal(OnboardingProgress.Paused, back.State);
            Assert.Equal(OnboardingSteps.Assistant, back.NextStep);
            Assert.False(back.IsFinished);

            File.WriteAllText(path, "{\"profiles\":{\"a\":{\"voice\":\"V\"}}}");
            Assert.Null(new ProfileSettingsStore(path).Get("a")!.Onboarding);
            Assert.Null(new PersonalSettings { Onboarding = back }.ForNewPerson().Onboarding); // a new person starts fresh
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void The_about_questions_and_character_prompt_are_settings_with_defaults()
    {
        var d = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal("", d.OnboardingAboutQuestions);
        Assert.Equal(OnboardingLines.DefaultCharacterPrompt, d.OnboardingCharacterPrompt);
        foreach (var key in new[] { "ONBOARDING_ABOUT_QUESTIONS", "ONBOARDING_CHARACTER_PROMPT" })
        {
            Assert.NotNull(SettingsCatalog.Find(key));
            Assert.True(SettingsCatalog.Find(key)!.Help.Length >= 20, key);
        }
        Assert.Equal(4, OnboardingLines.ParseAboutQuestions("", tu: true).Count);
        Assert.Equal(4, OnboardingLines.ParseAboutQuestions(null, tu: false).Count);
    }

    [Fact]
    public void Assistant_names_given_as_a_command_are_extracted()
    {
        Assert.Equal("Léa", NameExtraction.Quick("Appelle-toi Léa"));
        Assert.Equal("Léa", NameExtraction.Quick("tu t'appelles Léa"));
        Assert.Equal("Jean-Pierre", NameExtraction.Quick("ton prénom sera jean-pierre"));
        Assert.Equal("Marie", NameExtraction.Quick("je m'appelle Marie")); // the person's own name still works
    }

    [Fact]
    public void Progress_serialises_with_plain_names()
    {
        var json = JsonSerializer.Serialize(new OnboardingProgress { Done = ["about"], State = "paused" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"done\":[\"about\"]", json);
        Assert.Contains("\"state\":\"paused\"", json);
        Assert.DoesNotContain("isFinished", json);
    }

    // ---- 3.3 the memory note

    private static AppSettings MemorySettings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["CONTINUE_REASONING_EFFORT"] = "none" };
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    private static (LiteLlmClient Client, FakeHandler Handler) MemoryClient(Func<FakeRequest, CancellationToken, Task<HttpResponseMessage>> respond, AppSettings s)
    {
        var h = new FakeHandler(respond);
        return (new LiteLlmClient(new HttpClient(h), s.LiteLlmBaseUrl, ""), h);
    }

    [Fact]
    public async Task An_answer_is_sent_to_the_relay_model_naming_the_person_with_the_question_as_context()
    {
        var s = MemorySettings();
        var (client, handler) = MemoryClient((_, _) => Task.FromResult(Completion("Noté.")), s);
        var sent = await OnboardingMemory.StoreAsync(client, s, "Marie", "Où habites-tu ?", "À Lévis", default);
        Assert.True(sent);
        var request = handler.Requests.Single();
        Assert.Equal("big", request.Model); // the relay model: the one the memory proxy serves
        Assert.False(request.IsStream);
        Assert.Equal("none", request.Json["reasoning_effort"]!.GetValue<string>());
        Assert.Equal("Marie : À Lévis", request.Json["messages"]![1]!["content"]!.GetValue<string>());
        var context = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(request.Header(MemoryHeaders.Context)!));
        Assert.Equal("Où habites-tu ?", context);
        Assert.Null(request.Header(MemoryHeaders.Readonly)); // this one is meant to be stored
    }

    [Fact]
    public async Task Nothing_is_sent_without_a_relay_model_an_answer_or_a_name()
    {
        var calls = 0;
        var s = MemorySettings(v => v["CONTINUE_MODEL"] = "");
        var (client, _) = MemoryClient((_, _) => { calls++; return Task.FromResult(Completion("Noté.")); }, s);
        Assert.False(await OnboardingMemory.StoreAsync(client, s, "Marie", "Où ?", "À Lévis", default));
        var s2 = MemorySettings();
        var (client2, _) = MemoryClient((_, _) => { calls++; return Task.FromResult(Completion("Noté.")); }, s2);
        Assert.False(await OnboardingMemory.StoreAsync(client2, s2, "Marie", "Où ?", "  ", default));
        Assert.False(await OnboardingMemory.StoreAsync(client2, s2, "", "Où ?", "À Lévis", default));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task A_memory_failure_is_reported_as_not_sent_and_never_throws()
    {
        var s = MemorySettings();
        var (client, _) = MemoryClient((_, _) => Task.FromResult(Json(System.Net.HttpStatusCode.BadGateway, "{\"error\":\"down\"}")), s);
        Assert.False(await OnboardingMemory.StoreAsync(client, s, "Marie", "Où ?", "À Lévis", default));
        var (broken, _) = MemoryClient((_, _) => throw new HttpRequestException("connection refused"), s);
        Assert.False(await OnboardingMemory.StoreAsync(broken, s, "Marie", "Où ?", "À Lévis", default));
    }

    [Fact]
    public void A_long_question_is_cut_for_the_context_header()
    {
        var headers = OnboardingMemory.Headers(new string('a', 900));
        var context = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(headers[MemoryHeaders.Context]));
        Assert.True(context.Length <= MemoryHeaders.ContextMaxChars);
    }

    [Fact]
    public void An_onboarding_answer_goes_to_the_persons_own_memory()
    {
        Assert.Equal("c16df7175a0a4188bf51028bdbc0d729",
            OnboardingMemory.Headers("Tu fais quoi ?", "c16df7175a0a4188bf51028bdbc0d729")[MemoryHeaders.Speaker]);
        Assert.False(OnboardingMemory.Headers("Tu fais quoi ?").ContainsKey(MemoryHeaders.Speaker));
    }
}
