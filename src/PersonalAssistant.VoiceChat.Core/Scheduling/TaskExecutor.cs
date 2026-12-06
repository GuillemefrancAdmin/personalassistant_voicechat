using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>What the app gives the executor: the day's exchanges, the memory check, the answer pipeline for an instruction, and names.</summary>
public sealed class TaskExecutor(
    MemoryCheck check,
    Func<DateTime, IReadOnlyList<DayExchange>> collectDay,
    Func<ScheduledTask, CancellationToken, Task<string>> instruct,
    Func<string?, string> nameOf,
    TimeProvider time)
{
    /// <summary>Runs <paramref name="task"/> and returns its run: the result text (the report or the answer), or the failure. For the
    /// memory check, <paramref name="scheduledFor"/> is the time it answers, so a catch-up after a closed app reviews the day that was due.
    /// Never throws, except when <paramref name="ct"/> is cancelled.</summary>
    public async Task<TaskRun> RunAsync(ScheduledTask task, DateTime? scheduledFor, CancellationToken ct)
    {
        var start = time.GetLocalNow().DateTime;
        try
        {
            if (task.IsMemoryCheck)
            {
                var day = (scheduledFor ?? start).Date;
                var result = await check.RunAsync(collectDay(day), day, nameOf, ct).ConfigureAwait(false);
                return new TaskRun
                {
                    Start = start, End = time.GetLocalNow().DateTime, Result = result.Report, Summary = result.Summary,
                    Outcome = result.Failed ? RunOutcome.Failed : RunOutcome.Ok,
                };
            }
            var answer = await instruct(task, ct).ConfigureAwait(false);
            return new TaskRun { Start = start, End = time.GetLocalNow().DateTime, Result = answer, Summary = Clip(answer) };
        }
        catch (Exception e) when (e is ModelException or HttpRequestException)
        {
            return new TaskRun { Start = start, End = time.GetLocalNow().DateTime, Outcome = RunOutcome.Failed, Result = e.Message, Summary = $"la tâche « {task.Name} » a échoué." };
        }
    }

    /// <summary>The answer cut at a sentence end within <see cref="SummaryMaxChars"/> characters.</summary>
    public static string Clip(string answer)
    {
        var text = string.Join(' ', answer.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= SummaryMaxChars) return text;
        var cut = text.LastIndexOfAny(['.', '!', '?'], SummaryMaxChars - 1);
        return cut > 40 ? text[..(cut + 1)] : text[..SummaryMaxChars].TrimEnd() + "…";
    }

    public const int SummaryMaxChars = 300;
}
