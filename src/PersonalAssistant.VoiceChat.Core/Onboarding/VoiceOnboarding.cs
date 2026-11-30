using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Onboarding;

/// <summary>The spoken onboarding that follows a new profile: a few steps (about you, your assistant, voice commands), each
/// skippable, the whole put off with « plus tard » or stopped with « annuler ». Like <see cref="VoiceRegistration"/> it
/// decides only what to say and what to do; the app speaks, listens, saves and stores. One person at a time.</summary>
public sealed class VoiceOnboarding(AppSettings settings, IOnboardingHost host)
{
    private enum Phase { Idle, Offering, Running }

    private Phase _phase = Phase.Idle;
    private StepContext? _ctx;
    private OnboardingStep? _step;
    private string? _question;
    private bool _runAll;
    private OnboardingProgress _progress = new();

    public bool IsOpen => _phase != Phase.Idle;
    /// <summary>The offer to resume is open (waiting for « oui », « non » or « ne plus demander »).</summary>
    public bool IsOffering => _phase == Phase.Offering;
    public bool IsRunning => _phase == Phase.Running;
    public string? ProfileId { get; private set; }
    public string? FirstName { get; private set; }
    /// <summary>The step being run, while one is.</summary>
    public string? StepId => _phase == Phase.Running ? _step?.Id : null;
    /// <summary>What is asked now (the banner shows it).</summary>
    public string? Question => IsOpen ? _question : null;
    /// <summary>The next recording is a sample of a command: the app gives the recognizer's words to <see cref="HearCommandAsync"/>.</summary>
    public bool AwaitsCommandSample => _phase == Phase.Running && _step?.AwaitsCommandSample == true;
    /// <summary>The steps done and the state, to be kept with the person's settings after every turn.</summary>
    public OnboardingProgress Progress => _progress;

    private bool Tu => _ctx?.Tutoiement ?? host.Identity.Tutoiement;

    private OnboardingStep Create(string id) => id switch
    {
        OnboardingSteps.About => new AboutYouStep(_ctx!),
        OnboardingSteps.Assistant => new AssistantStep(_ctx!),
        OnboardingSteps.Commands => new CommandsStep(_ctx!),
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown onboarding step."),
    };

    private void Open(string profileId, string firstName, OnboardingProgress? progress)
    {
        ProfileId = profileId;
        FirstName = firstName;
        _progress = progress ?? new();
        _ctx = new StepContext(settings, host, firstName);
    }

    // ---- Starting

    /// <summary>Starts for a person, at <paramref name="fromStep"/> (that step and every later one, done or not) or, without one, at
    /// their first unfinished step (or the first when all are done, running every step again). <paramref name="announce"/>:
    /// begins with the one-sentence introduction.</summary>
    public OnboardingTurn Start(string profileId, string firstName, OnboardingProgress? progress, string? fromStep = null, bool announce = true)
    {
        if (fromStep is not null && !OnboardingSteps.IsKnown(fromStep))
            throw new ArgumentException($"Unknown step \"{fromStep}\": use {string.Join(", ", OnboardingSteps.All)}.", nameof(fromStep));
        Open(profileId, firstName, progress);
        _progress = _progress with { State = null };
        string first;
        if (fromStep is not null) { first = fromStep; _runAll = true; }
        else if (_progress.NextStep is { } next) { first = next; _runAll = false; }
        else { first = OnboardingSteps.All[0]; _runAll = true; _progress = _progress with { Done = [] }; }
        _phase = Phase.Running;
        List<Utterance> say = announce ? [new Utterance(OnboardingLines.Intro(Tu, firstName))] : [];
        return Begin(first, say, []);
    }

    /// <summary>Offers to finish what was left (a paused onboarding, when the person is recognised again).</summary>
    public OnboardingTurn Offer(string profileId, string firstName, OnboardingProgress? progress)
    {
        Open(profileId, firstName, progress);
        _phase = Phase.Offering;
        _question = OnboardingLines.ResumeOffer(Tu);
        return new OnboardingTurn([new Utterance(_question)], _question);
    }

    private OnboardingTurn Begin(string stepId, List<Utterance> say, List<OnboardingEffect> effects)
    {
        _step = Create(stepId);
        return Apply(_step.Start(), say, effects);
    }

    /// <summary>Folds a step's turn into the flow: when the step is done, the next one starts right after it, or the onboarding ends.</summary>
    private OnboardingTurn Apply(StepTurn turn, List<Utterance> prefix, List<OnboardingEffect> prefixEffects)
    {
        while (true)
        {
            prefix.AddRange(turn.Say);
            prefixEffects.AddRange(turn.Effects);
            if (!turn.Done)
            {
                _question = turn.Question ?? _question;
                return new OnboardingTurn(prefix, _question, prefixEffects, null, _step!.Id);
            }
            var finished = _step!.Id;
            _progress = _progress.With(finished);
            prefixEffects.Add(new StepFinished(finished));
            var next = NextStep(finished);
            if (next is null)
            {
                prefix.Add(new Utterance(OnboardingLines.Completed(Tu, FirstName ?? "")));
                _progress = _progress with { State = null };
                _phase = Phase.Idle;
                _step = null;
                _question = null;
                return new OnboardingTurn(prefix, null, prefixEffects, OnboardingOutcome.Completed, finished);
            }
            _step = Create(next);
            turn = _step.Start();
        }
    }

