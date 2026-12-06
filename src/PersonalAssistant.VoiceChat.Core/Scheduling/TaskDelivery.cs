namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>The sentences the assistant says about a task's result (French): at once when someone is there, or later for the results
/// still unread.</summary>
public static class TaskDelivery
{
    /// <summary>What to say of a run: the check's own summary, a failure's, or « la tâche … est terminée : » and the answer's start.</summary>
    public static string Body(ScheduledTask task, TaskRun run) =>
        task.IsMemoryCheck || run.Outcome != RunOutcome.Ok ? run.Summary : $"la tâche « {task.Name} » est terminée : {run.Summary}";

    /// <summary>When the run happened, in words: « Cette nuit » (22 h to 6 h), « Tout à l'heure » (today), « Hier », or the date.</summary>
    public static string When(DateTime ran, DateTime now)
    {
        if (ran.Hour >= 22 || ran.Hour < 6)
            if ((now - ran).TotalHours < 14) return "Cette nuit";
        if (ran.Date == now.Date) return "Tout à l'heure";
        if (ran.Date == now.Date.AddDays(-1)) return "Hier";
        return $"Le {ran:dd/MM}";
    }

    /// <summary>The sentence said before the answer for the results still unread, oldest first, or null when there are none.</summary>
    public static string? UnreadSentence(IReadOnlyList<UnreadResult> results, DateTime now) =>
        results.Count == 0 ? null : string.Join(' ', results.Select(r => $"{When(r.Time, now)}, {r.Text}"));

    /// <summary>The line the notification shows: the task's name and the result's first line.</summary>
    public static (string Title, string Text) Notification(ScheduledTask task, TaskRun run)
    {
        var first = run.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? run.Summary;
        return (task.Name, task.IsMemoryCheck ? run.Summary : first);
    }
}
