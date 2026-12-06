using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.History;

/// <summary>What a question was asked in: the conversation, its turns at that moment (null when the
/// Conversation option was off or in Transcrire mode) and the conversation's generation.</summary>
public sealed record AskContext(string ConversationId, IReadOnlyList<ConversationTurn>? History, int Generation);

/// <summary>The saved conversations and the current one, as the window uses them. Every completed
/// transcription or answer goes to the conversation it was asked in (even after « Nouvelle
/// conversation »), is numbered in it and saved; the turns sent as context belong to each conversation.
/// Not thread-safe: used from the UI thread.</summary>
public sealed class ConversationLibrary
{
    private readonly ConversationStore? _store;
    private readonly TimeProvider _time;
    private readonly List<SavedConversation> _saved = [];
    // Conversations with an answer in progress, by id (they may not be the current one any more).
    private readonly Dictionary<string, int> _inFlight = [];
    // The conversation each in-flight question was asked in, kept while it is still empty and unsaved.
    private readonly Dictionary<string, SavedConversation> _askedIn = [];
    private readonly HashSet<string> _deleted = [];

    public ConversationLibrary(ConversationStore? store, TimeProvider? time = null)
    {
        _store = store;
        _time = time ?? TimeProvider.System;
        if (store is not null) _saved.AddRange(store.LoadAll().Where(c => c.Entries.Count > 0));
        Current = SavedConversation.New(_time.GetUtcNow());
    }

    /// <summary>The current conversation (may be empty and not saved yet).</summary>
    public SavedConversation Current { get; private set; }

    /// <summary>The turns of the current conversation; its generation changes whenever another
    /// conversation becomes current, so an answer still in flight adds no turn to it.</summary>
    public Conversation Turns { get; } = new();

    /// <summary>The saved conversations (holding at least one entry), the most recently used first.</summary>
    public IReadOnlyList<ConversationSummary> Items => [.. _saved.OrderByDescending(c => c.LastUsed).Select(c => c.Summary)];

    /// <summary>Raised when the list, the current conversation or one of its entries changes.</summary>
    public event Action? Changed;

    public bool IsCurrent(string id) => Current.Id == id;

    public bool HasAnswerInProgress(string id) => _inFlight.ContainsKey(id);

    /// <summary>Makes a new empty conversation current; the earlier one stays saved.</summary>
    public void StartNew()
    {
        Current = SavedConversation.New(_time.GetUtcNow());
        Turns.Clear();
        Changed?.Invoke();
    }