    /// <summary>The step that follows <paramref name="finished"/>: the next one in order (a resumed onboarding skips those done).</summary>
    private string? NextStep(string finished)
    {
        var order = OnboardingSteps.All;
        for (var i = order.ToList().IndexOf(finished) + 1; i < order.Count; i++)
            if (_runAll || !_progress.Done.Contains(order[i])) return order[i];
        return null;
    }

    // ---- Replies

    /// <summary>The person's reply as text (a transcript, or what an agent typed).</summary>
    public async Task<OnboardingTurn> HearAsync(string text, CancellationToken ct = default)
    {
        if (!IsOpen || string.IsNullOrWhiteSpace(text)) return OnboardingTurn.Nothing;
        var control = OnboardingReplies.Control(text);
        if (_phase == Phase.Offering) return Answer(control);
        switch (control)
        {
            case OnboardingControl.Later: return Pause();
            case OnboardingControl.Cancel: return Cancel();
            case OnboardingControl.Skip: return Apply(_step!.Skip(), [], []);
        }
        return Apply(await _step!.HearAsync(text.Trim(), ct).ConfigureAwait(false), [], []);
    }

    /// <summary>What the command recognizer heard in a recording, when a command sample was awaited.</summary>
    public async Task<OnboardingTurn> HearCommandAsync(IReadOnlyList<RecognizedWord> words, CancellationToken ct = default)
    {
        if (!AwaitsCommandSample) return OnboardingTurn.Nothing;
        return Apply(await _step!.HearCommandAsync(words, ct).ConfigureAwait(false), [], []);
    }

    /// <summary>The reply to the offer to resume.</summary>
    private OnboardingTurn Answer(OnboardingControl control)
    {
        var id = ProfileId!;
        var name = FirstName!;
        var progress = _progress;
        switch (control)
        {
            case OnboardingControl.Yes:
                return Start(id, name, progress, null, announce: false).Prefixed(OnboardingLines.Resuming(Tu));
            case OnboardingControl.No:
            case OnboardingControl.Later:
                return End(OnboardingOutcome.Paused, progress with { State = OnboardingProgress.Paused }, say: null);
            case OnboardingControl.Never:
                return End(OnboardingOutcome.Never, progress with { State = OnboardingProgress.Never }, OnboardingLines.NeverAgain(Tu));
            case OnboardingControl.Cancel:
                return End(OnboardingOutcome.Cancelled, progress with { State = OnboardingProgress.Stopped }, OnboardingLines.Cancelled(Tu));
            default: // an ordinary question after all
                return End(OnboardingOutcome.Question, progress with { State = OnboardingProgress.Paused }, say: null);
        }
    }

    // ---- Buttons and timers

    /// <summary>« Passer » (the button, or said).</summary>
    public OnboardingTurn Skip() => _phase == Phase.Running ? Apply(_step!.Skip(), [], []) : OnboardingTurn.Nothing;

    /// <summary>« Plus tard »: what is done stays done, and it is offered again.</summary>
    public OnboardingTurn Pause() => !IsOpen ? OnboardingTurn.Nothing
        : End(OnboardingOutcome.Paused, _progress with { State = OnboardingProgress.Paused }, OnboardingLines.Later(Tu));

    /// <summary>« Annuler »: stopped, and not offered again on its own.</summary>
    public OnboardingTurn Cancel() => !IsOpen ? OnboardingTurn.Nothing
        : End(OnboardingOutcome.Cancelled, _progress with { State = OnboardingProgress.Stopped }, OnboardingLines.Cancelled(Tu));

    /// <summary>No reply for too long: paused, without a word.</summary>
    public OnboardingTurn TimedOut() => !IsOpen ? OnboardingTurn.Nothing
        : End(OnboardingOutcome.Timeout, _phase == Phase.Offering ? _progress : _progress with { State = OnboardingProgress.Paused }, say: null);

    private OnboardingTurn End(OnboardingOutcome outcome, OnboardingProgress progress, string? say)
    {
        var step = _step?.Id;
        _progress = progress;
        _phase = Phase.Idle;
        _step = null;
        _question = null;
        return new OnboardingTurn(say is null ? [] : [new Utterance(say)], null, null, outcome, step);
    }
}

internal static class OnboardingTurnExtensions
{
    /// <summary>The turn with a line said first.</summary>
    public static OnboardingTurn Prefixed(this OnboardingTurn turn, string line) =>
        turn with { Say = [new Utterance(line), .. turn.Say] };
}
