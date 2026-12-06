using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Properties;
using PersonalAssistant.VoiceChat.Core.Scheduling;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>A scheduled task as the « Tâches » view lists it.</summary>
public sealed partial class TaskItemViewModel(ScheduledTask task, string personText, string nextText, string lastText, bool running, MainViewModel owner)
    : ObservableObject
{
    public string Id { get; } = task.Id;
    public string Name { get; } = task.Name;
    public string Instruction { get; } = task.IsMemoryCheck ? Strings.Tasks_MemoryCheckHint : task.Instruction;
    public string ScheduleText { get; } = task.Schedule.Describe();
    public string PersonText { get; } = personText;
    public string NextRunText { get; } = nextText;
    public string LastRunText { get; } = lastText;
    public bool IsMemoryCheck { get; } = task.IsMemoryCheck;
    public bool CanDelete => !IsMemoryCheck;
    public bool Running { get; } = running;
    public bool HasResult { get; } = task.LastRun?.Entry is not null;
    public bool LastFailed { get; } = task.LastRun?.Outcome == RunOutcome.Failed;

    public override string ToString() => Name;

    /// <summary>The on / off check box; turning it changes the task.</summary>
    public bool Enabled
    {
        get => task.Enabled;
        set
        {
            if (value != task.Enabled) owner.SetTaskEnabled(Id, value);
        }
    }

    [RelayCommand]
    private Task RunNow() => owner.RunTaskNowAsync(Id);

    [RelayCommand]
    private void Edit() => owner.EditTask(Id);

    [RelayCommand]
    private void Delete() => owner.DeleteTaskAfterAsking(Id);

    [RelayCommand]
    private void OpenResult() => owner.OpenTaskResult(Id);
}

/// <summary>A choice of the « Quand » or « Pour » lists of the task form.</summary>
public sealed record TaskChoice(string? Id, string Label)
{
    public override string ToString() => Label;
}