    /// <summary>Makes a saved conversation current, with its turns. False when it cannot be found.</summary>
    public bool Open(string id)
    {
        if (Find(id) is not { } c) return false;
        Current = c;
        Turns.Clear();
        foreach (var t in c.Turns) Turns.Add(t);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Snapshot taken when a question is asked. <paramref name="useTurns"/>: Répondre mode with
    /// the Conversation option on.</summary>
    public AskContext BeginQuestion(bool useTurns)
    {
        _inFlight[Current.Id] = _inFlight.GetValueOrDefault(Current.Id) + 1;
        _askedIn[Current.Id] = Current;
        return new AskContext(Current.Id, useTurns ? [.. Turns.Turns] : null, Turns.Generation);
    }

    /// <summary>The question is over (answered, failed or stopped).</summary>
    public void EndQuestion(AskContext ask)
    {
        if (!_inFlight.TryGetValue(ask.ConversationId, out var n)) return;
        if (n <= 1)
        {
            _inFlight.Remove(ask.ConversationId);
            _askedIn.Remove(ask.ConversationId);
        }
        else _inFlight[ask.ConversationId] = n - 1;
    }

    /// <summary>Adds a completed entry to the conversation it was asked in, numbered in it, and saves it
    /// (with its question recording when given). <paramref name="turn"/> is added to that conversation's
    /// turns when the option was on at the question and still is (<paramref name="conversationOn"/>).
    /// Returns the entry as saved, or null when that conversation was deleted meanwhile.</summary>
    public SavedEntry? AddEntry(AskContext ask, SavedEntry entry, ConversationTurn? turn, bool conversationOn, byte[]? questionWav = null)
    {
        var target = Find(ask.ConversationId)
            ?? (Current.Id == ask.ConversationId ? Current : null)
            ?? (_deleted.Contains(ask.ConversationId) ? null : _askedIn.GetValueOrDefault(ask.ConversationId));
        if (target is null) return null;
        var number = target.Entries.Count + 1;
        var turns = target.Turns;
        int? turnNumber = null;
        if (turn is not null && ask.History is not null && conversationOn)
        {
            turns = [.. turns, turn];
            turnNumber = turns.Count;
            if (Current.Id == target.Id && ask.Generation == Turns.Generation) Turns.Add(turn);
        }
        var saved = entry with
        {
            Number = number,
            Time = _time.GetUtcNow(),
            Turn = turnNumber,
            QuestionAudio = questionWav is { Length: > 0 } ? $"q{number}.wav" : null,
        };
        var updated = target with { Entries = [.. target.Entries, saved], Turns = turns, LastUsed = saved.Time };
        if (saved.QuestionAudio is { } q) _store?.WriteAudioAsync(updated.Id, q, questionWav!);
        Replace(updated);
        return saved;
    }

    /// <summary>The emotion of conversation <paramref name="id"/> (a saved one, or the current one even while it is still empty), or null.</summary>
    public string? EmotionOf(string id) => Find(id)?.Emotion ?? (Current.Id == id ? Current.Emotion : null);

    /// <summary>Records the emotion the model chose for conversation <paramref name="id"/>. A conversation still empty keeps it until its first
    /// entry is saved. False when the conversation is unknown or already has this emotion.</summary>
    public bool SetEmotion(string id, string emotion)
    {
        if (EmotionOf(id) == emotion) return false;
        if (_saved.FirstOrDefault(c => c.Id == id) is { } saved) { Replace(saved with { Emotion = emotion }); return true; }
        if (_askedIn.TryGetValue(id, out var asked)) _askedIn[id] = asked with { Emotion = emotion };
        if (Current.Id != id) return _askedIn.ContainsKey(id);
        Current = Current with { Emotion = emotion };
        return true;
    }

    /// <summary>The conversation that receives the results of the scheduled tasks.</summary>
    public const string TasksConversationId = "tasks";
    public const string TasksTitle = "Tâches";

    /// <summary>Adds an entry to the conversation <paramref name="conversationId"/>, creating it with the fixed <paramref name="title"/> on first
    /// use, without making it current. Used for what the assistant does on its own (the results of scheduled tasks). Returns the entry as saved.</summary>
    public SavedEntry AppendEntry(string conversationId, string title, SavedEntry entry)
    {
        var now = _time.GetUtcNow();
        var target = Find(conversationId) ?? SavedConversation.New(now) with { Id = conversationId, TitleOverride = title };
        var saved = entry with { Number = target.Entries.Count + 1, Time = now };
        Replace(target with { Entries = [.. target.Entries, saved], LastUsed = now });
        return saved;
    }

    /// <summary>The answer of turn number <paramref name="turnNumber"/> (as numbered by <see cref="AddEntry"/>) of the
    /// conversation <paramref name="ask"/> was asked in was cut off while it was read aloud: its text becomes what the user
    /// heard. The entry shown in the history keeps the whole answer. False when the turn is gone or the conversation was
    /// not using turns.</summary>
    public bool AmendTurn(AskContext ask, int turnNumber, string assistant)
    {
        if (ask.History is null || Find(ask.ConversationId) is not { } target || turnNumber < 1 || turnNumber > target.Turns.Count)
            return false;
        var turns = target.Turns.ToList();
        var amended = turns[turnNumber - 1] with { Assistant = assistant };
        turns[turnNumber - 1] = amended;
        if (Current.Id == target.Id && ask.Generation == Turns.Generation) Turns.Replace(turnNumber - 1, amended);
        Replace(target with { Turns = turns });
        return true;
    }

    /// <summary>Adds a turn without an entry to the conversation <paramref name="ask"/> was asked in: an answer cut off
    /// before it was complete leaves what was heard of it. False when the conversation is gone or was not using turns.</summary>
    public bool AddTurn(AskContext ask, ConversationTurn turn)
    {
        if (ask.History is null) return false;
        var target = Find(ask.ConversationId)
            ?? (Current.Id == ask.ConversationId ? Current : null)
            ?? (_deleted.Contains(ask.ConversationId) ? null : _askedIn.GetValueOrDefault(ask.ConversationId));
        if (target is null) return false;
        if (Current.Id == target.Id && ask.Generation == Turns.Generation) Turns.Add(turn);
        Replace(target with { Turns = [.. target.Turns, turn] });
        return true;
    }

    /// <summary>Records an entry's answer audio once its voice has ended. False when the entry is gone.</summary>
    public bool SetAnswerAudio(string conversationId, int number, byte[] wav)
    {
        var name = $"a{number}.wav";
        return UpdateEntry(conversationId, number, e => e with { AnswerAudio = name }, (name, wav));
    }

    /// <summary>Changes a saved entry (final stats, answer audio) and saves it, writing <paramref name="audio"/>
    /// first when given. False when the entry is gone (its conversation was deleted).</summary>
    public bool UpdateEntry(string conversationId, int number, Func<SavedEntry, SavedEntry> update, (string FileName, byte[] Wav)? audio = null)
    {
        if (Find(conversationId) is not { } c) return false;
        var entries = c.Entries.ToList();
        var index = entries.FindIndex(e => e.Number == number);
        if (index < 0) return false;
        if (audio is { } a) _store?.WriteAudioAsync(conversationId, a.FileName, a.Wav);
        entries[index] = update(entries[index]);
        Replace(c with { Entries = entries });
        return true;
    }

    /// <summary>Removes a conversation and its files. Deleting the current one starts a new one.</summary>
    public Task<bool> DeleteAsync(string id)
    {
        _saved.RemoveAll(c => c.Id == id);
        _deleted.Add(id);
        if (Current.Id == id) StartNew();
        else Changed?.Invoke();
        return _store?.DeleteAsync(id) ?? Task.FromResult(true);
    }

    /// <summary>An answer is in progress in some conversation (the current one or another).</summary>
    public bool AnyAnswerInProgress => _inFlight.Count > 0;

    /// <summary>« Tout supprimer »: removes every saved conversation and its files, and starts a new one. Gives how
    /// many were removed, and false when some files could not be erased.</summary>
    public async Task<(int Count, bool Ok)> DeleteAllAsync()
    {
        var (count, ok, _) = await DeleteAllAsync(TimeSpan.Zero).ConfigureAwait(false);
        return (count, ok);
    }

    /// <summary>« Tout supprimer », keeping the conversations that <see cref="KeptUntil"/> holds back for <paramref name="keep"/>. Gives how
    /// many were removed, false when some files could not be erased, and how many were kept.</summary>
    public async Task<(int Count, bool Ok, int Kept)> DeleteAllAsync(TimeSpan keep)
    {
        var all = _saved.Select(c => c.Id).ToList();
        if (Current.Entries.Count > 0 && !all.Contains(Current.Id)) all.Add(Current.Id);
        var ids = all.Where(id => KeptUntil(id, keep) is null).ToList();
        _saved.RemoveAll(c => ids.Contains(c.Id));
        foreach (var id in ids) _deleted.Add(id);
        StartNew();
        var ok = true;
        if (_store is not null)
            foreach (var id in ids) ok &= await _store.DeleteAsync(id).ConfigureAwait(false);
        return (ids.Count, ok, all.Count - ids.Count);
    }

    /// <summary>How long the night's memory check needs a conversation (it rereads the exchanges of the last 24 hours).</summary>
    public static readonly TimeSpan KeptForMemoryCheck = TimeSpan.FromHours(24);

    /// <summary>Until when the conversation <paramref name="id"/> cannot be deleted: <paramref name="keep"/> after its newest exchange, so
    /// the memory check can still read it. Null when it can be deleted now (old enough, empty, unknown, or the « Tâches » conversation,
    /// which the check does not read).</summary>
    public DateTimeOffset? KeptUntil(string id, TimeSpan keep)
    {
        if (keep <= TimeSpan.Zero || id == TasksConversationId) return null;
        if (Find(id) is not { Entries.Count: > 0 } c) return null;
        var until = c.Entries.Max(e => e.Time) + keep;
        return until > _time.GetUtcNow() ? until : null;
    }

    /// <summary>How old a conversation's newest exchange must be to go to the « Archives » group (« Archiver les conversations après 24 h »).</summary>
    public static readonly TimeSpan ArchiveAfter = TimeSpan.FromHours(24);

    /// <summary>The conversation <paramref name="id"/> is listed in « Archives »: its newest exchange is at least <paramref name="after"/> old.
    /// Never the current conversation, the « Tâches » one, an empty or unknown one, nor any when <paramref name="after"/> is zero (option off).</summary>
    public bool IsArchived(string id, TimeSpan after)
    {
        if (after <= TimeSpan.Zero || id == TasksConversationId || Current.Id == id) return false;
        if (Find(id) is not { Entries.Count: > 0 } c) return false;
        return c.Entries.Max(e => e.Time) + after <= _time.GetUtcNow();
    }

    /// <summary>A conversation by id: a saved one, or the current one.</summary>
    public SavedConversation? Find(string id) =>
        _saved.FirstOrDefault(c => c.Id == id) ?? (Current.Id == id && Current.Entries.Count > 0 ? Current : null);

    /// <summary>Full path of an audio file of a conversation, or null without a store.</summary>
    public string? AudioPath(string conversationId, string fileName) => _store?.AudioPath(conversationId, fileName);

    private void Replace(SavedConversation updated)
    {
        var i = _saved.FindIndex(c => c.Id == updated.Id);
        if (i >= 0) _saved[i] = updated;
        else _saved.Add(updated);
        if (Current.Id == updated.Id) Current = updated;
        _store?.SaveAsync(updated);
        Changed?.Invoke();
    }
}
