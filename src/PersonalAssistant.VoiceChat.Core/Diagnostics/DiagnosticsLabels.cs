namespace PersonalAssistant.VoiceChat.Core.Diagnostics;

/// <summary>The French label the window shows for each check id, and how a result reads.</summary>
public static class DiagnosticsLabels
{
    private static readonly Dictionary<string, string> Labels = new()
    {
        [CheckIds.Settings] = "Réglages",
        [CheckIds.Relay] = "Modèle de relais",
        [CheckIds.RelaySpeculative] = "Relais spéculatif",
        [CheckIds.GemmaText] = "Réponses (Gemma)",
        [CheckIds.GemmaAudio] = "Transcription Gemma",
        [CheckIds.Whisper] = "Transcription Whisper",
        [CheckIds.SpeakerModel] = "Reconnaissance des voix",
        [CheckIds.CommandModel] = "Commandes vocales",
        [CheckIds.WebSearch] = "Recherche web",
        [CheckIds.Voice] = "Voix (Voice Studio)",
        [CheckIds.ControlPort] = "Point de contrôle",
    };

    /// <summary>The label for a check id, including the `voice b55cfbdd` and `…-model file` forms.</summary>
    public static string For(string id)
    {
        var key = id.Split(' ')[0];
        var label = Labels.TryGetValue(key, out var l) ? l : id;
        if (id.EndsWith(" file")) label += " (fichier)";
        if (key == CheckIds.Voice && id.Length > key.Length) label += $" {id[(key.Length + 1)..]}";
        return label;
    }

    /// <summary>How a step reads in the view: ok, échoué or non configuré.</summary>
    public static string Status(CheckStep step) => step.Ok ? "ok" : step.Skipped ? "non configuré" : "échoué";

    /// <summary>Why a check does not apply, in French.</summary>
    public static string SkippedReason(CheckStep step) => $"réglez {step.SkippedBecause} pour l'utiliser";
}
