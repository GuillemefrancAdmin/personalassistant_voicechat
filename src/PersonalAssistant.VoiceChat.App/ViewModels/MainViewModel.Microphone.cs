using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.App.Properties;
using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>A choice of « Micro »: the device id (<c>""</c> for the Windows default) and its name.</summary>
public sealed record MicrophoneOption(string Id, string Name)
{
    /// <summary>What a screen reader says for the choice.</summary>
    public override string ToString() => Name;
}

/// <summary>« Micro » (Réglages › Écoute, voice-capture « Capture from the chosen microphone »): the capture device used for
/// recording, hands-free listening, command training and enrolment (one capture serves them all). Shared by the computer,
/// remembered.</summary>
public sealed partial class MainViewModel
{
    /// <summary>The chosen device's id, or <c>""</c> for « Par défaut (Windows) ».</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MicrophoneMissingText))]
    public partial string ChosenMicrophone { get; set; } = "";

    /// <summary>The devices Windows offers now, after « Par défaut (Windows) »; a chosen device that is missing stays listed
    /// (marked) so the choice shows.</summary>
    public ObservableCollection<MicrophoneOption> MicrophoneOptions { get; } = [];

    /// <summary>The chosen device is not there (unplugged, disabled): the default is used meanwhile.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MicrophoneMissingText))]
    public partial bool MicrophoneMissing { get; set; }

    /// <summary>The line under « Micro » while the chosen device is missing.</summary>
    public string MicrophoneMissingText => MicrophoneMissing ? Strings.Microphone_Missing : "";

    /// <summary>The capture devices Windows offers (replaced in tests).</summary>
    internal Func<IReadOnlyList<CaptureDevice>> ListMicrophones { get; set; } = AudioDevices.ListCapture;

    /// <summary>The devices found by the last <see cref="RefreshMicrophones"/>.</summary>
    internal IReadOnlyList<CaptureDevice> Microphones { get; private set; } = [];

    private bool _refreshingMicrophones;

    /// <summary>Reads the devices again (Réglages shown, the state asked, a start) and applies the choice to the capture.</summary>
    internal void RefreshMicrophones()
    {
        var found = ListMicrophones();
        var unchanged = found.SequenceEqual(Microphones) && MicrophoneOptions.Count > 0
                        && MicrophoneOptions.Any(o => o.Id == ChosenMicrophone);
        Microphones = found;
        if (unchanged)
        {
            ApplyMicrophone();
            return;
        }
        _refreshingMicrophones = true;
        try
        {
            var chosen = ChosenMicrophone;
            MicrophoneOptions.Clear();
            MicrophoneOptions.Add(new MicrophoneOption("", Strings.Microphone_Default));
            foreach (var d in Microphones) MicrophoneOptions.Add(new MicrophoneOption(d.Id, d.Name));
            var (_, missing) = MicrophoneChoice.Resolve(chosen, Microphones);
            if (missing) MicrophoneOptions.Add(new MicrophoneOption(chosen, Strings.Microphone_MissingOption));
            // Clearing the list made the combo box drop its selection: put the choice back.
            ChosenMicrophone = chosen;
            OnPropertyChanged(nameof(ChosenMicrophone));
        }
        finally
        {
            _refreshingMicrophones = false;
        }
        ApplyMicrophone();
    }

    private void ApplyMicrophone()
    {
        var (id, missing) = MicrophoneChoice.Resolve(ChosenMicrophone, Microphones);
        MicrophoneMissing = missing;
        // A missing device keeps its id: MicrophoneCapture falls back to the default and opens it again once it is back.
        _mic.DeviceId = ChosenMicrophone.Length == 0 ? null : id ?? ChosenMicrophone;
    }

    partial void OnChosenMicrophoneChanged(string oldValue, string newValue)
    {
        // The combo box sets null while its list is rebuilt (RefreshMicrophones puts the choice back).
        if (_refreshingMicrophones || newValue is null) return;
        ApplyMicrophone();
        QueueSave();
        Report("microphone_changed", new { microphone = newValue.Length == 0 ? MicrophoneChoice.Default : newValue, missing = MicrophoneMissing });
        RestartSetupPreview(); // the Micro step's meter follows the device chosen
        // Hands-free listening goes on from the newly chosen device.
        if (oldValue is not null && oldValue != newValue && Listening && !IsRecording)
        {
            Listening = false;
            Listening = true;
        }
    }

    private void OnMicrophoneDeviceMissing(string id) => Post(() =>
    {
        AppLog.Write($"mic: the chosen microphone is missing, using the Windows default ({id})");
        MicrophoneMissing = true;
    });
}
