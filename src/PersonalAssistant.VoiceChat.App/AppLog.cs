using System.Diagnostics;
using System.IO;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>Diagnostic log in <c>%LOCALAPPDATA%\PersonalAssistantVoiceChat\app.log</c> (also receives
/// the Core library's <see cref="Trace"/> messages). The last recording sent to the model is
/// kept next to it as <c>last-recording.wav</c>.</summary>
public static class AppLog
{
    public static string Directory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PersonalAssistantVoiceChat");

    public static string LogPath => Path.Combine(Directory, "app.log");
    public static string LastRecordingPath => Path.Combine(Directory, "last-recording.wav");
    /// <summary>The last hands-free recording dropped as too quiet, to tune <c>VAD_MIN_VOICE_DB</c>.</summary>
    public static string LastDroppedPath => Path.Combine(Directory, "last-dropped.wav");

    private static readonly object Lock = new();

    public static void Initialize()
    {
        System.IO.Directory.CreateDirectory(Directory);
        if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1_000_000) File.Delete(LogPath);
        Trace.Listeners.Add(new LogListener());
        Write($"---- start {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    }

    public static void Write(string message)
    {
        try
        {
            lock (Lock) File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void SaveRecording(byte[] wav, bool dropped = false)
    {
        try
        {
            File.WriteAllBytes(dropped ? LastDroppedPath : LastRecordingPath, wav);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class LogListener : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { if (message is not null) AppLog.Write(message); }
    }
}
