using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Tests;

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pavc-tests", Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try { if (Directory.Exists(Path)) Directory.Delete(Path, true); }
        catch (IOException) { }
    }
}

public class SavedConversationTests
{
    internal static SavedEntry FullEntry() => new()
    {
        Kind = SavedEntry.ExchangeKind, Number = 3, Time = new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero),
        Question = "Quel temps fait-il ?", Answer = "Il fait beau.", SearchProposed = "météo Montréal",
        Searches = ["météo", "météo demain"], Turn = 2, Speaker = "Félix", FromControl = true,
        Stats = new MessageStats(
            new AnswerStats { Mode = PipelineMode.Answer, FirstTokenMs = 420, AnswerFrom = "text", Relay = true, SearchQueries = ["météo"] },
            ClientFirstTokenMs: 450, ClientTotalMs: 1800, StopToRequestMs: 12,
            Tts: new TtsStats("v1", 2, [300, 280], 2100, 700, 15)),
        QuestionAudio = "q3.wav", AnswerAudio = "a3.wav",
        Memories = [new UsedMemory("M1", "Habite au Saguenay"), new UsedMemory("M2", "Aime le café noir")],
        Notebooks =
        [
            new Notebooks.NotebookLine(Notebooks.NotebookLine.Asked, "etape de gestion de projet", "ad76", "https://notebooklm.google.com/notebook/ad76"),
            new Notebooks.NotebookLine(Notebooks.NotebookLine.Source, "ISO 21502", null, "https://iso.org/21502"),
            new Notebooks.NotebookLine(Notebooks.NotebookLine.Created, "Plan de rénovation", "n1", "https://notebooklm.google.com/notebook/n1"),
        ],
    };

    [Fact]
    public async Task Notebook_lines_are_saved_and_shown_again()
    {
        using var tmp = new TempFolder();
        var c = SavedConversation.New(DateTimeOffset.UtcNow) with { Entries = [FullEntry()] };
        using (var store = new ConversationStore(tmp.Path)) await store.SaveAsync(c);
        using var again = new ConversationStore(tmp.Path);
        var lines = again.Load(c.Id)!.Entries[0].Notebooks;
        Assert.Equal(3, lines.Count);
        Assert.Equal("📓 Carnet créé : ", lines[2].Label);
        Assert.True(lines[2].CanOpen);
        Assert.Equal("n1", lines[2].NotebookId);
        Assert.False(lines[1].CanOpen); // a source is shown, not opened
        Assert.Equal("📓 Carnet : ", lines[0].Label);
        Assert.Empty(System.Text.Json.JsonSerializer.Deserialize<SavedEntry>("{\"Kind\":\"exchange\",\"Answer\":\"A\"}")!.Notebooks);
    }

    [Fact]
    public void An_entry_saved_before_memories_loads_with_none()
    {
        var entry = System.Text.Json.JsonSerializer.Deserialize<SavedEntry>("{\"Kind\":\"exchange\",\"Answer\":\"A\"}")!;
        Assert.Empty(entry.Memories);
    }

    [Fact]
    public async Task Round_trip_keeps_every_field()
    {
        using var tmp = new TempFolder();
        var c = SavedConversation.New(DateTimeOffset.UtcNow) with
        {
            Entries = [FullEntry(), new SavedEntry { Kind = SavedEntry.TranscriptKind, Number = 4, Text = "Bonjour" }],
            Turns = [new ConversationTurn("Q", "A")],
        };
        using (var store = new ConversationStore(tmp.Path))
        {
            await store.SaveAsync(c);
        }
        using var again = new ConversationStore(tmp.Path);
        var loaded = again.Load(c.Id)!;
        var options = new JsonSerializerOptions { WriteIndented = false };
        Assert.Equal(JsonSerializer.Serialize(c, options), JsonSerializer.Serialize(loaded, options));
        Assert.Equal(FullEntry().Stats.Tts!.SynthMs, loaded.Entries[0].Stats.Tts!.SynthMs);
        Assert.Equal(420, loaded.Entries[0].Stats.Server!.FirstTokenMs);
    }

    [Theory]
    [InlineData("Combien de pattes a une araignée ?", "Combien de pattes a une araignée ?")]
    [InlineData("  deux\nlignes  ", "deux lignes")]
    [InlineData("", "Nouvelle conversation")]
    [InlineData(null, "Nouvelle conversation")]
    public void Title_from_the_first_question(string? first, string expected) =>
        Assert.Equal(expected, SavedConversation.MakeTitle(first));

    [Fact]
    public void Long_title_is_cut_at_60_characters()
    {
        var title = SavedConversation.MakeTitle(new string('a', 80));
        Assert.Equal(new string('a', 60) + "…", title);
    }

    [Fact]
    public void Title_uses_the_first_question_or_transcript()
    {
        var c = SavedConversation.New(DateTimeOffset.UtcNow);
        Assert.Equal("Nouvelle conversation", c.Title);
        c = c with { Entries = [new SavedEntry { Kind = SavedEntry.TranscriptKind, Text = "Note vocale" }, FullEntry()] };
        Assert.Equal("Note vocale", c.Title);
    }
}

