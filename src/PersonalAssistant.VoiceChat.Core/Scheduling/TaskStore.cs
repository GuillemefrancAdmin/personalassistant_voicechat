using System.Text.Json;
using System.Text.Json.Serialization;

namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>The outcome of changing a task: the new task, or why it was refused (French).</summary>
public sealed record TaskChange(ScheduledTask? Task, string? Error)
{
    public static TaskChange Refused(string error) => new(null, error);
}

/// <summary>The scheduled tasks and the results not said yet, remembered between runs in <c>tasks.json</c> next to the preferences,
/// written atomically. The built-in memory check always exists. A file that cannot be read is set aside and the built-in task
/// alone is used.</summary>
public sealed class TaskStore
{
    public const string FileName = "tasks.json";
    private const int FileVersion = 1;
    private const int MaxUnread = 50;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private List<ScheduledTask> _tasks = [];
    private List<UnreadResult> _unread = [];

    public TaskStore(string path, TimeProvider? time = null)
    {
        _path = path;
        _time = time ?? TimeProvider.System;
        Load();
    }

    /// <summary>The store that sits next to the preferences file.</summary>
    public static string PathNextTo(string preferencesPath) => Path.Combine(Path.GetDirectoryName(preferencesPath) ?? "", FileName);

    /// <summary>Set when the file could not be read and was set aside.</summary>
    public string? BrokenFileMovedTo { get; private set; }

    private DateTime LocalNow => _time.GetLocalNow().DateTime;

    private sealed class FileModel
    {
        public int Version { get; set; } = FileVersion;
        public List<ScheduledTask> Tasks { get; set; } = [];
        public List<UnreadResult> Unread { get; set; } = [];
    }

    private void Load()
    {
        if (File.Exists(_path))
        {
            try
            {
                var file = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path), Json) ?? throw new JsonException("not a tasks file");
                _tasks = (file.Tasks ?? []).Where(t => t is not null && !string.IsNullOrEmpty(t.Id) && t.Validate() is null).ToList();
                _unread = (file.Unread ?? []).Where(u => u is not null).ToList();
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                try
                {
                    var moved = $"{_path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
                    File.Move(_path, moved, overwrite: true);
                    BrokenFileMovedTo = moved;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                _tasks = [];
                _unread = [];
            }
        }
        // The memory check always exists, whatever the file held.
        var builtIn = _tasks.FindIndex(t => t.Id == ScheduledTask.MemoryCheckId);
        if (builtIn < 0 || !_tasks[builtIn].IsMemoryCheck)
        {
            if (builtIn >= 0) _tasks.RemoveAt(builtIn);
            _tasks.Insert(0, ScheduledTask.NewMemoryCheck(LocalNow));
            Save();
        }
    }

    /// <summary>Every task, the memory check first, then by creation.</summary>
    public IReadOnlyList<ScheduledTask> All()
    {
        lock (_lock) return [.. _tasks];
    }

    public ScheduledTask? Get(string id)
    {
        lock (_lock) return _tasks.FirstOrDefault(t => t.Id == id);
    }

    /// <summary>Adds an instruction task. Returns it, or why it was refused.</summary>
    public TaskChange Create(string name, string instruction, TaskSchedule schedule, string? person, bool enabled = true)
    {
        var task = new ScheduledTask
        {
            Id = Guid.NewGuid().ToString("N"), Name = name.Trim(), Kind = ScheduledTask.InstructionKind, Instruction = instruction.Trim(),
            Schedule = schedule, Person = string.IsNullOrWhiteSpace(person) ? null : person.Trim(), Enabled = enabled, Created = LocalNow,
        };
        if (task.Validate() is { } error) return TaskChange.Refused(error);
        lock (_lock)
        {
            _tasks.Add(task);
            Save();
        }
        return new TaskChange(task, null);
    }

    /// <summary>Changes a task. A name, schedule or instruction that makes it invalid refuses the whole change; the memory check keeps its kind,
    /// instruction and id.</summary>
    public TaskChange Update(string id, Func<ScheduledTask, ScheduledTask> change)
    {
        lock (_lock)
        {
            var at = _tasks.FindIndex(t => t.Id == id);
            if (at < 0) return TaskChange.Refused("Tâche introuvable.");
            var old = _tasks[at];
            var next = change(old) with { Id = old.Id, Kind = old.Kind, Created = old.Created };
            if (next.IsMemoryCheck) next = next with { Instruction = old.Instruction };
            if (next.Validate() is { } error) return TaskChange.Refused(error);
            if (next == old) return new TaskChange(old, null);
            // A new schedule starts from now: it never catches up on times before the change.
            if (next.Schedule != old.Schedule) next = next with { LastScheduledFor = LocalNow };
            _tasks[at] = next;
            Save();
            return new TaskChange(next, null);
        }
    }

    /// <summary>Deletes a task. The memory check cannot be deleted. Returns why it was refused, or null.</summary>
    public string? Remove(string id)
    {
        lock (_lock)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task is null) return "Tâche introuvable.";
            if (task.IsMemoryCheck) return "La vérification de la mémoire ne peut pas être supprimée : on peut seulement la déplacer ou la désactiver.";
            _tasks.Remove(task);
            _unread.RemoveAll(u => u.TaskId == id);
            Save();
            return null;
        }
    }

    // ---- results not said yet

    public void AddUnread(UnreadResult result)
    {
        lock (_lock)
        {
            _unread.Add(result);
            if (_unread.Count > MaxUnread) _unread.RemoveRange(0, _unread.Count - MaxUnread);
            Save();
        }
    }

    public IReadOnlyList<UnreadResult> Unread()
    {
        lock (_lock) return [.. _unread];
    }

    /// <summary>The results waiting for <paramref name="person"/> (a profile id, <see cref="ScheduledTask.GuestPerson"/>, or null for the
    /// computer's guest), plus those for nobody in particular, oldest first. They are removed: each is told once.</summary>
    public IReadOnlyList<UnreadResult> TakeUnreadFor(string? person)
    {
        lock (_lock)
        {
            var mine = _unread.Where(u => u.Person is null || u.Person == person).OrderBy(u => u.Time).ToList();
            if (mine.Count == 0) return [];
            _unread.RemoveAll(mine.Contains);
            Save();
            return mine;
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileModel { Tasks = _tasks, Unread = _unread }, Json));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"[tasks] {e.Message}");
        }
    }
}
