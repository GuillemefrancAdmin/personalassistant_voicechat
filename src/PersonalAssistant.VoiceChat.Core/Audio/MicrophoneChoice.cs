namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>A capture device Windows offers: its endpoint id and its name (« Micro (Razer Barracuda X) »).</summary>
public sealed record CaptureDevice(string Id, string Name);

/// <summary>« Micro » (Réglages › Écoute): which capture device the app records from. The choice is the device's id, or
/// <c>""</c> for « Par défaut (Windows) », which follows the Windows default device.</summary>
public static class MicrophoneChoice
{
    /// <summary>The id agents give for « Par défaut (Windows) ».</summary>
    public const string Default = "default";

    /// <summary>The stored form of a choice: <c>""</c> for the default (also « default », « par défaut », blank), else the text
    /// trimmed.</summary>
    public static string Normalize(string? choice)
    {
        var c = choice?.Trim() ?? "";
        return c.Length == 0 || c.Equals(Default, StringComparison.OrdinalIgnoreCase)
               || c.Equals("par défaut", StringComparison.OrdinalIgnoreCase) || c.Equals("par defaut", StringComparison.OrdinalIgnoreCase)
            ? ""
            : c;
    }

    /// <summary>The device a choice names among <paramref name="devices"/>: by id, else by its exact name (case ignored).
    /// Null for the default, and for a device that is not there.</summary>
    public static CaptureDevice? Find(string? choice, IReadOnlyList<CaptureDevice> devices)
    {
        var c = Normalize(choice);
        if (c.Length == 0) return null;
        return devices.FirstOrDefault(d => d.Id == c)
               ?? devices.FirstOrDefault(d => d.Id.Equals(c, StringComparison.OrdinalIgnoreCase))
               ?? devices.FirstOrDefault(d => d.Name.Equals(c, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What to open for a stored choice: the device id (null = the Windows default), and whether the chosen device
    /// is missing (unplugged or disabled), in which case the default is used.</summary>
    public static (string? DeviceId, bool Missing) Resolve(string? choice, IReadOnlyList<CaptureDevice> devices)
    {
        var c = Normalize(choice);
        if (c.Length == 0) return (null, false);
        return Find(c, devices) is { } device ? (device.Id, false) : (null, true);
    }

    /// <summary>The refusal for an unknown device, naming the known ones (control point).</summary>
    public static string Unknown(string choice, IReadOnlyList<CaptureDevice> devices) =>
        $"microphone \"{choice}\" is not a capture device here: use \"{Default}\"" +
        (devices.Count == 0 ? " (no microphone is connected)." : " or one of " + string.Join(", ", devices.Select(d => $"\"{d.Id}\" ({d.Name})")) + ".");
}
