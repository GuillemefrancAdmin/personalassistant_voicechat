using System.Globalization;

namespace PersonalAssistant.VoiceChat.Core.Configuration;

/// <summary>How a setting is edited in the « Serveur » view.</summary>
public enum SettingKind
{
    /// <summary>One line of text (an address, a model name, a path).</summary>
    Text,
    /// <summary>A key or token: masked until shown, never returned to an agent.</summary>
    Secret,
    /// <summary>A number.</summary>
    Number,
    /// <summary>On or off.</summary>
    Bool,
    /// <summary>A long text (a prompt, a sentence said aloud).</summary>
    Prompt,
}

/// <summary>One <c>.env</c> setting: its key, the group and French label the « Serveur » view shows, how it is edited, and
/// how to read its value in force from <see cref="AppSettings"/>.</summary>
public sealed record SettingInfo(string Key, string Group, string Label, SettingKind Kind, Func<AppSettings, string> Read)
{
    public bool Secret => Kind == SettingKind.Secret;

    /// <summary>The tooltip: what it does, what value it takes, its default (<see cref="SettingsHelp"/>).</summary>
    public string Help => SettingsHelp.For(Key);
}

/// <summary>Every setting <see cref="AppSettings.FromValues"/> reads, for the « Serveur » view and the control point
/// (a Core test fails when a key is missing here).</summary>
public static class SettingsCatalog
{
    public const string Connections = "Connexions";
    public const string Models = "Modèles";
    public const string Voice = "Voix";
    public const string Listening = "Écoute";
    public const string Answer = "Réponse";
    public const string Web = "Recherche et pages web";
    public const string Recognition = "Reconnaissance";
    public const string Control = "Contrôle IA";
    public const string Updates = "Mises à jour";
    public const string Prompts = "Prompts et phrases";
    /// <summary>The computer's own assistant identity, in « Serveur »: what the guest and a person who chose nothing get. Each
    /// person (and the guest) changes theirs at once in the « Assistant » view.</summary>
    public const string AssistantDefaults = "Assistant (valeurs de l'ordinateur)";
    /// <summary>Shown in the « Assistant » view, not in « Serveur »: what the models are told about who the assistant is.</summary>
    public const string AssistantIdentity = "Identité";
    /// <summary>Shown in the « Assistant » view, not in « Serveur »: what it says by itself.</summary>
    public const string AssistantPhrases = "Phrases";

    /// <summary>Shown in the « Assistant » view, not in « Serveur »: when and how it invites the user to talk.</summary>
    public const string AssistantNudges = "Relances";

    /// <summary>The groups the « Assistant » view shows (and « Serveur » leaves out).</summary>
    public static bool IsAssistantGroup(string group) => group is AssistantIdentity or AssistantPhrases or AssistantNudges;

