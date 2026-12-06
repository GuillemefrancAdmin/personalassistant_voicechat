namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>A run that is due: its task, and the scheduled time it answers (local time).</summary>
public sealed record DueRun(string TaskId, DateTime ScheduledFor, bool CatchUp);

/// <summary>Decides which tasks are due and keeps one run at a time. A task whose time passed while the app was closed is due once
/// (the latest missed time), a run never starts twice for the same scheduled time, and a « once » task turns itself off after it ran.
/// The caller (the view model) asks when the app is quiet; this class does not look at the clock on its own beyond <c>time</c>.</summary>
public sealed class TaskPlanner(TaskStore store, TimeProvider time)
{
    /// <summary>How late a run must be to count as a catch-up (a missed time rather than the one just now).</summary>
    public static readonly TimeSpan CatchUpAfter = TimeSpan.FromMinutes(2);

    private readonly object _lock = new();
    private string? _running;

    private DateTime LocalNow => time.GetLocalNow().DateTime;

    /// <summary>The id of the task running, or null.</summary>
    public string? Running
    {
        get { lock (_lock) return _running; }
    }

    /// <summary>The runs due now, the earliest first; none while a task runs.</summary>
    public IReadOnlyList<DueRun> Due()
    {
        lock (_lock)
        {
            if (_running is not null) return [];
            return DueNow();
        }
    }

    private List<DueRun> DueNow()
    {
        var now = LocalNow;
        var due = new List<DueRun>();
        foreach (var task in store.All().Where(t => t.Enabled))
            if (task.Schedule.LatestDue(task.LastScheduledFor ?? task.Created, now) is { } at)
                due.Add(new DueRun(task.Id, at, now - at > CatchUpAfter));
        return [.. due.OrderBy(d => d.ScheduledFor)];
    }

    /// <summary>Starts a scheduled run. False when a task runs already or this scheduled time has already been started.</summary>
    public bool TryStart(DueRun run)
    {
        lock (_lock)
        {
            if (_running is not null) return false;
            if (store.Get(run.TaskId) is not { } task || (task.LastScheduledFor is { } last && last >= run.ScheduledFor)) return false;
            if (store.Update(run.TaskId, t => t with { LastScheduledFor = run.ScheduledFor }).Task is null) return false;
            _running = run.TaskId;
            return true;
        }
    }

    /// <summary>Starts a run the user asked for (« Lancer maintenant »): the schedule is untouched. False when a task runs already or the
    /// task does not exist.</summary>
    public bool TryStartNow(string taskId)
    {
        lock (_lock)
        {
            if (_running is not null || store.Get(taskId) is null) return false;
            _running = taskId;
            return true;
        }
    }

    /// <summary>Ends the running task, recording its last run; a « once » task whose scheduled run just ended turns itself off.</summary>
    public void Finish(string taskId, TaskRun run, bool scheduled)
    {
        lock (_lock)
        {
            store.Update(taskId, t => t with
            {
                LastRun = run,
                Enabled = scheduled && t.Schedule.Kind == TaskSchedule.OnceKind ? false : t.Enabled,
            });
            if (_running == taskId) _running = null;
        }
    }

    /// <summary>Drops the runs due now without running them (« Tâches programmées » is off): they are not caught up later. A « once » task
    /// that is skipped turns itself off.</summary>
    public int SkipDue()
    {
        lock (_lock)
        {
            var due = DueNow();
            foreach (var run in due)
                store.Update(run.TaskId, t => t with
                {
                    LastScheduledFor = run.ScheduledFor,
                    Enabled = t.Schedule.Kind == TaskSchedule.OnceKind ? false : t.Enabled,
                });
            return due.Count;
        }
    }

    /// <summary>The soonest next run among the enabled tasks, or null.</summary>
    public (ScheduledTask Task, DateTime At)? NextRun() =>
        store.All().Where(t => t.Enabled && t.NextRun is not null).Select(t => (Task: t, At: t.NextRun!.Value)).OrderBy(x => x.At)
            .Select(x => ((ScheduledTask, DateTime)?)x).FirstOrDefault();
}
