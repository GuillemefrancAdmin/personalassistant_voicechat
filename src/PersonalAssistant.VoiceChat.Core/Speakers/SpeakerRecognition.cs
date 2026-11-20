using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.Core.Speakers;

/// <summary>Builds what speaker recognition runs on from the settings.</summary>
public static class SpeakerRecognition
{
    /// <summary>A relative path starts at <paramref name="appDirectory"/>.</summary>
    public static string ResolvePath(string path, string appDirectory) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(appDirectory, path));

    /// <summary>The profile file: <c>SPEAKER_PROFILES_PATH</c>, or <c>speakers.json</c> next to the preferences.</summary>
    public static string ProfilesPath(AppSettings settings, string appDirectory) =>
        settings.SpeakerProfilesPath.Length > 0
            ? ResolvePath(settings.SpeakerProfilesPath, appDirectory)
            : Path.Combine(Path.GetDirectoryName(UserPreferences.DefaultPath)!, "speakers.json");

    /// <summary>The identifier for these settings; the model and the file load on first use (the warm-up does it).</summary>
    public static SpeakerIdentifier Create(AppSettings settings, string appDirectory) =>
        new(() => Load(settings, appDirectory), settings.SpeakerThreshold, settings.SpeakerMinAudioMs);

    /// <summary>Loads the model and opens the profile file. Never throws: a failure is returned as the reason
    /// recognition is unavailable, and answers go on without a name.</summary>
    public static SpeakerComponents Load(AppSettings settings, string appDirectory)
    {
        var modelPath = ResolvePath(settings.SpeakerModel, appDirectory);
        SpeakerEmbedder? embedder = null;
        try
        {
            embedder = new SpeakerEmbedder(modelPath);
            embedder.Load();
            var store = new SpeakerProfileStore(ProfilesPath(settings, appDirectory), embedder.ModelName, embedder.Dim);
            return new SpeakerComponents(embedder, store, null);
        }
        catch (Exception e)
        {
            embedder?.Dispose();
            var reason = e is FileNotFoundException ? $"modèle introuvable ({modelPath})" : e.Message;
            return new SpeakerComponents(null, null, reason);
        }
    }
}
