using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Properties;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Scheduling;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Scheduled tasks: the assistant wakes at the time of each task and works (the nightly memory check, the user's instructions).
/// <see cref="TaskPlanner"/> decides what is due, <see cref="TaskExecutor"/> does the work, and this part waits for a quiet moment, saves the
/// result in the « Tâches » conversation, notifies, says it when someone is there, and keeps it for the next question when nobody is.</summary>
public partial class MainViewModel
{
    private TaskStore _taskStore = null!;
    private TaskPlanner _planner = null!;
    private TaskExecutor _taskExecutor = null!;
    private DispatcherTimer? _taskTimer;
    private CancellationTokenSource? _taskCts;
    private string? _unreadToldFor;

    /// <summary>A task ended: the title and text of the Windows notification (the tray icon shows it).</summary>
    public event Action<string, string>? TaskNotification;

    /// <summary>« Tâches programmées »: tasks run at their time while the app runs (remembered, shared by the computer, on by default).</summary>
    [ObservableProperty]
    public partial bool ScheduledTasksEnabled { get; set; } = true;

    partial void OnScheduledTasksEnabledChanged(bool value)
    {
        AppLog.Write($"scheduled tasks: {(value ? "on" : "off")}");
        QueueSave();
    }

    /// <summary>The tasks, the memory check first.</summary>
    public ObservableCollection<TaskItemViewModel> Tasks { get; } = [];

    private void InitTasks(LiteLlmClient llm, AppSettings settings)
    {
        _taskStore = new TaskStore(TaskStore.PathNextTo(Path.GetFullPath(_preferencesPath)), _time);
        if (_taskStore.BrokenFileMovedTo is { } moved) AppLog.Write($"tasks file unreadable, set aside as {moved}");
        _planner = new TaskPlanner(_taskStore, _time);
        var check = new MemoryCheck(new MemoryMaintenanceClient(llm, settings.ContinueModel), llm, settings.ContinueModel);
        _taskExecutor = new TaskExecutor(check, CollectDay, InstructAsync, StoreName, _time);
        FillTasks();
        InitTaskForm();
    }

    /// <summary>Starts the 30 s check once the window exists (a dispatcher timer needs the UI thread). The first look is at once, so a time
    /// that passed while the app was closed is caught up.</summary>
    private void StartTaskTimer()
    {
        if (_taskTimer is not null) return;
        _taskTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(30) };
        _taskTimer.Tick += (_, _) => TaskTick();
        _taskTimer.Start();
        TaskTick();
    }

    private void TaskTick()
    {
        RefreshArchive();
        if (_planner is null) return;
        if (!ScheduledTasksEnabled)
        {
            if (_planner.SkipDue() is > 0 and var n) AppLog.Write($"scheduled tasks: {n} due run(s) skipped (the option is off)");
            return;
        }
        if (_planner.Running is not null || TaskBlocker() is not null) return;
        if (_planner.Due() is { Count: > 0 } due) _ = RunTaskAsync(due[0].TaskId, due[0]);
    }

    /// <summary>Why a task cannot start now (a short code), or null when the app is quiet.</summary>
    internal string? TaskBlocker()
    {
        if (!_nudgesReady) return "starting";
        if (IsRecording || VadState == VadState.Speech) return "recording";
        if (IsProcessing) return "generating";
        if (IsSpeaking || _speech.IsSpeaking) return "speaking";
        if (IsReplaying) return "replaying";
        if (RegistrationOpen) return "registration";
        if (OnboardingOpen) return "onboarding";
        if (SetupOpen) return "setup";
        if (IsEnrolling) return "enrolment";
        if (IsTrainingCommands) return "training";
        return null;
    }

    // ---- what a run needs

    private IReadOnlyList<DayExchange> CollectDay(DateTime day)
    {
        _store.FlushAsync().Wait();
        return MemoryCheck.Collect(_store.LoadAll(), day, TimeZoneInfo.Local, ConversationLibrary.TasksConversationId);
    }

    /// <summary>The name of a memory store for the report: the person whose voice it is, or the account's own.</summary>
    private string StoreName(string? store) =>
        store == MemoryHeaders.GuestSpeaker ? Strings.Tasks_PersonGuest
        : store is not null && _speakers.Store?.Profiles.FirstOrDefault(p => p.Id == store)?.Name is { Length: > 0 } name ? name
        : Strings.Tasks_MemoryAccount;

    /// <summary>An instruction task, answered as a typed question from its person.</summary>
    private Task<string> InstructAsync(ScheduledTask task, CancellationToken ct)
    {
        var person = task.Person is null or ScheduledTask.GuestPerson ? null : task.Person;
        var s = person is null ? _guest : _profileSettings.GetOrCopy(person, _guest);
        var request = InstructionRun.Request(task, PersonaOf(person), s.Relay, s.WebSearch, s.BrowsePages && BrowserAvailable,
            Notebooks && NotebooksAvailable, ProfileSettingsFor, PersonaOf);
        return InstructionRun.AnswerAsync(_pipeline, request, ct);
    }

    // ---- running

    /// <summary>Runs a task now or at its time. Returns why it did not start, or null.</summary>
    private async Task<string?> RunTaskAsync(string taskId, DueRun? due)
    {
        var started = due is not null ? _planner.TryStart(due) : _planner.TryStartNow(taskId);
        if (!started) return _taskStore.Get(taskId) is null ? Strings.Tasks_NotFound : Strings.Tasks_Busy;
        var task = _taskStore.Get(taskId)!;
        AppLog.Write($"task: \"{task.Name}\" starts{(due is { CatchUp: true } ? " (caught up)" : due is null ? " (asked)" : "")}");
        Report("task_started", new { id = task.Id, name = task.Name, scheduled = due is not null, catch_up = due?.CatchUp ?? false });
        FillTasks();
        _taskCts = new CancellationTokenSource();
        TaskRun run;
        try
        {
            var ct = _taskCts.Token;
            run = await Task.Run(() => _taskExecutor.RunAsync(task, due?.ScheduledFor, ct), ct);
        }
        catch (OperationCanceledException)
        {
            var now = _time.GetLocalNow().DateTime;
            run = new TaskRun { Start = now, End = now, Outcome = RunOutcome.Failed, Result = "Interrompue.", Summary = $"la tâche « {task.Name} » a été interrompue." };
        }
        var entry = _library.AppendEntry(ConversationLibrary.TasksConversationId, ConversationLibrary.TasksTitle, new SavedEntry
        {
            Kind = SavedEntry.ExchangeKind,
            Question = string.Format(Strings.Tasks_Question, task.Name, run.Start.ToString("d MMM HH:mm", System.Globalization.CultureInfo.GetCultureInfo("fr-CA"))),
            Answer = run.Result,
        });
        run = run with { Entry = entry.Number };
        _planner.Finish(task.Id, run, scheduled: due is not null);
        AppLog.Write($"task: \"{task.Name}\" {run.Outcome}: {run.Summary}");
        Report(run.Outcome == RunOutcome.Ok ? "task_completed" : "task_failed",
            new { id = task.Id, name = task.Name, outcome = run.Outcome, summary = run.Summary, entry = entry.Number });
        Deliver(task, run);
        FillTasks();
        return null;
    }

    /// <summary>« Lancer maintenant »: the run starts at once when the app is quiet; the schedule is untouched.</summary>
    internal async Task<string?> RunTaskNowAsync(string taskId)
    {
        if (TaskBlocker() is { } blocked) return $"the app is not quiet ({blocked})";
        return await RunTaskAsync(taskId, null);
    }

    /// <summary>The notification, then the voice when someone is there, else the result waits for the next question.</summary>
    private void Deliver(ScheduledTask task, TaskRun run)
    {
        var (title, text) = TaskDelivery.Notification(task, run);
        TaskNotification?.Invoke(title, text);
        var present = WindowVisible && !Asleep && SpeakAnswers && TaskBlocker() is null;
        if (present)
        {
            var spoken = task.IsMemoryCheck || run.Outcome != RunOutcome.Ok ? run.Summary : run.Result;
            if (spoken.Length > 0) SpeakLine(char.ToUpperInvariant(spoken[0]) + spoken[1..]);
            return;
        }
        _taskStore.AddUnread(new UnreadResult(task.Id, task.Name, task.Person, TaskDelivery.Body(task, run), run.End ?? run.Start));
    }

    /// <summary>The results waiting for <paramref name="person"/> are said in one sentence before the answer of message <paramref name="msg"/>
    /// (once per message).</summary>
    private void TellUnreadTasks(string? person, string messageId, SpeechMessage? answer)
    {
        if (_taskStore is null || _unreadToldFor == messageId) return;
        _unreadToldFor = messageId;
        if (TaskDelivery.UnreadSentence(_taskStore.TakeUnreadFor(person), _time.GetLocalNow().DateTime) is not { } sentence) return;
        AppLog.Write($"tasks: unread told: \"{sentence}\"");
        Report("tasks_told", new { phrase = sentence });
        ShowNotice(sentence, sticky: false);
        if (answer is not null) _speech.Enqueue(sentence, answer);
    }

    // ---- list

    private void FillTasks()
    {
        var next = _planner.NextRun();
        Tasks.Clear();
        foreach (var t in _taskStore.All())
        {
            var nextText = !t.Enabled ? Strings.Tasks_Disabled
                : t.NextRun is { } at ? string.Format(Strings.Tasks_NextRun, FormatTaskTime(at)) : Strings.Tasks_NoNextRun;
            var lastText = t.LastRun is { } r
                ? string.Format(Strings.Tasks_LastRun, FormatTaskTime(r.Start), r.Outcome == RunOutcome.Ok ? Strings.Tasks_OutcomeOk : Strings.Tasks_OutcomeFailed)
                : Strings.Tasks_NeverRun;
            Tasks.Add(new TaskItemViewModel(t, PersonName(t.Person), nextText, lastText, _planner.Running == t.Id, this));
        }
        _ = next;
        OnPropertyChanged(nameof(TasksSummary));
    }

    /// <summary>« 6 déc. 23:30 ».</summary>
    private static string FormatTaskTime(DateTime t) => t.ToString("d MMM HH:mm", System.Globalization.CultureInfo.GetCultureInfo("fr-CA"));

    private string PersonName(string? person) =>
        person is null ? Strings.Tasks_PersonNobody
        : person == ScheduledTask.GuestPerson ? Strings.Tasks_PersonGuest
        : _speakers.Store?.Profiles.FirstOrDefault(p => p.Id == person)?.Name ?? person;

    /// <summary>One line over the list: the running task, or the next run.</summary>
    public string TasksSummary => _planner?.Running is { } id && _taskStore.Get(id) is { } running ? $"⏳ {running.Name}"
        : _planner?.NextRun() is { } n ? $"{n.Task.Name} · {string.Format(Strings.Tasks_NextRun, FormatTaskTime(n.At))}" : "";

    internal void SetTaskEnabled(string id, bool enabled)
    {
        var change = _taskStore.Update(id, t => t with { Enabled = enabled });
        if (change.Error is not null) ShowError(change.Error);
        FillTasks();
        Report("tasks_changed");
    }

    /// <summary>Deletes a task after asking (the window), refused for the memory check.</summary>
    internal void DeleteTaskAfterAsking(string id)
    {
        if (_taskStore.Get(id) is not { } task) return;
        if (task.IsMemoryCheck) { ShowError(_taskStore.Remove(id)!); return; }
        var answer = System.Windows.MessageBox.Show(string.Format(Strings.Tasks_DeleteBody, task.Name), Strings.Tasks_DeleteTitle,
            System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No);
        if (answer == System.Windows.MessageBoxResult.Yes) DeleteTask(id);
    }

    /// <summary>Deletes a task without asking (an agent confirms). Returns why it was refused, or null.</summary>
    internal string? DeleteTask(string id)
    {
        if (_planner.Running == id) return Strings.Tasks_Busy;
        var refused = _taskStore.Remove(id);
        if (refused is null) AppLog.Write($"task deleted: {id}");
        FillTasks();
        Report("tasks_changed");
        return refused;
    }

    /// <summary>Opens the « Tâches » conversation, where the result of the last run is the exchange the task points to.</summary>
    internal void OpenTaskResult(string id)
    {
        if (_taskStore.Get(id)?.LastRun?.Entry is null || !_library.Open(ConversationLibrary.TasksConversationId))
        {
            ShowNotice(Strings.Tasks_ConversationEmpty, sticky: false);
            return;
        }
        ShowCurrentConversation();
    }

    // ---- form

    public IReadOnlyList<TaskChoice> TaskKinds { get; } =
    [
        new(TaskSchedule.DailyKind, Strings.Tasks_KindDaily), new(TaskSchedule.WeekdaysKind, Strings.Tasks_KindWeekdays),
        new(TaskSchedule.EveryHoursKind, Strings.Tasks_KindEveryHours), new(TaskSchedule.OnceKind, Strings.Tasks_KindOnce),
    ];

    /// <summary>Who a task is for: nobody in particular, the guest, or a recognised voice.</summary>
    public ObservableCollection<TaskChoice> TaskPeople { get; } = [];

    [ObservableProperty] public partial string TaskFormName { get; set; } = "";
    [ObservableProperty] public partial string TaskFormInstruction { get; set; } = "";
    [ObservableProperty] public partial TaskChoice? TaskFormKind { get; set; }
    [ObservableProperty] public partial string TaskFormTime { get; set; } = "08:00";
    [ObservableProperty] public partial string TaskFormDetail { get; set; } = "";
    [ObservableProperty] public partial TaskChoice? TaskFormPerson { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TaskFormTitle))] public partial string? TaskFormEditing { get; set; }
    [ObservableProperty] public partial string TaskFormError { get; set; } = "";
    [ObservableProperty] public partial bool TaskFormOpen { get; set; }

    public string TaskFormTitle => TaskFormEditing is null ? Strings.Tasks_Add : Strings.Tasks_Edit;

    private void InitTaskForm()
    {
        TaskFormKind = TaskKinds[0];
        RefreshTaskPeople();
    }

    private void RefreshTaskPeople()
    {
        TaskPeople.Clear();
        TaskPeople.Add(new TaskChoice(null, Strings.Tasks_PersonNobody));
        TaskPeople.Add(new TaskChoice(ScheduledTask.GuestPerson, Strings.Tasks_PersonGuest));
        foreach (var p in _speakers.Store?.Profiles ?? []) TaskPeople.Add(new TaskChoice(p.Id, p.Name));
        TaskFormPerson ??= TaskPeople[0];
    }

    /// <summary>The form's fields as a schedule, or why they are not one.</summary>
    internal (TaskSchedule? Schedule, string? Error) ReadTaskSchedule(string kind, string time, string detail)
    {
        var detailText = detail.Trim();
        TaskSchedule schedule;
        switch (kind)
        {
            case TaskSchedule.WeekdaysKind:
                var days = detailText.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(d => d.ToLowerInvariant()[..Math.Min(3, d.Length)])
                    .Select(d => d switch { "lun" => "mon", "mar" => "tue", "mer" => "wed", "jeu" => "thu", "ven" => "fri", "sam" => "sat", "dim" => "sun", _ => d }).ToArray();
                schedule = TaskSchedule.OnDays(time.Trim(), days);
                break;
            case TaskSchedule.EveryHoursKind:
                schedule = int.TryParse(detailText, out var hours) ? TaskSchedule.EveryHours(hours, time.Trim()) : TaskSchedule.EveryHours(0, time.Trim());
                break;
            case TaskSchedule.OnceKind:
                schedule = new TaskSchedule { Kind = TaskSchedule.OnceKind, Time = time.Trim(), Date = detailText };
                break;
            default:
                schedule = TaskSchedule.Daily(time.Trim());
                break;
        }
        return schedule.Validate() is { } error ? (null, error) : (schedule, null);
    }

    [RelayCommand]
    private void NewTask()
    {
        TaskFormEditing = null;
        TaskFormName = TaskFormInstruction = TaskFormDetail = TaskFormError = "";
        TaskFormTime = "08:00";
        TaskFormKind = TaskKinds[0];
        RefreshTaskPeople();
        TaskFormPerson = TaskPeople[0];
        TaskFormOpen = true;
    }

    [RelayCommand]
    private void CancelTaskEdit()
    {
        TaskFormOpen = false;
        TaskFormEditing = null;
        TaskFormError = "";
    }

    /// <summary>Creates the task of the form, or changes the one being edited.</summary>
    [RelayCommand]
    private void SaveTask()
    {
        var (schedule, error) = ReadTaskSchedule(TaskFormKind?.Id ?? TaskSchedule.DailyKind, TaskFormTime, TaskFormDetail);
        if (schedule is null) { TaskFormError = error!; return; }
        var person = TaskFormPerson?.Id;
        TaskChange change;
        if (TaskFormEditing is { } id)
            change = _taskStore.Update(id, t => t with
            {
                Name = TaskFormName.Trim(), Instruction = t.IsMemoryCheck ? t.Instruction : TaskFormInstruction.Trim(), Schedule = schedule, Person = person,
            });
        else
            change = _taskStore.Create(TaskFormName, TaskFormInstruction, schedule, person);
        if (change.Task is null) { TaskFormError = change.Error ?? ""; return; }
        AppLog.Write($"task {(TaskFormEditing is null ? "created" : "changed")}: \"{change.Task.Name}\" {change.Task.Schedule.Describe()}");
        CancelTaskEdit();
        FillTasks();
        Report("tasks_changed");
    }

    /// <summary>Loads a task into the form for editing.</summary>
    internal void EditTask(string id)
    {
        if (_taskStore.Get(id) is not { } t) return;
        RefreshTaskPeople();
        TaskFormEditing = id;
        TaskFormName = t.Name;
        TaskFormInstruction = t.IsMemoryCheck ? "" : t.Instruction;
        TaskFormKind = TaskKinds.FirstOrDefault(k => k.Id == t.Schedule.Kind) ?? TaskKinds[0];
        TaskFormTime = t.Schedule.Time;
        TaskFormDetail = t.Schedule.Kind switch
        {
            TaskSchedule.WeekdaysKind => string.Join(", ", t.Schedule.Days),
            TaskSchedule.EveryHoursKind => t.Schedule.Hours?.ToString() ?? "",
            TaskSchedule.OnceKind => t.Schedule.Date ?? "",
            _ => "",
        };
        TaskFormPerson = TaskPeople.FirstOrDefault(p => p.Id == t.Person) ?? TaskPeople[0];
        TaskFormError = "";
        TaskFormOpen = true;
    }

    // ---- conversations kept for the memory check

    /// <summary>How long a conversation is kept after its newest exchange: 24 h while the night's memory check runs (it rereads them), none
    /// when « Tâches programmées » or the check is off.</summary>
    internal TimeSpan ConversationKeep =>
        ScheduledTasksEnabled && _taskStore?.Get(ScheduledTask.MemoryCheckId)?.Enabled == true ? ConversationLibrary.KeptForMemoryCheck : TimeSpan.Zero;

    /// <summary>Why the conversation cannot be deleted yet (French, with the time it can), or null.</summary>
    internal string? ConversationKeptReason(string id) => _library.KeptUntil(id, ConversationKeep) is { } until
        ? string.Format(Strings.Tasks_ConversationKept, until.ToLocalTime().ToString("d MMM HH:mm", System.Globalization.CultureInfo.GetCultureInfo("fr-CA")))
        : null;

    // ---- creating a task by voice

    private TaskProposal? _pendingTask;
    private string? _pendingTaskPerson;
    private string? _pendingWhenText;

    /// <summary>A spoken question that may be about a task. Returns the sentence to say instead of an answer, or null to answer normally:
    /// the reply to « D'accord ? » (oui creates the task, non drops it), a request repeated for confirmation, or a question asking when.</summary>
    private async Task<string?> HandleTaskRequestAsync(string question, string? personId, CancellationToken ct)
    {
        if (_taskStore is null) return null;
        var person = personId is null ? null : personId;
        if (_pendingTask is { } proposal)
        {
            var owner = _pendingTaskPerson;
            _pendingTask = null;
            switch (TaskRequests.Confirm(question))
            {
                case Confirmation.Yes:
                    var made = _taskStore.Create(proposal.Name, proposal.Instruction, proposal.Schedule, owner);
                    FillTasks();
                    Report("tasks_changed");
                    if (made.Task is null) return made.Error;
                    AppLog.Write($"task created (voice): \"{made.Task.Name}\" {made.Task.Schedule.Describe()}");
                    return Strings.Tasks_VoiceDone;
                case Confirmation.No:
                    return Strings.Tasks_VoiceCancelled;
            }
        }
        if (!ScheduledTasksEnabled) return null;
        var text = _pendingWhenText is { } earlier ? $"{earlier} {question}" : question;
        if (_pendingWhenText is null && !TaskRequests.LooksScheduled(question)) return null;
        _pendingWhenText = null;
        TaskRequestReading? reading;
        try
        {
            reading = await TaskRequests.ReadAsync(_llm, Settings.ContinueModel, text, _time.GetLocalNow().DateTime, ct);
        }
        catch (Exception e) when (e is ModelException or HttpRequestException)
        {
            AppLog.Write($"task request: not read ({e.Message})");
            return null;
        }
        if (reading is null) return null;
        if (reading.Ask is { } ask)
        {
            _pendingWhenText = text;
            return ask;
        }
        _pendingTask = reading.Proposal;
        _pendingTaskPerson = person;
        return TaskRequests.Repeat(reading.Proposal!);
    }

    // ---- the control point (same code path as the view)

    private static readonly System.Globalization.CultureInfo Iso = System.Globalization.CultureInfo.InvariantCulture;

    private static string IsoTime(DateTime t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss", Iso);

    internal TaskInfo ControlTask(ScheduledTask t) => new(t.Id, t.Name, t.Kind, t.IsMemoryCheck ? Strings.Tasks_MemoryCheckHint : t.Instruction,
        new TaskScheduleInfo(t.Schedule.Kind, t.Schedule.Time, t.Schedule.Date, t.Schedule.Days, t.Schedule.Hours, t.Schedule.Describe()),
        t.Person, t.Enabled, _planner.Running == t.Id, t.Enabled && t.NextRun is { } next ? IsoTime(next) : null,
        t.LastRun is { } r ? new TaskRunInfo(IsoTime(r.Start), r.End is { } end ? IsoTime(end) : null, r.Outcome, r.Summary, r.Result, r.Entry) : null);

    internal IReadOnlyList<TaskInfo> ControlTasks() => [.. _taskStore.All().Select(ControlTask)];

    internal int TaskCount => _taskStore?.All().Count ?? 0;

    /// <summary>The name and time of the next task due, and the name of the task running, for get_state.</summary>
    internal (string? Name, string? At, string? Running) ControlTaskState()
    {
        if (_planner is null) return (null, null, null);
        var next = ScheduledTasksEnabled ? _planner.NextRun() : null;
        return (next?.Task.Name, next is { } n ? IsoTime(n.At) : null, _planner.Running is { } id ? _taskStore.Get(id)?.Name : null);
    }

    private string? ControlPerson(string? person)
    {
        if (string.IsNullOrWhiteSpace(person)) return null;
        var id = person.Trim();
        if (id == ScheduledTask.GuestPerson) return id;
        if (_speakers.Store?.Profiles.All(p => p.Id != id) != false)
            throw new ControlException($"No voice has the id \"{id}\": use one from list_speakers, \"guest\", or an empty person.");
        return id;
    }

    private static TaskSchedule ControlSchedule(TaskSchedule old, TaskChanges c) => new()
    {
        Kind = c.Schedule ?? old.Kind, Time = c.Time ?? old.Time, Date = c.Date ?? old.Date, Days = c.Days ?? old.Days, Hours = c.Hours ?? old.Hours,
    };

    internal TaskInfo ControlCreateTask(TaskChanges c)
    {
        var change = _taskStore.Create(c.Name ?? "", c.Instruction ?? "", ControlSchedule(TaskSchedule.Daily(c.Time ?? "08:00"), c), ControlPerson(c.Person), c.Enabled ?? true);
        if (change.Task is null) throw new ControlException(change.Error ?? "The task was refused.");
        AppLog.Write($"task created (control): \"{change.Task.Name}\" {change.Task.Schedule.Describe()}");
        FillTasks();
        Report("tasks_changed");
        return ControlTask(change.Task);
    }

    internal TaskInfo ControlUpdateTask(string id, TaskChanges c)
    {
        if (_taskStore.Get(id) is null) throw new ControlException($"No task has the id \"{id}\": use one from list_tasks.");
        var person = c.Person is null ? null : ControlPerson(c.Person);
        var change = _taskStore.Update(id, t => t with
        {
            Name = c.Name ?? t.Name,
            Instruction = c.Instruction ?? t.Instruction,
            Schedule = ControlSchedule(t.Schedule, c),
            Person = c.Person is null ? t.Person : person,
            Enabled = c.Enabled ?? t.Enabled,
        });
        if (change.Task is null) throw new ControlException(change.Error ?? "The change was refused.");
        FillTasks();
        Report("tasks_changed");
        return ControlTask(change.Task);
    }

    internal IReadOnlyList<TaskInfo> ControlDeleteTask(string id)
    {
        if (DeleteTask(id) is { } refused) throw new ControlException(refused);
        return ControlTasks();
    }

    /// <summary>Starts a task for an agent: refused when the app is not quiet or a task runs; otherwise it runs on, and the events tell the end.</summary>
    internal TaskInfo ControlRunTask(string id)
    {
        if (_taskStore.Get(id) is null) throw new ControlException($"No task has the id \"{id}\": use one from list_tasks.");
        if (_planner.Running is not null) throw new ControlException(Strings.Tasks_Busy);
        if (TaskBlocker() is { } blocked) throw new ControlException($"The app is not quiet ({blocked}): wait, then call again.");
        var starting = RunTaskAsync(id, null);
        if (starting.IsCompleted && starting.Result is { } refused) throw new ControlException(refused);
        return ControlTask(_taskStore.Get(id)!);
    }

    internal IReadOnlyList<TaskResultInfo> ControlTaskRuns(int limit) =>
        _library.Find(ConversationLibrary.TasksConversationId) is { } c
            ? [.. c.Entries.OrderByDescending(e => e.Number).Take(limit)
                .Select(e => new TaskResultInfo(e.Number, e.Question ?? "", IsoTime(e.Time.ToLocalTime().DateTime), e.Answer ?? ""))]
            : [];
}
