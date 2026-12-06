using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Nudges;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Relances: the assistant invites the user to talk at launch and after a long silence (<see cref="ConversationNudges"/>
/// decides when, <see cref="NudgeWriter"/> what), says it in the active voice, shows it as a notice, and gives it with the
/// next question so a short reply makes sense.</summary>
public partial class MainViewModel
{
    private ConversationNudges _nudges = null!;
    private NudgeWriter _nudgeWriter = null!;
    private DispatcherTimer? _nudgeTimer;
    private bool _nudgesReady;   // the warm-up is over (the voice can speak)
    private bool _nudgeBusy;     // a relance is being written
    private bool _nudgeSpeaking; // the voice is saying a relance: its end is not « something heard »
    private readonly List<string> _recentNudges = [];
    private string? _lastFallbackNudge;
    private string? _pendingNudge;
    private DateTimeOffset _pendingNudgeAt;
    private string? _lastAnswerText;
    private DateTimeOffset _lastAnswerAt;
    private int _nudgeTicks;

    /// <summary>How long a relance stays the context of the next question.</summary>
    private static readonly TimeSpan PendingNudgeLife = TimeSpan.FromMinutes(2);
    /// <summary>How long the last answer stays the memory context of the next question.</summary>
    private static readonly TimeSpan LastAnswerLife = TimeSpan.FromMinutes(10);

    /// <summary>« Relances »: the assistant invites the user to talk (remembered, shared by the computer, on by default).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NudgeTooltip), nameof(NudgeToggleLabel))]
    public partial bool NudgesEnabled { get; set; } = true;

    partial void OnNudgesEnabledChanged(bool value)
    {
        _nudges?.SetEnabled(value, _time.GetUtcNow());
        if (!value) _pendingNudge = null;
        AppLog.Write($"nudges: {(value ? "on" : "off")}");
        QueueSave();
    }

    /// <summary>The centre toggle's text.</summary>
    public string NudgeToggleLabel => NudgesEnabled ? Strings.Nudges_RelancesOn : Strings.Nudges_RelancesOff;

    /// <summary>Seconds until the next relance (0 when it waits for a free moment), or null when none is planned.</summary>
    public double? NextNudgeSeconds => _nudges?.NextDue() is { } due ? Math.Max(0, (due - _time.GetUtcNow()).TotalSeconds) : null;

    /// <summary>The centre toggle's tooltip: what it does and when the next relance comes.</summary>
    public string NudgeTooltip
    {
        get
        {
            var what = Strings.Nudges_RelancesLAssistantTInvite;
            if (!NudgesEnabled) return what + Strings.Nudges_DesactiveesCliquePourLesActiver;
            var next = NextNudgeSeconds is { } s
                ? s < 60 ? string.Format(Strings.Nudges_ProchaineDansS, Math.Ceiling(s)) : string.Format(Strings.Nudges_ProchaineDansMin, Math.Ceiling(s / 60))
                : Strings.Nudges_AucunePrevueTantQuePersonne;
            return what + next + Strings.Nudges_CliquePourLesDesactiver;
        }
    }

    private void InitNudges(LiteLlmClient llm)
    {
        _nudges = new ConversationNudges(new NudgeTimings(Settings.NudgeStartupSeconds, Settings.NudgeStartupCount,
            Settings.NudgeSilenceMinutes, Settings.NudgeSilenceCount), _time.GetUtcNow());
        _nudgeWriter = new NudgeWriter(llm, Settings);
    }

    /// <summary>Starts the 1 s check, once the window exists (a dispatcher timer needs the UI thread).</summary>
    private void StartNudgeTimer()
    {
        if (_nudgeTimer is not null) return;
        _nudgeTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _nudgeTimer.Tick += (_, _) => NudgeTick();
        _nudgeTimer.Start();
    }

    /// <summary>Something was heard (the user's speech or question) or finished (an answer): the silence count starts again.</summary>
    private void NoteHeard(bool byUser) => _nudges?.Heard(_time.GetUtcNow(), byUser);

    private void NudgeTick()
    {
        if (++_nudgeTicks % 5 == 0) OnPropertyChanged(nameof(NudgeTooltip));
        if (_nudgeBusy || _nudges is null) return;
        if (_nudges.Due(_time.GetUtcNow(), NudgeBlocker()) is { } reason) _ = NudgeNowAsync(reason);
    }

    /// <summary>Why a relance cannot be said now (a short code), or null when the moment is free.</summary>
    internal string? NudgeBlocker()
    {
        if (!_nudgesReady) return "starting";
        if (_nudgeBusy) return "busy";
        if (Mode != Core.Llm.PipelineMode.Answer) return "transcribe_mode";
        if (!SpeakAnswers) return "speech_off";
        if (VadState == VadState.Off) return "not_listening";
        if (IsRecording || VadState == VadState.Speech) return "recording";
        if (IsProcessing) return "generating";
        if (IsSpeaking || _speech.IsSpeaking) return "speaking";
        if (IsReplaying) return "replaying";
        if (RegistrationOpen) return "registration";
        if (OnboardingOpen) return "onboarding";
        if (SetupOpen) return "setup";
        if (IsEnrolling) return "enrolment";
        if (IsTrainingCommands) return "training";
        if (Asleep) return "asleep";
        if (AnswerPaused || _pausedByBargeIn) return "paused";
        return null;
    }

    /// <summary>What a blocker code means, for an agent's refused <c>nudge</c>.</summary>
    internal static string NudgeBlockerText(string code) => code switch
    {
        "off" => "relances are off (the « Relances » toggle)",
        "starting" => "the app is still starting",
        "busy" => "a relance is already being prepared",
        "transcribe_mode" => "the app is in Transcrire mode",
        "speech_off" => "reading aloud is off",
        "not_listening" => "hands-free listening is off",
        "recording" => "the user is speaking or recording",
        "generating" => "an answer is in progress",
        "speaking" => "the assistant is speaking",
        "replaying" => "a replay is playing",
        "registration" => "a voice registration is open",
        "enrolment" => "a voice enrolment is in progress",
        "onboarding" => "the onboarding is in progress",
        "setup" => "« Mise en route » is open",
        "training" => "command training is in progress",
        "asleep" => "the assistant is asleep",
        "paused" => "the answer is paused",
        _ => code,
    };

    /// <summary>Writes and says a relance now, on the path of the timed ones. Returns it, or why it could not be said.</summary>
    internal async Task<(NudgeText? Said, string? Refusal)> NudgeNowAsync(NudgeReason reason)
    {
        if (!NudgesEnabled) return (null, NudgeBlockerText("off"));
        if (NudgeBlocker() is { } blocked) return (null, NudgeBlockerText(blocked));
        _nudgeBusy = true;
        NudgeText nudge;
        try
        {
            nudge = await _nudgeWriter.WriteAsync([.. _recentNudges], _lastFallbackNudge, CancellationToken.None, ActivePersona());
        }
        finally
        {
            _nudgeBusy = false;
        }
        // Something may have started while the model wrote it: then it is not said (a timed one stays due).
        if (!NudgesEnabled) return (null, NudgeBlockerText("off"));
        if (NudgeBlocker() is { } now)
        {
            AppLog.Write($"nudge: not said ({now}): \"{nudge.Text}\"");
            return (null, NudgeBlockerText(now));
        }
        SayNudge(nudge, reason);
        return (nudge, null);
    }

    private void SayNudge(NudgeText nudge, NudgeReason reason)
    {
        var now = _time.GetUtcNow();
        _nudges.Said(now, reason);
        _recentNudges.Add(nudge.Text);
        if (_recentNudges.Count > 3) _recentNudges.RemoveAt(0);
        if (!nudge.FromMemory) _lastFallbackNudge = nudge.Text;
        _pendingNudge = nudge.Text;
        _pendingNudgeAt = now;
        var why = reason.ToString().ToLowerInvariant();
        AppLog.Write($"nudge: \"{nudge.Text}\" ({why}, {(nudge.FromMemory ? "memory" : "general")})");
        Report("nudged", new { phrase = nudge.Text, reason = why, from_memory = nudge.FromMemory });
        ShowNotice(nudge.Text, sticky: false);
        _nudgeSpeaking = true;
        SpeakLine(nudge.Text);
        OnPropertyChanged(nameof(NudgeTooltip));
    }

    /// <summary>The voice stopped: the end of an answer counts as heard, the end of a relance does not.</summary>
    private void NudgeVoiceStopped()
    {
        if (_nudgeSpeaking) _nudgeSpeaking = false;
        else NoteHeard(byUser: false);
    }

    /// <summary>The relance said last, for the next question (then forgotten); null when none or too old.</summary>
    private string? TakePendingNudge()
    {
        var nudge = _pendingNudge;
        _pendingNudge = null;
        return nudge is not null && _time.GetUtcNow() - _pendingNudgeAt <= PendingNudgeLife ? nudge : null;
    }

    /// <summary>The last answer, when recent: its last sentence is the memory context of the next question.</summary>
    private string? RecentAnswer() =>
        _lastAnswerText is { Length: > 0 } text && _time.GetUtcNow() - _lastAnswerAt <= LastAnswerLife ? text : null;

    private void RememberAnswer(string shown)
    {
        _lastAnswerText = shown;
        _lastAnswerAt = _time.GetUtcNow();
    }
}
