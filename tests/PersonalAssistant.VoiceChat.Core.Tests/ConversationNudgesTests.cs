using PersonalAssistant.VoiceChat.Core.Nudges;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ConversationNudgesTests
{
    private static readonly DateTimeOffset Launch = new(2026, 11, 29, 20, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double seconds) => Launch.AddSeconds(seconds);

    private static ConversationNudges Nudges(NudgeTimings? timings = null) => new(timings ?? new NudgeTimings(), Launch);

    // ---- at launch

    [Fact]
    public void Nobody_speaks_relances_come_at_60_120_and_180_seconds_then_nothing_more()
    {
        var n = Nudges();
        Assert.Null(n.Due(At(59)));
        foreach (var t in new[] { 60, 120, 180 })
        {
            Assert.Null(n.Due(At(t - 1)));
            Assert.Equal(NudgeReason.Startup, n.Due(At(t)));
            n.Said(At(t), NudgeReason.Startup);
        }
        Assert.Null(n.Due(At(181)));
        Assert.Null(n.Due(At(3600)));
        Assert.Null(n.NextDue()); // and no silence relance: nobody ever spoke
    }

    [Fact]
    public void A_relance_that_waits_for_a_free_moment_schedules_the_next_from_when_it_was_said()
    {
        var n = Nudges();
        Assert.Null(n.Due(At(100), blocker: "answer"));
        Assert.Equal(NudgeReason.Startup, n.Due(At(100))); // free now: still due
        n.Said(At(100), NudgeReason.Startup);
        Assert.Null(n.Due(At(159)));
        Assert.Equal(NudgeReason.Startup, n.Due(At(160)));
    }

    [Fact]
    public void The_users_speech_ends_the_launch_relances()
    {
        var n = Nudges();
        n.Said(At(60), NudgeReason.Startup);
        n.Heard(At(90), byUser: true);
        Assert.Null(n.Due(At(130)));
        Assert.Null(n.Due(At(300)));
    }

    [Fact]
    public void An_answer_ending_does_not_end_the_launch_relances_by_itself()
    {
        var n = Nudges();
        n.Heard(At(30), byUser: false);
        Assert.Equal(NudgeReason.Startup, n.Due(At(60)));
    }

    // ---- after a long silence

    [Fact]
    public void After_ten_minutes_and_again_ten_minutes_later_then_it_waits()
    {
        var n = Nudges();
        n.Heard(At(0), byUser: true);
        Assert.Null(n.Due(At(599)));
        Assert.Equal(NudgeReason.Silence, n.Due(At(600)));
        n.Said(At(600), NudgeReason.Silence);
        Assert.Null(n.Due(At(1199)));
        Assert.Equal(NudgeReason.Silence, n.Due(At(1200)));
        n.Said(At(1200), NudgeReason.Silence);
        Assert.Null(n.Due(At(1800)));
        Assert.Null(n.Due(At(86400)));
        Assert.Null(n.NextDue());
    }

    [Fact]
    public void Any_speech_or_answer_starts_the_count_again()
    {
        var n = Nudges();
        n.Heard(At(0), byUser: true);
        n.Said(At(600), NudgeReason.Silence);
        n.Said(At(1200), NudgeReason.Silence);
        Assert.Null(n.Due(At(5000))); // waiting

        n.Heard(At(5000), byUser: true);
        Assert.Null(n.Due(At(5599)));
        Assert.Equal(NudgeReason.Silence, n.Due(At(5600)));

        n.Heard(At(5500), byUser: false); // an answer finished: later again
        Assert.Null(n.Due(At(5600)));
        Assert.Equal(NudgeReason.Silence, n.Due(At(6100)));
    }

    [Fact]
    public void Nothing_is_said_while_something_is_going_on_and_it_is_said_once_free()
    {
        var n = Nudges();
        n.Heard(At(0), byUser: true);
        foreach (var blocker in new[] { "recording", "generating", "speaking", "asleep", "paused", "registration" })
            Assert.Null(n.Due(At(700), blocker));
        Assert.Equal(NudgeReason.Silence, n.Due(At(700)));
    }

    // ---- the toggle

    [Fact]
    public void Off_nothing_is_due_and_no_next_time_is_planned()
    {
        var n = Nudges();
        n.SetEnabled(false, At(10));
        Assert.False(n.Enabled);
        Assert.Null(n.Due(At(100)));
        Assert.Null(n.NextDue());
    }

    [Fact]
    public void Turning_it_back_on_starts_over_from_then_with_no_launch_relances()
    {
        var n = Nudges();
        n.SetEnabled(false, At(10));
        n.SetEnabled(true, At(500));
        Assert.True(n.Enabled);
        Assert.Null(n.Due(At(600))); // the launch relance that was due is gone
        Assert.Null(n.Due(At(1099)));
        Assert.Equal(NudgeReason.Silence, n.Due(At(1100)));
        Assert.Equal(At(1100), n.NextDue());
    }

    [Fact]
    public void Setting_the_same_state_changes_nothing()
    {
        var n = Nudges();
        n.SetEnabled(true, At(30));
        Assert.Equal(NudgeReason.Startup, n.Due(At(60))); // not restarted by a toggle that was already on
    }

    // ---- an agent's relance, the next time, the limits

    [Fact]
    public void A_relance_asked_for_by_an_agent_changes_no_schedule()
    {
        var n = Nudges();
        n.Said(At(10), NudgeReason.Agent);
        Assert.Equal(NudgeReason.Startup, n.Due(At(60)));
        Assert.Equal(At(60), n.NextDue());
    }

    [Fact]
    public void The_next_time_is_the_launch_one_until_the_user_speaks_then_the_silence_one()
    {
        var n = Nudges(new NudgeTimings(StartupSeconds: 600, SilenceMinutes: 1));
        Assert.Equal(At(600), n.NextDue());
        n.Heard(At(0), byUser: true); // the launch relances are over, the silence ones start
        Assert.Equal(At(60), n.NextDue());
    }

    [Fact]
    public void What_the_assistant_did_before_the_user_ever_spoke_starts_no_silence_count()
    {
        var n = Nudges();
        n.Heard(At(20), byUser: false); // its greeting ended
        Assert.Equal(At(60), n.NextDue()); // still the first launch relance
        n.Said(At(60), NudgeReason.Startup);
        n.Said(At(120), NudgeReason.Startup);
        n.Said(At(180), NudgeReason.Startup);
        Assert.Null(n.NextDue()); // and no silence relance 10 minutes after the greeting
        Assert.Null(n.Due(At(7200)));
    }

    [Fact]
    public void A_count_of_zero_turns_that_kind_off_and_values_are_clamped()
    {
        var noLaunch = Nudges(new NudgeTimings(StartupCount: 0));
        Assert.Null(noLaunch.Due(At(1000)));
        Assert.Null(noLaunch.NextDue());

        var noSilence = Nudges(new NudgeTimings(SilenceCount: 0));
        noSilence.Heard(At(0), byUser: true);
        Assert.Null(noSilence.Due(At(100000)));

        var clamped = new NudgeTimings(StartupSeconds: 0, StartupCount: -3, SilenceMinutes: 0, SilenceCount: -1).Clamped();
        Assert.Equal(new NudgeTimings(5, 0, 1, 0), clamped);
        Assert.Equal(At(5), Nudges(new NudgeTimings(StartupSeconds: 1)).NextDue());
    }

    [Fact]
    public void The_default_timings_are_the_ones_of_the_spec()
    {
        var d = new NudgeTimings();
        Assert.Equal((60, 3, 10, 2), (d.StartupSeconds, d.StartupCount, d.SilenceMinutes, d.SilenceCount));
    }
}
