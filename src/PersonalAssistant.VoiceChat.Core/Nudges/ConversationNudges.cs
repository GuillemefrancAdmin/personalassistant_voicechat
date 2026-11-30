namespace PersonalAssistant.VoiceChat.Core.Nudges;

/// <summary>Why a relance (the assistant inviting the user to talk) is said.</summary>
public enum NudgeReason { Startup, Silence, Agent }

/// <summary>When relances come: at launch (<see cref="StartupSeconds"/> after launch, then at the same interval, at most
/// <see cref="StartupCount"/> times, while nobody has spoken) and after a long silence (<see cref="SilenceMinutes"/> without
/// speech or answer, at most <see cref="SilenceCount"/> times in a row). A count of 0 turns that kind off.</summary>
public sealed record NudgeTimings(int StartupSeconds = 60, int StartupCount = 3, int SilenceMinutes = 10, int SilenceCount = 2)
{
    public const int MinStartupSeconds = 5;
    public const int MinSilenceMinutes = 1;

    /// <summary>The same timings with every value in its allowed range.</summary>
    public NudgeTimings Clamped() => new(
        Math.Max(MinStartupSeconds, StartupSeconds), Math.Max(0, StartupCount),
        Math.Max(MinSilenceMinutes, SilenceMinutes), Math.Max(0, SilenceCount));
}

/// <summary>The rules of the relances, without any clock or window: the caller says what it heard (<see cref="Heard"/>), asks
/// what is due (<see cref="Due"/>) and says what it did (<see cref="Said"/>).
/// <para>At launch, while nobody has spoken, a relance is due every <c>StartupSeconds</c> up to <c>StartupCount</c> times,
/// then it waits. Once the user has been heard, silence relances count from the last thing heard or answered (any speech, any
/// question, the end of any answer starts the count again): one after <c>SilenceMinutes</c>, another that long after it, up to
/// <c>SilenceCount</c> in a row, then it waits until someone speaks. Nobody ever spoke since launch: no silence relance, the
/// launch ones were the invitation.</para>
/// <para>A relance that is due while something is going on (the caller passes the reason as the blocker) waits for a free
/// moment; it is never dropped.</para></summary>
public sealed class ConversationNudges
{
    private readonly NudgeTimings _t;
    private DateTimeOffset _nextStartup;
    private int _startupSaid;
    private bool _userSpoke;
    private DateTimeOffset? _lastHeard;
    private int _silenceSaid;
    private DateTimeOffset _nextSilence;

    public ConversationNudges(NudgeTimings timings, DateTimeOffset launchedAt)
    {
        _t = timings.Clamped();
        _nextStartup = launchedAt + TimeSpan.FromSeconds(_t.StartupSeconds);
    }

    /// <summary>Relances are on (the « Relances » toggle). Off: nothing is due.</summary>
    public bool Enabled { get; private set; } = true;

    private TimeSpan Silence => TimeSpan.FromMinutes(_t.SilenceMinutes);
    private bool StartupActive => !_userSpoke && _startupSaid < _t.StartupCount;
    private bool SilenceActive => _lastHeard is not null && _silenceSaid < _t.SilenceCount;

    /// <summary>Turns relances on or off. Turning them on starts over from <paramref name="now"/>: whoever turns the toggle is
    /// there, so launch relances are over and the first silence relance comes after the silence time.</summary>
    public void SetEnabled(bool on, DateTimeOffset now)
    {
        if (on == Enabled) return;
        Enabled = on;
        if (on) Heard(now, byUser: true);
    }

    /// <summary>Something was heard or finished at <paramref name="now"/>: the user's speech or question
    /// (<paramref name="byUser"/>, which also ends the launch relances), or the end of an answer. The silence count starts again.
    /// Something the assistant did before the user ever spoke (its greeting) does not count: the launch relances go on.</summary>
    public void Heard(DateTimeOffset now, bool byUser)
    {
        if (!byUser && _lastHeard is null) return;
        _lastHeard = now;
        _silenceSaid = 0;
        _nextSilence = now + Silence;
        if (byUser) _userSpoke = true;
    }

    /// <summary>The reason a relance is due now, or null: off, nothing due yet, or <paramref name="blocker"/> says something
    /// is going on (the relance then waits).</summary>
    public NudgeReason? Due(DateTimeOffset now, string? blocker = null)
    {
        if (!Enabled || blocker is not null) return null;
        if (StartupActive && now >= _nextStartup) return NudgeReason.Startup;
        if (SilenceActive && now >= _nextSilence) return NudgeReason.Silence;
        return null;
    }

    /// <summary>A relance was said at <paramref name="now"/>. A launch or silence relance schedules the next one of its kind
    /// (its own interval after this one, if any are left); one asked for by an agent changes nothing.</summary>
    public void Said(DateTimeOffset now, NudgeReason reason)
    {
        switch (reason)
        {
            case NudgeReason.Startup:
                _startupSaid++;
                _nextStartup = now + TimeSpan.FromSeconds(_t.StartupSeconds);
                break;
            case NudgeReason.Silence:
                _silenceSaid++;
                _nextSilence = now + Silence;
                break;
        }
    }

    /// <summary>When the next relance is planned (it may be in the past when it waits for a free moment), or null when none is
    /// (off, or nothing left to say until someone speaks).</summary>
    public DateTimeOffset? NextDue()
    {
        if (!Enabled) return null;
        DateTimeOffset? next = null;
        if (StartupActive) next = _nextStartup;
        if (SilenceActive && (next is null || _nextSilence < next)) next = _nextSilence;
        return next;
    }
}
