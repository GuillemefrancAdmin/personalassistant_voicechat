using System.IO;
using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>« Micro » in Réglages › Écoute (voice-capture « Capture from the chosen microphone »).</summary>
public sealed class MicrophoneChoiceTests
{
    private static readonly CaptureDevice[] Two = [new("{a}", "Micro (Realtek)"), new("{b}", "Casque (Razer)")];

    private static TestWindow Window(IReadOnlyList<CaptureDevice> devices)
    {
        var window = new TestWindow();
        window.View.ListMicrophones = () => devices;
        window.View.RefreshMicrophones();
        return window;
    }

    [Fact]
    public void The_choices_are_the_windows_default_then_each_device()
    {
        using var window = Window(Two);
        Assert.Equal(["", "{a}", "{b}"], window.View.MicrophoneOptions.Select(o => o.Id));
        Assert.Equal("Par défaut (Windows)", window.View.MicrophoneOptions[0].Name);
        Assert.Null(window.View.Microphone.DeviceId); // the default until one is chosen
    }

    [Fact]
    public void The_chosen_device_is_what_the_capture_opens()
    {
        using var window = Window(Two);
        window.View.ChosenMicrophone = "{b}";
        Assert.Equal("{b}", window.View.Microphone.DeviceId);
        Assert.False(window.View.MicrophoneMissing);
        window.View.ChosenMicrophone = "";
        Assert.Null(window.View.Microphone.DeviceId);
    }

    [Fact]
    public void An_unplugged_device_shows_the_missing_line_and_stays_chosen()
    {
        var devices = new List<CaptureDevice>(Two);
        using var window = new TestWindow();
        window.View.ListMicrophones = () => devices;
        window.View.RefreshMicrophones();
        window.View.ChosenMicrophone = "{b}";

        devices.RemoveAt(1); // unplugged
        window.View.RefreshMicrophones();

        Assert.True(window.View.MicrophoneMissing);
        Assert.Contains("n'est pas branché", window.View.MicrophoneMissingText);
        Assert.Equal("{b}", window.View.ChosenMicrophone);
        Assert.Contains(window.View.MicrophoneOptions, o => o.Id == "{b}"); // still shown as chosen
        Assert.Equal("{b}", window.View.Microphone.DeviceId); // the capture falls back to the default until it is back

        devices.Add(Two[1]); // plugged back in
        window.View.RefreshMicrophones();
        Assert.False(window.View.MicrophoneMissing);
    }

    [Fact]
    public void The_choice_is_remembered()
    {
        string saved;
        using (var window = Window(Two))
        {
            window.View.ChosenMicrophone = "{a}";
            window.View.Dispose(); // writes what is waiting
            saved = File.ReadAllText(window.PreferencesPath);
        }
        Assert.Contains("\"microphone\": \"{a}\"", saved.Replace("\"microphone\":\"{a}\"", "\"microphone\": \"{a}\""));
    }
}