public class ConversationStoreTests
{
    private static SavedConversation Conv(int minutesAgo, string question = "Q") =>
        SavedConversation.New(DateTimeOffset.UtcNow.AddMinutes(-minutesAgo)) with
        {
            Entries = [new SavedEntry { Kind = SavedEntry.ExchangeKind, Number = 1, Question = question, Answer = "A" }],
        };

    [Fact]
    public async Task List_is_most_recently_used_first_and_survives_a_new_store()
    {
        using var tmp = new TempFolder();
        var older = Conv(10, "vieux");
        var newer = Conv(1, "récent");
        using (var store = new ConversationStore(tmp.Path))
        {
            await store.SaveAsync(older);
            await store.SaveAsync(newer);
        }
        using var again = new ConversationStore(tmp.Path);
        Assert.Equal([newer.Id, older.Id], again.LoadAll().Select(c => c.Id));
    }

    [Fact]
    public async Task Invalid_file_is_skipped_and_logged()
    {
        using var tmp = new TempFolder();
        var logs = new List<string>();
        var good = Conv(1);
        using (var store = new ConversationStore(tmp.Path))
            await store.SaveAsync(good);
        var bad = Path.Combine(tmp.Path, "broken");
        Directory.CreateDirectory(bad);
        File.WriteAllText(Path.Combine(bad, ConversationStore.FileName), "{ not json");
        using var again = new ConversationStore(tmp.Path, logs.Add);
        Assert.Equal([good.Id], again.LoadAll().Select(c => c.Id));
        Assert.Contains(logs, l => l.Contains("broken"));
    }

    [Fact]
    public async Task Concurrent_saves_never_leave_a_partial_file()
    {
        using var tmp = new TempFolder();
        using var store = new ConversationStore(tmp.Path);
        var c = Conv(0);
        var saves = Enumerable.Range(1, 50).Select(i => Task.Run(() =>
            store.SaveAsync(c with { Entries = [.. Enumerable.Range(1, i).Select(n => c.Entries[0] with { Number = n })] }))).ToList();
        await Task.WhenAll(saves);
        await store.FlushAsync();
        var loaded = store.Load(c.Id);
        Assert.NotNull(loaded);
        Assert.InRange(loaded.Entries.Count, 1, 50);
        Assert.False(File.Exists(Path.Combine(store.FolderOf(c.Id), ConversationStore.FileName + ".tmp")));
    }