    private static string N(double? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "";
    private static string N(int? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "";
    private static string B(bool v) => v ? "true" : "false";

    public static readonly IReadOnlyList<SettingInfo> All =
    [
        new("LITELLM_BASE_URL", Connections, "Adresse du proxy LiteLLM", SettingKind.Text, s => s.LiteLlmBaseUrl),
        new("LITELLM_API_KEY", Connections, "Clé LiteLLM", SettingKind.Secret, s => s.LiteLlmApiKey),

        new("LITELLM_MODEL", Models, "Modèle rapide (Gemma)", SettingKind.Text, s => s.LiteLlmModel),
        new("CONTINUE_MODEL", Models, "Modèle avancé du relais (vide : relais désactivé)", SettingKind.Text, s => s.ContinueModel),
        new("CONTINUE_MODEL_FAST", Models, "Modèle avancé rapide (Réactivité Rapide)", SettingKind.Text, s => s.ContinueModelFast),
        new("CONTINUE_REASONING_EFFORT", Models, "Effort de raisonnement du modèle avancé", SettingKind.Text, s => s.ContinueReasoningEffort),
        new("WHISPER_MODEL", Models, "Modèle Whisper", SettingKind.Text, s => s.WhisperModel),
        new("WHISPER_LANGUAGE", Models, "Langue donnée à Whisper (vide : détectée)", SettingKind.Text, s => s.WhisperLanguage),
        new("ANSWER_FROM_TEXT", Models, "Répondre à partir du texte transcrit", SettingKind.Bool, s => B(s.AnswerFromText)),
        new("TRANSCRIBE_TEMPERATURE", Models, "Température de la transcription (vide : non envoyée)", SettingKind.Number, s => N(s.TranscribeTemperature)),

        new("VOICE_STUDIO_MODEL", Voice, "Modèle de synthèse", SettingKind.Text, s => s.VoiceStudioModel),
        new("VOICE_STUDIO_VOICE", Voice, "Voix par défaut", SettingKind.Text, s => s.VoiceStudioVoice),
        new("VOICE_STUDIO_LANGUAGE", Voice, "Langue de la voix (vide : devinée)", SettingKind.Text, s => s.VoiceStudioLanguage),
        new("VOICE_STUDIO_NUM_STEP", Voice, "Étapes de synthèse (vide : celles du moteur)", SettingKind.Number, s => N(s.VoiceStudioNumStep)),
        new("VOICE_STUDIO_SEED", Voice, "Graine de la voix (vide : au hasard)", SettingKind.Number, s => N(s.VoiceStudioSeed)),
        new("VOICE_STUDIO_VOICES", Voice, "Voix proposées (séparées par des virgules ; vide : toutes)", SettingKind.Text, s => string.Join(",", s.VoiceStudioVoices)),

        new("VAD_MIN_VOICE_DB", Listening, "Niveau minimal d'une voix (dBFS)", SettingKind.Number, s => N(s.VadMinVoiceDb)),
        new("ECHO_MARGIN_DB", Listening, "Marge au-dessus de l'écho de l'assistant (dB)", SettingKind.Number, s => N(s.EchoMarginDb)),
        new("EARLY_TRANSCRIPT_AFTER_MS", Listening, "Transcription anticipée après une pause de (ms)", SettingKind.Number, s => N(s.EarlyTranscriptAfterMs)),
        new("TURN_CONTINUES_PAUSE_MS", Listening, "Pause quand la phrase continue (ms)", SettingKind.Number, s => N(s.TurnContinuesPauseMs)),
        new("VAD_PAUSE_RAPIDE_MS", Listening, "Pause en fin de phrase, Rapide (ms)", SettingKind.Number, s => N(s.VadPauseRapideMs)),
        new("VAD_PAUSE_NORMAL_MS", Listening, "Pause ambiguë, Rapide (ms)", SettingKind.Number, s => N(s.VadPauseNormalMs)),
        new("VAD_PAUSE_EQUILIBRE_MS", Listening, "Pause en fin de phrase, Équilibré (ms)", SettingKind.Number, s => N(s.VadPauseEquilibreMs)),

        new("ASSISTANT_NAME", AssistantDefaults, "Prénom", SettingKind.Text, s => s.AssistantName),
        new("ASSISTANT_SEX", AssistantDefaults, "Sexe (homme ou femme)", SettingKind.Text, s => s.AssistantSex),
        new("ASSISTANT_CHARACTER_PROMPT", AssistantDefaults, "Caractère", SettingKind.Prompt, s => s.AssistantCharacterPrompt),
        new("ASSISTANT_TUTOIEMENT", AssistantDefaults, "Tutoyer (décoché : vouvoyer)", SettingKind.Bool, s => B(s.AssistantTutoiement)),
        new("ASSISTANT_IDENTITY_PROMPT", AssistantIdentity, "Ce que le modèle sait de son nom", SettingKind.Prompt, s => s.AssistantIdentityPrompt),
        new("ONBOARDING_ABOUT_QUESTIONS", AssistantPhrases, "Questions pour faire connaissance", SettingKind.Prompt, s => s.OnboardingAboutQuestions),
        new("ONBOARDING_CHARACTER_PROMPT", AssistantPhrases, "Écrire le caractère décrit par la personne", SettingKind.Prompt, s => s.OnboardingCharacterPrompt),
        new("ASSISTANT_SEX_PROMPT", AssistantIdentity, "Ce que le modèle sait de son sexe", SettingKind.Prompt, s => s.AssistantSexPrompt),
        new("SPEAKER_SEX_PROMPT", AssistantIdentity, "Ce que le modèle sait du sexe de la personne", SettingKind.Prompt, s => s.SpeakerSexPrompt),
        new("SPEAKER_ABOUT_PROMPT", AssistantIdentity, "Ce que la personne a dit d'elle-même", SettingKind.Prompt, s => s.SpeakerAboutPrompt),
        new("SPEAKER_SINCE_PROMPT", AssistantIdentity, "Depuis quand l'assistant est à son service", SettingKind.Prompt, s => s.SpeakerSincePrompt),
        new("RELAY_MAX_WORDS", Answer, "Mots au plus dans l'introduction de recherche", SettingKind.Number, s => N(s.RelayMaxWords)),
        new("RELAY_FAST_MS", Answer, "Modèle avancé jugé rapide sous (ms)", SettingKind.Number, s => N(s.RelayFastMs)),
        new("CONVERSATION_MAX_CHARS", Answer, "Caractères de conversation envoyés au plus", SettingKind.Number, s => N(s.ConversationMaxChars)),

        new("WEB_SEARCH_TOOL", Web, "Outil de recherche LiteLLM (vide : recherche désactivée)", SettingKind.Text, s => s.WebSearchTool),
        new("WEB_SEARCH_MAX_RESULTS", Web, "Résultats par recherche", SettingKind.Number, s => N(s.WebSearchMaxResults)),
        new("WEB_SEARCH_MAX_CALLS", Web, "Recherches par réponse (sans effet)", SettingKind.Number, s => N(s.WebSearchMaxCalls)),
        new("BROWSER_CHANNEL", Web, "Navigateur (msedge ou chrome)", SettingKind.Text, s => s.BrowserChannel),
        new("BROWSE_INITIAL_PAGES", Web, "Pages de résultats ouvertes", SettingKind.Number, s => N(s.BrowseInitialPages)),
        new("BROWSE_MAX_PAGES", Web, "Pages lues au plus par réponse", SettingKind.Number, s => N(s.BrowseMaxPages)),
        new("BROWSE_PAGE_TIMEOUT_MS", Web, "Délai par page (ms)", SettingKind.Number, s => N(s.BrowsePageTimeoutMs)),
        new("BROWSE_TOTAL_TIMEOUT_MS", Web, "Délai total de lecture (ms)", SettingKind.Number, s => N(s.BrowseTotalTimeoutMs)),
        new("BROWSE_MAX_CHARS", Web, "Caractères lus par page", SettingKind.Number, s => N(s.BrowseMaxChars)),
        new("BROWSE_SCREENSHOTS", Web, "Captures d'écran des pages au modèle", SettingKind.Bool, s => B(s.BrowseScreenshots)),
        new("NOTEBOOK_SERVER", Web, "Serveur MCP NotebookLM du proxy", SettingKind.Text, s => s.NotebookServer),
        new("NOTEBOOK_LIST_TOOL", Web, "Outil qui liste les carnets (vide : carnets désactivés)", SettingKind.Text, s => s.NotebookListTool),
        new("NOTEBOOK_ASK_TOOL", Web, "Outil qui interroge un carnet (vide : carnets désactivés)", SettingKind.Text, s => s.NotebookAskTool),
        new("NOTEBOOK_TIMEOUT_MS", Web, "Attente maximale d'un carnet (ms)", SettingKind.Number, s => N(s.NotebookTimeoutMs)),
        new("NOTEBOOK_LIST_CACHE_S", Web, "Liste des carnets relue après (secondes)", SettingKind.Number, s => N(s.NotebookListCacheS)),
        new("NOTEBOOK_WAIT_AFTER_MS", Web, "Première phrase d'attente d'un carnet après (ms)", SettingKind.Number, s => N(s.NotebookWaitAfterMs)),
        new("NOTEBOOK_WAIT_REPEAT_MS", Web, "Phrase d'attente répétée toutes les (ms, 0 : une fois)", SettingKind.Number, s => N(s.NotebookWaitRepeatMs)),

        new("SPEAKER_MODEL", Recognition, "Modèle de reconnaissance des voix", SettingKind.Text, s => s.SpeakerModel),
        new("SPEAKER_PROFILES_PATH", Recognition, "Fichier des voix (vide : à côté des préférences)", SettingKind.Text, s => s.SpeakerProfilesPath),
        new("SPEAKER_THRESHOLD", Recognition, "Seuil de reconnaissance (0 à 1)", SettingKind.Number, s => N(s.SpeakerThreshold)),
        new("SPEAKER_MIN_AUDIO_MS", Recognition, "Parole minimale pour reconnaître (ms)", SettingKind.Number, s => N(s.SpeakerMinAudioMs)),
        new("COMMAND_MODEL", Recognition, "Modèle des commandes vocales", SettingKind.Text, s => s.CommandModel),

        new("CONTROL_MCP_ENABLED", Control, "Point de contrôle pour une IA", SettingKind.Bool, s => B(s.ControlMcpEnabled)),
        new("CONTROL_MCP_PORT", Control, "Port du point de contrôle", SettingKind.Number, s => N(s.ControlMcpPort)),
        new("CONTROL_MCP_TOKEN", Control, "Jeton du point de contrôle", SettingKind.Secret, s => s.ControlMcpToken),

        new("GITHUB_UPDATE_REPO", Updates, "Dépôt GitHub des versions (owner/nom)", SettingKind.Text, s => s.GitHubUpdateRepo),
        new("GITHUB_UPDATE_TOKEN", Updates, "Jeton GitHub de lecture des versions", SettingKind.Secret, s => s.GitHubUpdateToken),
        new("UPDATE_CHECK_HOURS", Updates, "Vérifier les mises à jour toutes les (heures, 0 : jamais seul)", SettingKind.Number, s => N(s.UpdateCheckHours)),

        new("OPENER_PROMPT", Prompts, "Première phrase (Gemma)", SettingKind.Prompt, s => s.OpenerPrompt),
        new("CONTINUE_PROMPT", Prompts, "Suite (modèle avancé)", SettingKind.Prompt, s => s.ContinuePrompt),
        new("CONTINUE_SPECULATIVE_PROMPT", Prompts, "Suite anticipée (modèle avancé)", SettingKind.Prompt, s => s.ContinueSpeculativePrompt),
        new("ANSWER_TEXT_PROMPT", Prompts, "Réponse sans relais", SettingKind.Prompt, s => s.AnswerTextPrompt),
        new("ANSWER_PROMPT", Prompts, "Réponse à partir de l'audio", SettingKind.Prompt, s => s.AnswerPrompt),
        new("TRANSCRIBE_PROMPT", Prompts, "Transcription (Gemma)", SettingKind.Prompt, s => s.TranscribePrompt),
        new("EXPRESSIVE_PROMPT", Prompts, "Expressions (rires, soupirs)", SettingKind.Prompt, s => s.ExpressivePrompt),
        new("EMOTION_PROMPT", Prompts, "Émotion de la voix", SettingKind.Prompt, s => s.EmotionPrompt),
        new("OPENER_SEARCH_PROMPT", Prompts, "Introduction d'une recherche proposée", SettingKind.Prompt, s => s.OpenerSearchPrompt),
        new("SEARCH_DECIDE_PROMPT", Prompts, "Décider s'il faut chercher", SettingKind.Prompt, s => s.SearchDecidePrompt),
        new("SEARCH_REPLY_PROMPT", Prompts, "Comprendre « oui / non »", SettingKind.Prompt, s => s.SearchReplyPrompt),
        new("STARTUP_GREETING_TEXT", AssistantPhrases, "Phrases d'accueil au démarrage", SettingKind.Prompt, s => s.StartupGreetingText),
        new("WELCOME_TEXT", AssistantPhrases, "Bienvenue quand une voix est reconnue", SettingKind.Prompt, s => s.WelcomeText),
        new("NUDGE_STARTUP_SECONDS", AssistantNudges, "Première relance après le démarrage (secondes)", SettingKind.Number, s => N(s.NudgeStartupSeconds)),
        new("NUDGE_STARTUP_COUNT", AssistantNudges, "Relances au démarrage (0 : aucune)", SettingKind.Number, s => N(s.NudgeStartupCount)),
        new("NUDGE_SILENCE_MINUTES", AssistantNudges, "Silence avant une relance (minutes)", SettingKind.Number, s => N(s.NudgeSilenceMinutes)),
        new("NUDGE_SILENCE_COUNT", AssistantNudges, "Relances après un silence (0 : aucune)", SettingKind.Number, s => N(s.NudgeSilenceCount)),
        new("NUDGE_PROMPT", AssistantNudges, "Relance à partir de la mémoire", SettingKind.Prompt, s => s.NudgePrompt),
        new("NUDGE_FALLBACK_TEXT", AssistantNudges, "Invitations générales (séparées par |)", SettingKind.Prompt, s => s.NudgeFallbackText),
        new("REGISTRATION_REPLY_PROMPT", Prompts, "Comprendre les réponses d'inscription", SettingKind.Prompt, s => s.RegistrationReplyPrompt),
        new("REGISTRATION_NAME_PROMPT", Prompts, "Trouver le prénom dit", SettingKind.Prompt, s => s.RegistrationNamePrompt),
        new("WEB_SEARCH_PROMPT", Prompts, "Réponse avec les résultats", SettingKind.Prompt, s => s.WebSearchPrompt),
        new("SPEAKER_GREET_PROMPT", Prompts, "Saluer la personne reconnue", SettingKind.Prompt, s => s.SpeakerGreetPrompt),
        new("ABOUT_USER_PROMPT", Prompts, "Questions sur l'utilisateur (mémoire)", SettingKind.Prompt, s => s.AboutUserPrompt),
        new("SPEAKER_CONTEXT_PROMPT", Prompts, "Nommer la personne reconnue", SettingKind.Prompt, s => s.SpeakerContextPrompt),
        new("SEARCH_ACCEPTED_TEXT", Prompts, "Dit quand la recherche est acceptée", SettingKind.Prompt, s => s.SearchAcceptedText),
        new("SEARCH_DECLINED_TEXT", Prompts, "Dit quand elle est refusée", SettingKind.Prompt, s => s.SearchDeclinedText),
        new("SEARCH_AUTO_TEXT", Prompts, "Dit avant une recherche automatique", SettingKind.Prompt, s => s.SearchAutoText),
        new("BROWSE_WAIT_TEXT", Prompts, "Dit pendant une lecture longue", SettingKind.Prompt, s => s.BrowseWaitText),
        new("BROWSE_OPEN_TEXT", Prompts, "Dit avant d'ouvrir un site demandé", SettingKind.Prompt, s => s.BrowseOpenText),
        new("NOTEBOOK_DECIDE_PROMPT", Prompts, "Décider si la question porte sur un carnet", SettingKind.Prompt, s => s.NotebookDecidePrompt),
        new("NOTEBOOK_ANSWER_PROMPT", Prompts, "Dire la réponse d'un carnet", SettingKind.Prompt, s => s.NotebookAnswerPrompt),
        new("NOTEBOOK_START_TEXT", Prompts, "Dit quand un carnet est interrogé", SettingKind.Prompt, s => s.NotebookStartText),
        new("NOTEBOOK_WAIT_TEXT", Prompts, "Dit pendant l'attente d'un carnet", SettingKind.Prompt, s => s.NotebookWaitText),
        new("NOTEBOOK_WHICH_TEXT", Prompts, "Demander quel carnet", SettingKind.Prompt, s => s.NotebookWhichText),
        new("NOTEBOOK_NOT_FOUND_TEXT", Prompts, "Dit quand le carnet est introuvable", SettingKind.Prompt, s => s.NotebookNotFoundText),
        new("NOTEBOOK_TIMEOUT_TEXT", Prompts, "Dit quand le carnet tarde trop", SettingKind.Prompt, s => s.NotebookTimeoutText),
        new("NOTEBOOK_FAILED_TEXT", Prompts, "Dit quand le carnet échoue", SettingKind.Prompt, s => s.NotebookFailedText),
    ];

    private static readonly Dictionary<string, SettingInfo> ByKey = All.ToDictionary(s => s.Key, StringComparer.Ordinal);

    /// <summary>Settings still read from <c>.env</c> but not shown in « Serveur » nor offered to an agent: everything goes
    /// through the LiteLLM proxy, and these only point Whisper or the voice list elsewhere (with their keys).</summary>
    public static readonly IReadOnlySet<string> EnvOnly = new HashSet<string>(StringComparer.Ordinal)
    {
        "WHISPER_URL", "WHISPER_API_KEY", "VOICE_STUDIO_VOICES_URL", "VOICE_STUDIO_VOICES_API_KEY",
    };

    public static SettingInfo? Find(string key) => ByKey.GetValueOrDefault(key.Trim().ToUpperInvariant());

    /// <summary>A secret's value as shown or reported without revealing it.</summary>
    public static string Mask(string value) => value.Length == 0 ? "" : "••••••••";
}
