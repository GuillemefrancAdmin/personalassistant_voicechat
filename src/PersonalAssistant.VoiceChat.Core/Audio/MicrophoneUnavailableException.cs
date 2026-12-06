using System.Runtime.InteropServices;

namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>Why the microphone could not be opened.</summary>
public enum MicrophoneProblem
{
    /// <summary>Windows refuses access (Settings › Confidentialité › Microphone).</summary>
    Denied,
    /// <summary>No microphone is connected, or it was unplugged.</summary>
    NotFound,
    /// <summary>Another failure of the audio device.</summary>
    Failed,
}

/// <summary>The microphone could not be opened or stopped working, with the reason.</summary>
public sealed class MicrophoneUnavailableException(MicrophoneProblem problem, Exception inner)
    : Exception(MessageFor(problem, inner), inner)
{
    private const int EAccessDenied = unchecked((int)0x80070005);
    private const int ENotFound = unchecked((int)0x80070490);
    private const int AudclntDeviceInvalidated = unchecked((int)0x88890004);
    private const int AudclntNotFound = unchecked((int)0x80070002);

    /// <summary>The reason read from the device error.</summary>
    public MicrophoneUnavailableException(Exception inner) : this(Classify(inner), inner) { }

    public MicrophoneProblem Problem { get; } = problem;

    /// <summary>Denied for an access error (<c>E_ACCESSDENIED</c>, <see cref="UnauthorizedAccessException"/>), not found
    /// when Windows has no such device (<c>E_NOTFOUND</c>, a device that was unplugged), else failed.</summary>
    public static MicrophoneProblem Classify(Exception e) => e switch
    {
        UnauthorizedAccessException => MicrophoneProblem.Denied,
        COMException { HResult: EAccessDenied } => MicrophoneProblem.Denied,
        COMException { HResult: ENotFound or AudclntDeviceInvalidated or AudclntNotFound } => MicrophoneProblem.NotFound,
        _ when e.InnerException is { } inner => Classify(inner),
        _ when e.HResult == EAccessDenied => MicrophoneProblem.Denied,
        _ => MicrophoneProblem.Failed,
    };

    private static string MessageFor(MicrophoneProblem problem, Exception inner) => problem switch
    {
        MicrophoneProblem.Denied => "Microphone access denied by Windows.",
        MicrophoneProblem.NotFound => "No microphone found.",
        _ => $"The microphone could not be opened: {inner.Message}",
    };
}