    [Fact]
    public async Task A_save_waits_out_a_file_held_for_an_instant()
    {
        // The antivirus opens the file just written for a moment; Windows then refuses to replace it.
        using var tmp = new TempFolder();
        var failures = new List<string>();
        using var store = new ConversationStore(tmp.Path);
        store.SaveFailed += failures.Add;
        var c = Conv(0);
        await store.SaveAsync(c);
        var file = Path.Combine(store.FolderOf(c.Id), ConversationStore.FileName);
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var save = store.SaveAsync(c with { LastUsed = c.LastUsed.AddHours(1) });
        await Task.Delay(60);
        held.Dispose();
        await save;
        Assert.Empty(failures);
        Assert.Equal(c.LastUsed.AddHours(1), store.Load(c.Id)!.LastUsed);
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public async Task Audio_is_written_once_and_delete_removes_the_folder()
    {
        using var tmp = new TempFolder();
        using var store = new ConversationStore(tmp.Path);
        var c = Conv(0);
        await store.SaveAsync(c);
        await store.WriteAudioAsync(c.Id, "q1.wav", [1, 2, 3]);
        await store.WriteAudioAsync(c.Id, "q1.wav", [9]);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(store.AudioPath(c.Id, "q1.wav")));
        Assert.True(await store.DeleteAsync(c.Id));
        Assert.False(Directory.Exists(store.FolderOf(c.Id)));
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public async Task A_folder_that_cannot_be_written_reports_the_error()
    {
        using var tmp = new TempFolder();
        using var store = new ConversationStore(tmp.Path);
        var c = Conv(0);
        // A file where the conversation's folder should be: the save cannot create it.
        File.WriteAllText(store.FolderOf(c.Id), "in the way");
        string? error = null;
        store.SaveFailed += e => error = e;
        await store.SaveAsync(c); // does not throw
        Assert.NotNull(error);
        Assert.StartsWith("Impossible d'enregistrer la conversation", error);
    }

    [Fact]
    public async Task Second_store_on_the_same_folder_is_read_only()
    {
        using var tmp = new TempFolder();
        var logs = new List<string>();
        using var first = new ConversationStore(tmp.Path);
        await first.SaveAsync(Conv(0));
        using var second = new ConversationStore(tmp.Path, logs.Add);
        Assert.False(first.ReadOnly);
        Assert.True(second.ReadOnly);
        Assert.Contains(logs, l => l.Contains("read-only"));
        Assert.Single(second.LoadAll()); // it can still read
        await second.SaveAsync(Conv(0, "ignored"));
        Assert.Single(first.LoadAll());
    }
}

public class ConversationLibraryTests
{
    private static SavedEntry Exchange(string q, string a = "réponse") => new() { Kind = SavedEntry.ExchangeKind, Question = q, Answer = a };

