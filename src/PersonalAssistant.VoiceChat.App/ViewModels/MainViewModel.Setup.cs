using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.App.Properties;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Setup;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>A step of « Mise en route » in the window's list: its name and how it is (pending, current, completed, skipped).</summary>
public sealed record SetupStepItem(string Id, string Label, string Status)
{
    public bool IsCurrent => Status == SetupFlow.Current;
    public bool IsCompleted => Status == SetupFlow.Completed;
    public bool IsSkipped => Status == SetupFlow.Skipped;

    /// <summary>What a screen reader says for the row: « Serveur, étape en cours ».</summary>
    public override string ToString() => string.Format(Status switch
    {
        SetupFlow.Current => Strings.Setup_StepSpoken_Current,
        SetupFlow.Completed => Strings.Setup_StepSpoken_Completed,
        SetupFlow.Skipped => Strings.Setup_StepSpoken_Skipped,
        _ => Strings.Setup_StepSpoken_Pending,
    }, Label);
}

/// <summary>« Mise en route »: the guided first start (Micro, Serveur, Voix, Google, Terminé), shown in its own window
/// over the main one. The steps and their rules are Core's <see cref="SetupFlow"/>; this side supplies what each step
/// shows. While it is open, the greeting and the relances wait.</summary>
public sealed partial class MainViewModel
{
    public const string SetupOpenAction = "open";
    public const string SetupNextAction = "next";
    public const string SetupBackAction = "back";
    public const string SetupSkipAction = "skip";
    public const string SetupFinishAction = "finish";
    public const string SetupCloseAction = "close";
    public const string SetupPlaySampleAction = "play_sample";
    public const string SetupRetryMicrophoneAction = "retry_microphone";

    /// <summary>What <c>setup</c> takes.</summary>
    public static IReadOnlyList<string> SetupActions { get; } =
        [SetupOpenAction, SetupNextAction, SetupBackAction, SetupSkipAction, SetupFinishAction, SetupCloseAction, SetupPlaySampleAction, SetupRetryMicrophoneAction];

    /// <summary>The microphone preview of the Micro step: waiting for a sound, it works, nothing heard, or it failed.</summary>
    public const string MicListening = "listening";
    public const string MicWorks = "works";
    public const string MicSilent = "silent";
    public const string MicDenied = "denied";
    public const string MicMissing = "missing";

    private SetupFlow _setup = new();
    private bool _setupDone = true;
    private bool? _greetingDeferred; // the warm-up ended while « Mise en route » was open: its voiceReady, said at the end
    private MicrophoneCapture? _preview;
    private DateTime _previewStarted;
    private System.Windows.Threading.DispatcherTimer? _previewTimer;

    /// <summary>« Mise en route » was finished or closed once on this computer (remembered).</summary>
    public bool SetupDone => _setupDone;

    /// <summary>The window is open (the flow is going).</summary>
    [ObservableProperty]
    public partial bool SetupOpen { get; private set; }

