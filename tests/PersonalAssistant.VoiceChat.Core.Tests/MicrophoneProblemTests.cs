using System.Runtime.InteropServices;
using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class MicrophoneProblemTests
{
    [Fact]
    public void Access_denied_by_windows_is_denied() =>
        Assert.Equal(MicrophoneProblem.Denied, new MicrophoneUnavailableException(new COMException("denied", unchecked((int)0x80070005))).Problem);

    [Fact]
    public void Unauthorized_access_is_denied() =>
        Assert.Equal(MicrophoneProblem.Denied, new MicrophoneUnavailableException(new UnauthorizedAccessException()).Problem);

    [Theory]
    [InlineData(unchecked((int)0x80070490))] // E_NOTFOUND: no capture device
    [InlineData(unchecked((int)0x88890004))] // AUDCLNT_E_DEVICE_INVALIDATED: unplugged
    public void A_missing_or_unplugged_device_is_not_found(int hresult) =>
        Assert.Equal(MicrophoneProblem.NotFound, new MicrophoneUnavailableException(new COMException("x", hresult)).Problem);

    [Fact]
    public void The_reason_is_found_in_a_wrapped_error() =>
        Assert.Equal(MicrophoneProblem.Denied,
            new MicrophoneUnavailableException(new InvalidOperationException("wrap", new COMException("denied", unchecked((int)0x80070005)))).Problem);

    [Fact]
    public void Another_device_error_is_a_failure_with_its_text()
    {
        var e = new MicrophoneUnavailableException(new InvalidOperationException("no device"));
        Assert.Equal(MicrophoneProblem.Failed, e.Problem);
        Assert.Contains("no device", e.Message);
    }
}
