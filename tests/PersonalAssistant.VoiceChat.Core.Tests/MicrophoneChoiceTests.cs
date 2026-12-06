using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class MicrophoneChoiceTests
{
    private static readonly CaptureDevice[] Devices = [new("{a}", "Micro (Realtek)"), new("{b}", "Casque (Razer)")];

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("default")]
    [InlineData("DEFAULT")]
    [InlineData("Par défaut")]
    public void Default_is_stored_as_empty(string? choice) => Assert.Equal("", MicrophoneChoice.Normalize(choice));

    [Fact]
    public void The_default_follows_windows_and_is_never_missing() =>
        Assert.Equal((null, false), MicrophoneChoice.Resolve("", Devices));

    [Fact]
    public void A_present_device_is_opened_by_its_id() =>
        Assert.Equal(("{b}", false), MicrophoneChoice.Resolve("{b}", Devices));

    [Fact]
    public void An_unplugged_device_falls_back_to_the_default_and_is_reported_missing() =>
        Assert.Equal((null, true), MicrophoneChoice.Resolve("{gone}", Devices));

    [Fact]
    public void A_device_is_found_by_id_or_by_its_exact_name()
    {
        Assert.Equal("{a}", MicrophoneChoice.Find("{A}", Devices)?.Id);
        Assert.Equal("{b}", MicrophoneChoice.Find("casque (razer)", Devices)?.Id);
        Assert.Null(MicrophoneChoice.Find("Casque", Devices));
        Assert.Null(MicrophoneChoice.Find("default", Devices));
    }

    [Fact]
    public void The_refusal_names_the_known_devices_or_says_none_is_connected()
    {
        var text = MicrophoneChoice.Unknown("usb-42", Devices);
        Assert.Contains("usb-42", text);
        Assert.Contains("\"{a}\" (Micro (Realtek))", text);
        Assert.Contains("\"default\"", text);
        Assert.Contains("no microphone is connected", MicrophoneChoice.Unknown("usb-42", []));
    }
}