    private static (ConversationLibrary Lib, FakeTimeProvider Time) NewLibrary(ConversationStore? store = null)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 21, 9, 0, 0, TimeSpan.Zero));
        return (new ConversationLibrary(store, time), time);
    }

    private static SavedEntry Ask(ConversationLibrary lib, string q, bool conversationOn = true)
    {
        var ask = lib.BeginQuestion(conversationOn);
        var entry = lib.AddEntry(ask, Exchange(q), new ConversationTurn(q, "réponse"), conversationOn)!;
        lib.EndQuestion(ask);
        return entry;
    }

    [Fact]
    public void Starts_with_an_empty_conversation_listed_after_its_first_entry()
    {
        var (lib, _) = NewLibrary();
        Assert.Empty(lib.Items);
        Assert.Equal("Nouvelle conversation", lib.Current.Title);
        Ask(lib, "Combien de pattes a une araignée ?");
        var item = Assert.Single(lib.Items);
        Assert.Equal("Combien de pattes a une araignée ?", item.Title);
        Assert.Equal(1, item.ExchangeCount);
    }

    [Fact]
    public void Entries_are_numbered_per_conversation_with_turns()
    {
        var (lib, _) = NewLibrary();
        Assert.Equal(1, Ask(lib, "un").Number);
        Assert.Equal(2, Ask(lib, "deux").Number);
        var third = Ask(lib, "trois");
        Assert.Equal((3, 3), (third.Number, third.Turn));
        lib.StartNew();
        Assert.Equal(1, Ask(lib, "nouveau").Number);
        Assert.Equal(2, lib.Items.Count);
    }

    [Fact]
    public void Option_off_adds_entries_without_turns()
    {
        var (lib, _) = NewLibrary();
        Ask(lib, "un");
        Ask(lib, "deux");
        var ask = lib.BeginQuestion(useTurns: false);
        Assert.Null(ask.History);
        var off = lib.AddEntry(ask, Exchange("seul"), new ConversationTurn("seul", "r"), conversationOn: false)!;
        lib.EndQuestion(ask);
        Assert.Null(off.Turn);
        // Back on: the next question has the two earlier turns, not the one asked while off.
        var on = lib.BeginQuestion(useTurns: true);
        Assert.Equal(["un", "deux"], on.History!.Select(t => t.User));
        Assert.Single(lib.Items);
        Assert.Equal(3, lib.Current.ExchangeCount);
    }

    [Fact]
    public void Answer_finishing_after_a_new_conversation_lands_in_the_earlier_one()
    {
        var (lib, time) = NewLibrary();
        var ask = lib.BeginQuestion(true); // first question, conversation still empty and unsaved
        var first = lib.Current.Id;
        lib.StartNew();
        time.Advance(TimeSpan.FromSeconds(5));
        lib.AddEntry(ask, Exchange("en vol"), new ConversationTurn("en vol", "r"), true);
        lib.EndQuestion(ask);
        Assert.Empty(lib.Current.Entries);
        Assert.Empty(lib.Turns.Turns);
        var item = Assert.Single(lib.Items);
        Assert.Equal(first, item.Id);
        Assert.Equal(1, item.ExchangeCount);
    }

    [Fact]
    public void Adding_to_an_older_conversation_moves_it_to_the_top()
    {
        var (lib, time) = NewLibrary();
        Ask(lib, "vieux");
        var old = lib.Current.Id;
        time.Advance(TimeSpan.FromMinutes(1));
        lib.StartNew();
        Ask(lib, "récent");
        Assert.NotEqual(old, lib.Items[0].Id);
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(lib.Open(old));
        Ask(lib, "encore");
        Assert.Equal(old, lib.Items[0].Id);
    }

    [Fact]
    public async Task Reopening_after_a_restart_restores_entries_and_turns()
    {
        using var tmp = new TempFolder();
        string id;
        using (var store = new ConversationStore(tmp.Path))
        {
            var (lib, _) = NewLibrary(store);
            var ask = lib.BeginQuestion(true);
            lib.AddEntry(ask, Exchange("Je m'appelle Félix."), new ConversationTurn("Je m'appelle Félix.", "Enchanté, Félix."), true, questionWav: [1, 2]);
            lib.EndQuestion(ask);
            id = lib.Current.Id;
            await store.FlushAsync();
        }
        using var again = new ConversationStore(tmp.Path);
        var (restarted, _) = NewLibrary(again);
        Assert.Empty(restarted.Current.Entries); // a restart starts a new conversation
        Assert.Empty(restarted.Turns.Turns);
        Assert.True(restarted.Open(id));
        Assert.Equal("Je m'appelle Félix.", restarted.Turns.Turns.Single().User);
        Assert.Equal("q1.wav", restarted.Current.Entries[0].QuestionAudio);
        Assert.True(File.Exists(again.AudioPath(id, "q1.wav")));
        var next = restarted.BeginQuestion(true);
        Assert.Single(next.History!);
    }

    [Fact]
    public async Task Answer_audio_is_added_to_its_entry()
    {
        using var tmp = new TempFolder();
        using var store = new ConversationStore(tmp.Path);
        var (lib, _) = NewLibrary(store);
        var entry = Ask(lib, "question");
        Assert.True(lib.SetAnswerAudio(lib.Current.Id, entry.Number, [5, 6]));
        Assert.Equal("a1.wav", lib.Current.Entries[0].AnswerAudio);
        await store.FlushAsync();
        Assert.Equal("a1.wav", store.Load(lib.Current.Id)!.Entries[0].AnswerAudio);
    }

    [Fact]
    public async Task Deleting_the_current_conversation_starts_a_new_one()
    {
        using var tmp = new TempFolder();
        using var store = new ConversationStore(tmp.Path);
        var (lib, _) = NewLibrary(store);
        Ask(lib, "à effacer");
        var id = lib.Current.Id;
        await store.FlushAsync();
        Assert.True(await lib.DeleteAsync(id));
        Assert.Empty(lib.Items);
        Assert.NotEqual(id, lib.Current.Id);
        Assert.False(Directory.Exists(store.FolderOf(id)));
    }

    [Fact]
    public async Task Deleting_all_removes_every_conversation_and_its_files()
    {
        using var tmp = new TempFolder();
        using var store = new ConversationStore(tmp.Path);
        var (lib, _) = NewLibrary(store);
        Ask(lib, "première");
        var first = lib.Current.Id;
        lib.StartNew();
        Ask(lib, "deuxième");
        var second = lib.Current.Id;
        await store.FlushAsync();

        var (count, ok) = await lib.DeleteAllAsync();

        Assert.Equal(2, count);
        Assert.True(ok);
        Assert.Empty(lib.Items);
        Assert.Empty(lib.Current.Entries);
        Assert.NotEqual(second, lib.Current.Id);
        Assert.False(Directory.Exists(store.FolderOf(first)));
        Assert.False(Directory.Exists(store.FolderOf(second)));
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void A_conversation_is_kept_24_h_after_its_newest_exchange_for_the_memory_check()
    {
        var (lib, time) = NewLibrary();
        Ask(lib, "première");
        var id = lib.Current.Id;
        var keep = ConversationLibrary.KeptForMemoryCheck;
        Assert.Equal(time.GetUtcNow() + keep, lib.KeptUntil(id, keep));
        Assert.Null(lib.KeptUntil(id, TimeSpan.Zero)); // the check is off: nothing held back
        time.Advance(TimeSpan.FromHours(20));
        Ask(lib, "encore"); // a new exchange pushes the time back
        time.Advance(TimeSpan.FromHours(5));
        Assert.NotNull(lib.KeptUntil(id, keep));
        time.Advance(TimeSpan.FromHours(20));
        Assert.Null(lib.KeptUntil(id, keep));
        lib.AppendEntry(ConversationLibrary.TasksConversationId, ConversationLibrary.TasksTitle, Exchange("tâche"));
        Assert.Null(lib.KeptUntil(ConversationLibrary.TasksConversationId, keep)); // the check never reads « Tâches »
    }

    [Fact]
    public void A_conversation_is_archived_24_h_after_its_newest_exchange_unless_in_use()
    {
        var (lib, time) = NewLibrary();
        var after = ConversationLibrary.ArchiveAfter;
        Ask(lib, "ancienne");
        var old = lib.Current.Id;
        time.Advance(TimeSpan.FromHours(23));
        Assert.False(lib.IsArchived(old, after)); // the conversation in use
        lib.StartNew();
        Assert.False(lib.IsArchived(old, after)); // not a day old yet
        time.Advance(TimeSpan.FromHours(2));
        Assert.True(lib.IsArchived(old, after));
        Assert.False(lib.IsArchived(old, TimeSpan.Zero)); // the option is off

        lib.AppendEntry(ConversationLibrary.TasksConversationId, ConversationLibrary.TasksTitle, Exchange("tâche"));
        time.Advance(TimeSpan.FromHours(30));
        Assert.False(lib.IsArchived(ConversationLibrary.TasksConversationId, after)); // « Tâches » is never archived

        Assert.True(lib.Open(old));
        Assert.False(lib.IsArchived(old, after)); // opened again: in use
        Ask(lib, "de retour");
        lib.StartNew();
        Assert.False(lib.IsArchived(old, after)); // a new exchange brings it back
    }

    [Fact]
    public async Task Delete_all_keeps_the_conversations_the_memory_check_still_needs()
    {
        var store = new ConversationStore(Path.Combine(Path.GetTempPath(), "pa-keep-" + Guid.NewGuid().ToString("N")));
        var (lib, time) = NewLibrary(store);
        Ask(lib, "ancienne");
        var old = lib.Current.Id;
        time.Advance(TimeSpan.FromHours(30));
        lib.StartNew();
        Ask(lib, "récente");
        var recent = lib.Current.Id;

        var (count, ok, kept) = await lib.DeleteAllAsync(ConversationLibrary.KeptForMemoryCheck);

        Assert.Equal((1, true, 1), (count, ok, kept));
        Assert.Equal([recent], lib.Items.Select(i => i.Id));
        Assert.Null(lib.Find(old));
    }

    [Fact]
    public async Task An_answer_finishing_after_delete_all_is_not_saved_again()
    {
        var (lib, _) = NewLibrary();
        var ask = lib.BeginQuestion(false);
        Assert.True(lib.AnyAnswerInProgress);
        lib.EndQuestion(ask);
        Assert.False(lib.AnyAnswerInProgress);
        Ask(lib, "avant");
        var ask2 = lib.BeginQuestion(false);
        await lib.DeleteAllAsync();
        Assert.Null(lib.AddEntry(ask2, Exchange("après"), null, false));
        Assert.Empty(lib.Items);
    }

    [Fact]
    public void An_answer_in_progress_is_tracked_per_conversation()
    {
        var (lib, _) = NewLibrary();
        var ask = lib.BeginQuestion(false);
        Assert.True(lib.HasAnswerInProgress(ask.ConversationId));
        lib.StartNew();
        Assert.False(lib.HasAnswerInProgress(lib.Current.Id));
        lib.EndQuestion(ask);
        Assert.False(lib.HasAnswerInProgress(ask.ConversationId));
    }
}

