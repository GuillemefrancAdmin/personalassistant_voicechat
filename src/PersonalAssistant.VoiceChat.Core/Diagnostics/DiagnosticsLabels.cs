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

    // The tooltip of each check in « Vérifications »: what it tests, and what to do when it fails.
    private static readonly Dictionary<string, string> Helps = new()
    {
        [CheckIds.Settings] = "Vérifie que les réglages (.env et ceux modifiés dans Serveur) sont valides : adresses http(s), nombres, " +
            "choix permis. En cas d'échec, le message nomme le réglage à corriger dans Outils › Serveur.",
        [CheckIds.Relay] = "Envoie une très courte demande au modèle avancé (CONTINUE_MODEL) qui écrit la suite des réponses. " +
            "En cas d'échec : vérifie que son serveur tourne et que le nom du modèle existe dans LiteLLM.",
        [CheckIds.RelaySpeculative] = "Vérifie que le modèle avancé accepte de continuer une réponse déjà commencée, ce qui permet de le " +
            "lancer en même temps que Gemma (Réactivité Équilibré ou Rapide). Sinon, l'ordre reste « Qualité », plus lent mais correct.",
        [CheckIds.GemmaText] = "Envoie une question écrite à Gemma (LITELLM_MODEL) par LiteLLM. Sans lui, l'assistant ne peut pas répondre : " +
            "vérifie l'adresse et la clé LiteLLM, et que le modèle est chargé.",
        [CheckIds.GemmaAudio] = "Envoie un court silence à Gemma pour vérifier qu'il accepte l'audio : c'est la transcription de secours quand " +
            "Whisper n'est pas disponible.",
        [CheckIds.Whisper] = "Envoie un court silence à Whisper (WHISPER_URL) pour vérifier qu'il transcrit. En cas d'échec : vérifie " +
            "l'adresse et le modèle Whisper ; Gemma peut transcrire à sa place, moins précisément.",
        [CheckIds.SpeakerModel] = "Charge le modèle qui reconnaît ta voix et lit le fichier des voix enregistrées (« Reconnaître les voix »). " +
            "En cas d'échec : le fichier du modèle (SPEAKER_MODEL) manque ou est illisible.",
        [CheckIds.CommandModel] = "Charge le modèle Vosk des commandes vocales (« pause », « continue »…). En cas d'échec : le dossier " +
            "COMMAND_MODEL manque ou ne contient pas am\\.",
        [CheckIds.WebSearch] = "Lance une petite recherche par l'outil de LiteLLM (WEB_SEARCH_TOOL). En cas d'échec : l'outil n'existe pas " +
            "dans LiteLLM ou son service de recherche ne répond pas.",
        [CheckIds.Voice] = "Fait dire un mot à cette voix par Voice Studio, via LiteLLM. En cas d'échec : Voice Studio est arrêté, la voix " +
            "n'existe plus, ou la route voicestudio-tts manque dans LiteLLM.",
        [CheckIds.ControlPort] = "Vérifie que le point de contrôle pour une IA écoute sur son port (CONTROL_MCP_PORT). En cas d'échec : " +
            "le port est pris par une autre application, ou le jeton manque.",
    };

    /// <summary>The tooltip of a check: what it tests and what to do when it fails.</summary>
    public static string Help(string id)
    {
        var key = id.Split(' ')[0];
        if (key == CheckIds.SpeakerModel && id.EndsWith(" file"))
            return "Vérifie que le fichier du modèle de reconnaissance des voix (SPEAKER_MODEL) est présent sur cet ordinateur, sans le charger.";
        if (key == CheckIds.CommandModel && id.EndsWith(" file"))
            return "Vérifie que le dossier du modèle des commandes vocales (COMMAND_MODEL) est présent et complet, sans le charger.";
        return Helps.TryGetValue(key, out var h) ? h : "";
    }

    /// <summary>How a step reads in the view: ok, échoué or non configuré.</summary>
    public static string Status(CheckStep step) => step.Ok ? "ok" : step.Skipped ? "non configuré" : "échoué";

    /// <summary>Why a check does not apply, in French.</summary>
    public static string SkippedReason(CheckStep step) => $"réglez {step.SkippedBecause} pour l'utiliser";
}
