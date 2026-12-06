using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.App.Audio;

/// <summary>The audio devices Windows offers.</summary>
public static class AudioDevices
{
    /// <summary>The active capture devices (microphones), by name. Empty when Windows cannot list them.</summary>
    public static IReadOnlyList<CaptureDevice> ListCapture()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var list = new List<CaptureDevice>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                using (device)
                    list.Add(new CaptureDevice(device.ID, device.FriendlyName));
            return [.. list.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (COMException e)
        {
            Trace.WriteLine($"[mic] cannot list capture devices: {e.Message}");
            return [];
        }
    }
}