public class ReplayPlayerTests
{
    /// <summary>A timeline like the mixer's: each chunk starts after what is scheduled, then its pause.</summary>
    private sealed class TimelineScheduler(FakeTimeProvider time) : IAudioScheduler
    {
        private readonly long _origin = time.GetTimestamp();
        private double _cursorS;
        public readonly List<(int Length, double Pause, string? Msg)> Scheduled = [];
        public int Stops;
        public int SampleRate => 24000;
        public bool IsPlaying => _cursorS > Now;
        public event Action? Idle { add { } remove { } }
        private double Now => time.GetElapsedTime(_origin).TotalSeconds;

        public ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId)
        {
            Scheduled.Add((samples.Length, pauseAfterS, messageId));
            var start = Math.Max(_cursorS, Now);
            _cursorS = start + samples.Length / (double)SampleRate + pauseAfterS;
            return new ScheduleResult(start - Now, 0);
        }

        public void Stop()
        {
            Stops++;
            _cursorS = 0;
        }
    }

    private readonly FakeTimeProvider _time = new();
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly TimelineScheduler _scheduler;
    private readonly ReplayPlayer _player;
    private readonly List<string> _errors = [];
    private readonly List<string> _logs = [];

    public ReplayPlayerTests()
    {
        _scheduler = new TimelineScheduler(_time);
        _player = new ReplayPlayer(_scheduler, _time,
            path => _files.TryGetValue(path, out var b) ? b : throw new FileNotFoundException("missing", path), _logs.Add);
        _player.Error += _errors.Add;
    }

    private string File(string name, double seconds, int rate = 24000)
    {
        _files[name] = Audio.WavEncoder.Encode16BitMono(Enumerable.Repeat(0.3f, (int)(seconds * rate)).ToArray(), rate);
        return name;
    }

    [Fact]
    public void One_entry_plays_question_pause_answer_then_ends()
    {
        var changes = 0;
        _player.Changed += () => changes++;
        _player.Play([new ReplayItem(1, File("q1", 1), File("a1", 2))]);
        Assert.Equal([(24000, 0.5, "replay:q:1"), (48000, 0.0, "replay:a:1")], _scheduler.Scheduled);
        Assert.True(_player.IsReplaying);
        Assert.Equal(1, _player.PlayingNumber);
        Assert.False(_player.IsReplayingAll);
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.True(_player.IsReplaying);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_player.IsReplaying);
        Assert.Null(_player.PlayingNumber);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Question_at_16_khz_is_resampled_to_the_output_rate()
    {
        _player.Play([new ReplayItem(1, File("q1", 1, 16000), null)]);
        Assert.InRange(_scheduler.Scheduled.Single().Length, 23900, 24100);
        Assert.Equal(0.0, _scheduler.Scheduled.Single().Pause);
    }

    [Fact]
    public void Whole_conversation_plays_oldest_first_with_a_second_between_entries()
    {
        var playing = new List<int?>();
        _player.Changed += () => playing.Add(_player.PlayingNumber);
        _player.Play([new ReplayItem(1, File("q1", 1), File("a1", 1)), new ReplayItem(2, null, File("a2", 1))], all: true);
        Assert.Equal([(24000, 0.5, "replay:q:1"), (24000, 1.0, "replay:a:1"), (24000, 0.0, "replay:a:2")], _scheduler.Scheduled);
        Assert.True(_player.IsReplayingAll);
        Assert.Equal([1, 2], _player.Numbers);
        // Entry 2 starts after 1 s + 0.5 s + 1 s + 1 s (+ the first chunk's start).
        _time.Advance(TimeSpan.FromSeconds(3.4));
        Assert.Equal(1, _player.PlayingNumber);
        _time.Advance(TimeSpan.FromSeconds(0.2));
        Assert.Equal(2, _player.PlayingNumber);
        _time.Advance(TimeSpan.FromSeconds(1.5));
        Assert.False(_player.IsReplaying);
        Assert.Equal([1, 2, null], playing);
    }

    [Fact]
    public void Missing_answer_file_is_skipped_with_the_error()
    {
        _player.Play([new ReplayItem(1, File("q1", 1), "gone.wav")]);
        Assert.Equal([(24000, 0.0, "replay:q:1")], _scheduler.Scheduled);
        Assert.Equal([ReplayPlayer.MissingAudioError], _errors);
        Assert.Contains(_logs, l => l.Contains("gone.wav"));
        Assert.True(_player.IsReplaying);
    }

    [Fact]
    public void Nothing_readable_plays_nothing()
    {
        _player.Play([new ReplayItem(1, "x.wav", null)]);
        Assert.Empty(_scheduler.Scheduled);
        Assert.False(_player.IsReplaying);
        Assert.Single(_errors);
    }

    [Fact]
    public void Stop_clears_the_schedule()
    {
        _player.Play([new ReplayItem(1, File("q1", 1), File("a1", 1))]);
        _player.Stop();
        Assert.Equal(1, _scheduler.Stops);
        Assert.False(_player.IsReplaying);
        Assert.Null(_player.PlayingNumber);
        _player.Stop(); // nothing more to stop
        Assert.Equal(1, _scheduler.Stops);
    }

    [Fact]
    public void Playing_another_entry_ends_the_current_replay()
    {
        _player.Play([new ReplayItem(1, File("q1", 1), null)]);
        _player.Play([new ReplayItem(2, null, File("a2", 1))]);
        Assert.Equal(1, _scheduler.Stops);
        Assert.Equal(2, _player.PlayingNumber);
    }
}
