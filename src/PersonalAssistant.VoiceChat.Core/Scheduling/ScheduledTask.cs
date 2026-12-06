namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>How a run ended.</summary>
public static class RunOutcome
{
    public const string Ok = "ok";
    public const string Failed = "failed";
}

/// <summary>The last run of a task: when it started and ended (local time), how it ended, and its result (a line for the list, the
/// whole result is in the « Tâches » conversation entry <see cref="Entry"/>).</summary>
public sealed record TaskRun
{
    public DateTime Start { get; init; }
    public DateTime? End { get; init; }
    public string Outcome { get; init; } = RunOutcome.Ok;
    /// <summary>The result, or the failure reason.</summary>
    public string Result { get; init; } = "";
    /// <summary>One sentence for the voice and the notification (« j'ai vérifié la mémoire : une note ajoutée. »).</summary>
    public string Summary { get; init; } = "";
    /// <summary>Number of the exchange saved in the « Tâches » conversation, or null.</summary>
    public int? Entry { get; init; }
}

/// <summary>One scheduled task. Ids stay the same when a task is renamed.</summary>
public sealed record ScheduledTask
{
    /// <summary>The id of the built-in memory check.</summary>
    public const string MemoryCheckId = "memory-check";
    public const string MemoryCheckKind = "memory_check";
    public const string InstructionKind = "instruction";
    /// <summary>The <see cref="Person"/> of the shared guest store.</summary>
    public const string GuestPerson = "guest";

    public required string Id { get; init; }
    public string Name { get; init; } = "";
    /// <summary><see cref="MemoryCheckKind"/> or <see cref="InstructionKind"/>.</summary>
    public string Kind { get; init; } = InstructionKind;
    /// <summary>The sentence an instruction task answers.</summary>
    public string Instruction { get; init; } = "";
    public TaskSchedule Schedule { get; init; } = new();
    /// <summary>A recognised person's voice profile id, <see cref="GuestPerson"/>, or null for nobody in particular.</summary>
    public string? Person { get; init; }
    public bool Enabled { get; init; } = true;
    /// <summary>When the task was created: a new task never catches up on times before it existed.</summary>
    public DateTime Created { get; init; }
    /// <summary>The scheduled time of the last run begun for the schedule (never twice for one time). « Lancer maintenant » leaves it.</summary>
    public DateTime? LastScheduledFor { get; init; }
    public TaskRun? LastRun { get; init; }

    public bool IsMemoryCheck => Kind == MemoryCheckKind;

    /// <summary>The next scheduled run after the last one begun (or after creation); in the past when the task is due.</summary>
    public DateTime? NextRun => Enabled ? Schedule.NextAfter(LastScheduledFor ?? Created) : null;

    /// <summary>Why the task cannot be saved, in French, or null.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Le nom de la tâche est vide.";
        if (Kind is not (MemoryCheckKind or InstructionKind)) return "Type de tâche inconnu.";
        if (Kind == InstructionKind && string.IsNullOrWhiteSpace(Instruction)) return "La consigne de la tâche est vide.";
        return Schedule.Validate();
    }

    public static ScheduledTask NewMemoryCheck(DateTime now) => new()
    {
        Id = MemoryCheckId, Name = "Vérifier la mémoire", Kind = MemoryCheckKind, Schedule = TaskSchedule.Daily("23:30"), Created = now,
    };
}

/// <summary>A result not said yet, for the next time its person speaks (anyone, when <see cref="Person"/> is null).</summary>
public sealed record UnreadResult(string TaskId, string TaskName, string? Person, string Text, DateTime Time);