    /// <summary>The step shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetupMicrophoneStep), nameof(SetupServerStep), nameof(SetupVoiceStep), nameof(SetupGoogleStep), nameof(SetupDoneStep),
        nameof(SetupCanGoBack), nameof(SetupIsLast), nameof(SetupStepTitle))]
    public partial string SetupStep { get; private set; } = SetupFlow.Microphone;

    public ObservableCollection<SetupStepItem> SetupSteps { get; } = [];

    public bool SetupMicrophoneStep => SetupStep == SetupFlow.Microphone;
    public bool SetupServerStep => SetupStep == SetupFlow.Server;
    public bool SetupVoiceStep => SetupStep == SetupFlow.Voice;
    public bool SetupGoogleStep => SetupStep == SetupFlow.Google;
    public bool SetupDoneStep => SetupStep == SetupFlow.Done;
    public bool SetupCanGoBack => !_setup.IsFirst;
    public bool SetupIsLast => _setup.IsLast;
    public string SetupStepTitle => StepLabel(SetupStep);

    /// <summary>The level of the Micro step's preview, 0 to 1.</summary>
    [ObservableProperty]
    public partial double SetupMicLevel { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetupMicText), nameof(SetupMicProblem))]
    public partial string SetupMicState { get; private set; } = MicListening;

    public string SetupMicText => SetupMicState switch
    {
        MicWorks => Strings.Setup_MicWorks,
        MicSilent => Strings.Setup_MicSilent,
        MicDenied => Strings.Setup_MicDenied,
        MicMissing => Strings.Setup_MicMissing,
        _ => Strings.Setup_MicSpeak,
    };

    /// <summary>The step shows how to allow the microphone, with « Ouvrir les paramètres du micro » and « Réessayer ».</summary>
    public bool SetupMicProblem => SetupMicState is MicSilent or MicDenied or MicMissing;

    /// <summary>The Serveur step's four lines.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SetupServiceLine> SetupServices { get; private set; } = SetupServerLines.Checking();

    public string SetupGoogleText => NotebooksAuth switch
    {
        AuthOk => Strings.Setup_GoogleConnected,
        AuthSigningIn => Strings.SignIn_ConnexionGoogleEnCoursConnecte,
        _ => Strings.Setup_GoogleNeeded,
    };

    public bool SetupGoogleConnected => NotebooksAuth == AuthOk;

    /// <summary>The window asks to be shown (true) or closed (false); <see cref="MainWindow"/> does it.</summary>
    public event Action<bool>? SetupWindowRequested;

    private void InitSetup(bool? setupDone)
    {
        _setupDone = setupDone ?? true;
        _setup = new SetupFlow(_notebookCatalog is not null);
        RefreshSetupSteps();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NotebooksAuth))
            {
                OnPropertyChanged(nameof(SetupGoogleText));
                OnPropertyChanged(nameof(SetupGoogleConnected));
            }
        };
    }

    /// <summary>The first start on this computer: called by the window once it is shown.</summary>
    internal void OpenSetupIfFirstStart()
    {
        if (_setupDone || SetupOpen) return;
        AppLog.Write("setup: first start, « Mise en route » opens");
        SetupAction(SetupOpenAction);
    }

    /// <summary>The greeting would be said now; it waits while « Mise en route » is open or about to open.</summary>
    private bool DeferGreeting(bool voiceReady)
    {
        if (!SetupOpen && _setupDone) return false;
        _greetingDeferred = voiceReady;
        AppLog.Write("greeting: waits for « Mise en route »");
        return true;
    }

    /// <summary>Does what a button of « Mise en route » does (and the agent's <c>setup</c>). Returns why it does not apply, or null.</summary>
    internal string? SetupAction(string action)
    {
        var before = SetupStep;
        string? refused = action switch
        {
            SetupOpenAction => OpenSetup(),
            SetupNextAction => _setup.Next(),
            SetupBackAction => _setup.Back(),
            SetupSkipAction => _setup.Skip(),
            SetupFinishAction => _setup.Finish(),
            SetupCloseAction => _setup.Close(),
            SetupPlaySampleAction => PlaySetupSample(),
            SetupRetryMicrophoneAction => RetrySetupMicrophone(),
            _ => $"Unknown action \"{action}\": use one of {string.Join(", ", SetupActions)}.",
        };
        if (refused is not null) return refused;
        if (action is SetupPlaySampleAction or SetupRetryMicrophoneAction) return null;
        SetupStep = _setup.Step;
        RefreshSetupSteps();
        if (!_setup.IsOpen) { EndSetup(action == SetupFinishAction ? SetupFlow.Finished : SetupFlow.Closed); return null; }
        if (action == SetupOpenAction || SetupStep != before) EnterSetupStep();
        return null;
    }

    private string? OpenSetup()
    {
        _setup.SetNotebooksOffered(_notebookCatalog is not null);
        _setup.Open();
        SetupOpen = true;
        SetupWindowRequested?.Invoke(true);
        return null;
    }

    private void EnterSetupStep()
    {
        Report("setup_step", new { step = SetupStep, index = _setup.Index, steps = _setup.Steps });
        if (SetupStep == SetupFlow.Microphone) StartSetupPreview(); else StopSetupPreview();
        if (SetupStep == SetupFlow.Microphone) RefreshMicrophones();
        if (SetupStep == SetupFlow.Server && SetupServices.All(s => s.Status == SetupServiceLine.Checking)) _ = RunSetupChecksAsync();
    }

    private void EndSetup(string outcome)
    {
        StopSetupPreview();
        SetupOpen = false;
        SetupWindowRequested?.Invoke(false);
        var first = !_setupDone;
        _setupDone = true;
        QueueSave();
        AppLog.Write($"setup: ended ({outcome})");
        Report("setup_ended", new { outcome, first_start = first });
        if (_greetingDeferred is { } voiceReady)
        {
            _greetingDeferred = null;
            GreetAtStartup(voiceReady);
        }
    }

    /// <summary>The window was closed (✕, Alt+F4, the owner closing): the flow ends as « close ».</summary>
    internal void NotifySetupWindow(bool open)
    {
        if (!open && _setup.IsOpen) SetupAction(SetupCloseAction);
    }

    private void RefreshSetupSteps()
    {
        SetupSteps.Clear();
        foreach (var step in _setup.Steps) SetupSteps.Add(new SetupStepItem(step, StepLabel(step), _setup.StatusOf(step)));
        OnPropertyChanged(nameof(SetupCanGoBack));
        OnPropertyChanged(nameof(SetupIsLast));
    }

    private static string StepLabel(string step) => step switch
    {
        SetupFlow.Microphone => Strings.Setup_Step_Microphone,
        SetupFlow.Server => Strings.Setup_Step_Server,
        SetupFlow.Voice => Strings.Setup_Step_Voice,
        SetupFlow.Google => Strings.Setup_Step_Google,
        _ => Strings.Setup_Step_Done,
    };

    [RelayCommand]
    private void OpenSetupWindow() => SetupAction(SetupOpenAction);

    [RelayCommand]
    private void SetupNext() => SetupAction(SetupNextAction);

    [RelayCommand]
    private void SetupBack() => SetupAction(SetupBackAction);

    [RelayCommand]
    private void SetupSkip() => SetupAction(SetupSkipAction);

    [RelayCommand]
    private void SetupFinish() => SetupAction(SetupFinishAction);

    [RelayCommand]
    private void PlaySetupSampleVoice() => SetupAction(SetupPlaySampleAction);

    [RelayCommand]
    private void RetrySetupMicrophoneCapture() => SetupAction(SetupRetryMicrophoneAction);

    /// <summary>« Ouvrir les paramètres du micro » of the Micro step: the Windows microphone privacy page.</summary>
    [RelayCommand]
    private void OpenMicrophoneSettings()
    {
        try { OpenUri(MicrophonePrivacyUri); }
        catch (Exception e) { AppLog.Write($"setup: microphone settings did not open ({e.Message})"); }
    }

    /// <summary>« Relancer » of the Serveur step.</summary>
    [RelayCommand]
    private Task RetrySetupChecks() => RunSetupChecksAsync();

    /// <summary>« Ouvrir Outils › Serveur » of the Serveur step.</summary>
    [RelayCommand]
    private void OpenSetupServer() => OpenTool(ServerView);

    private async Task RunSetupChecksAsync()
    {
        SetupServices = SetupServerLines.Checking();
        try
        {
            var run = await RunChecksAsync(showTools: false);
            SetupServices = SetupServerLines.From(run, Secrets);
        }
        catch (Exception e)
        {
            AppLog.Write($"setup: checks failed ({e.Message})");
        }
    }

    // ---- Voix ----

    private string? PlaySetupSample()
    {
        if (!SetupOpen) return "« Mise en route » is not open: use open first.";
        if (!SpeakAnswers) return "Reading aloud is off: turn speak on to hear the sample.";
        SpeakLine(string.Format(Strings.Setup_VoiceSample, AssistantName), Voice.Length > 0 ? Voice : null);
        Report("setup_sample", new { voice = Voice });
        return null;
    }

    // ---- Micro: a preview capture of the chosen device, with its level ----

    private string? RetrySetupMicrophone()
    {
        if (!SetupOpen || SetupStep != SetupFlow.Microphone) return "The microphone can be tried again on the Micro step only.";
        StopSetupPreview();
        StartSetupPreview();
        return null;
    }

    private void RestartSetupPreview()
    {
        if (_preview is not null) { StopSetupPreview(); StartSetupPreview(); }
    }

    private void StartSetupPreview()
    {
        if (_preview is not null) return;
        SetupMicLevel = 0;
        SetupMicState = MicListening;
        var preview = new MicrophoneCapture { DeviceId = MicrophoneChoice.Resolve(ChosenMicrophone, Microphones).DeviceId };
        preview.FrameAvailable += frame =>
        {
            var level = Math.Min(1.0, Rms(frame) * 12);
            Post(() =>
            {
                if (_preview != preview) return;
                SetupMicLevel = level;
                if (level > 0.08 && SetupMicState != MicWorks) SetupMicState = MicWorks;
            });
        };
        preview.Failed += e => Post(() => { if (_preview == preview) SetupMicFailed(e); });
        _preview = preview;
        _previewStarted = DateTime.UtcNow;
        try { _startCapture(preview); }
        catch (Exception e) { SetupMicFailed(e); return; }
        // Windows refusing the microphone to desktop apps gives silence, not an error: after a few seconds without a
        // sound the step explains how to allow it.
        _previewTimer ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, _dispatcher)
            { Interval = TimeSpan.FromSeconds(1) };
        _previewTimer.Tick -= OnPreviewTick;
        _previewTimer.Tick += OnPreviewTick;
        _previewTimer.Start();
    }

    private void OnPreviewTick(object? sender, EventArgs e)
    {
        if (_preview is null) { _previewTimer?.Stop(); return; }
        if (SetupMicState == MicListening && DateTime.UtcNow - _previewStarted > TimeSpan.FromSeconds(6)) SetupMicState = MicSilent;
    }

    private void SetupMicFailed(Exception e)
    {
        AppLog.Write($"setup: microphone preview failed ({e.Message})");
        StopSetupPreview();
        SetupMicState = MicrophoneUnavailableException.Classify(e) == MicrophoneProblem.NotFound ? MicMissing : MicDenied;
    }

    private void StopSetupPreview()
    {
        _previewTimer?.Stop();
        if (_preview is not { } preview) return;
        _preview = null;
        try { preview.Dispose(); } catch (Exception) { } // a device gone meanwhile
        SetupMicLevel = 0;
    }

    private static double Rms(float[] frame)
    {
        double sum = 0;
        foreach (var s in frame) sum += s * s;
        return frame.Length == 0 ? 0 : Math.Sqrt(sum / frame.Length);
    }
}
