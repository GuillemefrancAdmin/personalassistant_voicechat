using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PersonalAssistant.VoiceChat.Core.History;

/// <summary>Saved conversations: one folder per conversation under <see cref="Root"/>, holding
/// <c>conversation.json</c> and its audio files (<c>q&lt;n&gt;.wav</c>, <c>a&lt;n&gt;.wav</c>).
/// Writes run one at a time on a background queue; a JSON file is written to a temporary file then
/// moved over the old one, so a crash never leaves half a file. A failure is reported through
/// <see cref="SaveFailed"/>, never thrown at the caller. A second instance of the app on the same
/// folder finds it locked and opens it read-only.</summary>
public sealed class ConversationStore : IDisposable
{
    public const string FileName = "conversation.json";
    public const string LockFileName = ".lock";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly object _queueLock = new();
    private readonly Action<string> _log;
    private Task _tail = Task.CompletedTask;
    private FileStream? _lock;

    public ConversationStore(string root, Action<string>? log = null)
    {
        Root = root;
        _log = log ?? (m => Trace.WriteLine(m));
        try
        {
            Directory.CreateDirectory(root);
            _lock = new FileStream(Path.Combine(root, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ReadOnly = true;
            _log($"conversations: {root} is in use by another instance or cannot be written ({e.Message}); opened read-only");
        }
    }

    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PersonalAssistantVoiceChat", "conversations");

    public string Root { get; }

    /// <summary>Another instance holds the folder (or it cannot be written): nothing is saved.</summary>
    public bool ReadOnly { get; }

    /// <summary>Raised (on the writer's thread) with a message when a save, an audio write or a delete fails.</summary>
    public event Action<string>? SaveFailed;

    public string FolderOf(string id) => Path.Combine(Root, id);

    public string AudioPath(string id, string fileName) => Path.Combine(FolderOf(id), fileName);

    /// <summary>Every readable conversation, the most recently used first. A folder whose file is
    /// missing or invalid is skipped and logged.</summary>
    public IReadOnlyList<SavedConversation> LoadAll()
    {
        var result = new List<SavedConversation>();
        if (!Directory.Exists(Root)) return result;
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            if (Read(dir) is { } c) result.Add(c);
        }
        return [.. result.OrderByDescending(c => c.LastUsed)];
    }

    /// <summary>One conversation, or null when it is missing or unreadable (logged).</summary>
    public SavedConversation? Load(string id) => Read(FolderOf(id));

    private SavedConversation? Read(string dir)
    {
        var file = Path.Combine(dir, FileName);
        try
        {
            if (!File.Exists(file))
            {
                _log($"conversations: {dir} has no {FileName}, skipped");
                return null;
            }
            var c = JsonSerializer.Deserialize<SavedConversation>(File.ReadAllText(file), Json)
                ?? throw new JsonException("empty file");
            if (c.Id != Path.GetFileName(dir)) c = c with { Id = Path.GetFileName(dir) };
            return c;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _log($"conversations: {file} cannot be read ({e.Message}), skipped");
            return null;
        }
    }

    /// <summary>Queues a save of the conversation (creating its folder). The task never fails.</summary>
    public Task SaveAsync(SavedConversation conversation)
    {
        var json = JsonSerializer.Serialize(conversation, Json);
        return Enqueue($"save {conversation.Id}", () =>
        {
            var dir = FolderOf(conversation.Id);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, FileName);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, json);
            Replace(tmp, file, overwrite: true);
        });
    }

    /// <summary>Moves <paramref name="tmp"/> over <paramref name="file"/>. Windows refuses the move ("Access to the path
    /// is denied") while another process holds either file for an instant, most often the antivirus scanning what was
    /// just written: a few saves in 10 000. It is tried again a few times before failing.</summary>
    internal static void Replace(string tmp, string file, bool overwrite, int attempts = 8)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(tmp, file, overwrite);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < attempts
                && !(e is IOException && !overwrite && File.Exists(file)))
            {
                Thread.Sleep(10 * attempt);
            }
        }
    }

    /// <summary>Queues writing an audio file once (an existing file is kept). The task never fails.</summary>
    public Task WriteAudioAsync(string id, string fileName, byte[] wav) =>
        Enqueue($"audio {id}/{fileName}", () =>
        {
            var dir = FolderOf(id);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, fileName);
            if (File.Exists(file)) return;
            var tmp = file + ".tmp";
            File.WriteAllBytes(tmp, wav);
            Replace(tmp, file, overwrite: false);
        });

    /// <summary>Queues removing a conversation's folder. The task gives false when it failed.</summary>
    public async Task<bool> DeleteAsync(string id)
    {
        var ok = true;
        await Enqueue($"delete {id}", () =>
        {
            var dir = FolderOf(id);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }, () => ok = false).ConfigureAwait(false);
        return ok;
    }

    /// <summary>Waits for every queued write.</summary>
    public Task FlushAsync()
    {
        lock (_queueLock) return _tail;
    }

    private Task Enqueue(string what, Action write, Action? failed = null)
    {
        if (ReadOnly)
        {
            _log($"conversations: read-only, {what} skipped");
            return Task.CompletedTask;
        }
        lock (_queueLock)
        {
            _tail = _tail.ContinueWith(_ =>
            {
                try
                {
                    write();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    failed?.Invoke();
                    _log($"conversations: {what} failed: {e.Message}");
                    SaveFailed?.Invoke($"Impossible d'enregistrer la conversation : {e.Message}");
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            return _tail;
        }
    }

    public void Dispose()
    {
        try { FlushAsync().Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { /* each write reports its own failure */ }
        _lock?.Dispose();
        _lock = null;
    }
}
