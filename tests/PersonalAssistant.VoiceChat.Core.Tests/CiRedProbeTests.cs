// Temporary probe for codebase-hardening 7.2: fails on purpose so the CI run turns red
// and the gate is seen reporting a failing test. Reverted as soon as the run is confirmed.
using Xunit;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class CiRedProbeTests
{
    [Fact]
    void The_ci_gate_reports_a_failing_test()
    {
        Assert.Fail("codebase-hardening 7.2: deliberate failure to prove the CI gate reports a failing test");
    }
}
