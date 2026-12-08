using System.Collections;
using System.Diagnostics;
using System.Globalization;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Configuration;

/// <summary>Model, prompt and Voice Studio settings. Same variable names and
/// defaults as the former Python server; <c>.env</c> values override the
/// process environment (like <c>load_dotenv(override=True)</c>).</summary>
public sealed record AppSettings
{
    public string LiteLlmBaseUrl { get; init; } = "http://localaitools:4000/v1";
    public string LiteLlmApiKey { get; init; } = "";
    public string LiteLlmModel { get; init; } = "fast-local";

    public string TranscribePrompt { get; init; } = DefaultPrompts.Transcribe;
    public string AnswerPrompt { get; init; } = DefaultPrompts.Answer;
    public string AnswerTextPrompt { get; init; } = DefaultPrompts.AnswerText;
    public string OpenerPrompt { get; init; } = DefaultPrompts.Opener;
    public string ContinuePrompt { get; init; } = DefaultPrompts.Continue;
    /// <summary>The continuation prompt when the continuation is speculative (the introduction has not
    /// been written yet); CONTINUE_PROMPT's text applies to the serial continuation only.</summary>
    public string ContinueSpeculativePrompt { get; init; } = DefaultPrompts.ContinueSpeculative;
    public string ExpressivePrompt { get; init; } = DefaultPrompts.Expressive;
    /// <summary>The instruction added with « Émotion de la voix »: choose the conversation's tone with a marker at the start of the answer.
    /// <c>{ton}</c> is the conversation's current tone.</summary>
    public string EmotionPrompt { get; init; } = DefaultPrompts.Emotion;

    public bool AnswerFromText { get; init; } = true;
    /// <summary>Sampling temperature of transcription requests only (answers keep the
    /// server's default); null = not sent. 0 stops Gemma from carrying out a spoken
    /// request instead of transcribing it.</summary>
    public double? TranscribeTemperature { get; init; } = 0;
    /// <summary>« Transcription Whisper »: an OpenAI-compatible <c>/audio/transcriptions</c> endpoint other than the
    /// LiteLLM proxy. Empty (the default) = through the proxy (<see cref="WhisperEndpoint"/>), which forwards to
    /// faster-whisper / speaches.</summary>
    public string WhisperUrl { get; init; } = "";
    /// <summary>Bearer token for <see cref="WhisperUrl"/>. Empty: the LiteLLM key when the URL is LiteLLM's, else none.</summary>
    public string WhisperApiKey { get; init; } = "";
    public string WhisperModel { get; init; } = DefaultWhisperModel;
    /// <summary>Spoken language given to Whisper; empty = Whisper detects it.</summary>
    public string WhisperLanguage { get; init; } = "fr";
    /// <summary>The LiteLLM model group (large-v3-turbo int8 behind it). Calling speaches directly: its model id.</summary>
    public const string DefaultWhisperModel = "whisper";

    /// <summary>Empty = relay off.</summary>
    public string ContinueModel { get; init; } = "reasoning-local";
    /// <summary>« Réactivité » Rapide only: a smaller/faster continuation route; empty = use CONTINUE_MODEL.</summary>
    public string ContinueModelFast { get; init; } = "";
    /// <summary>Empty = not sent.</summary>
    public string ContinueReasoningEffort { get; init; } = "low";
    public int RelayMaxWords { get; init; } = 25;
    /// <summary>Hands-free: while the assistant speaks, speech must start this many dB above the echo its own voice is
    /// expected to make at the microphone (learned while it talks); 0 = only the fixed margin above the noise floor.</summary>
    public double EchoMarginDb { get; init; } = 10;
    /// <summary>Hands-free with Whisper: once a pause lasts this many ms, the recording so far is transcribed, so the
    /// transcript is ready when the pause ends and its ending can tune the pause; 0 = off.</summary>
    public int EarlyTranscriptAfterMs { get; init; } = 150;
    /// <summary>Hands-free: the pause (ms) used when the early transcript ends on a word that announces more
    /// (« et », « parce que », « euh »…).</summary>
    public int TurnContinuesPauseMs { get; init; } = 1500;
    /// <summary>« Réactivité » Équilibré skips the speculative continuation once the relay model's recent first
    /// tokens come within this many ms (it then hears the opener and continues it cleanly); 0 = always speculate.</summary>
    public int RelayFastMs { get; init; } = 1500;
    /// <summary>Hands-free pause (ms) after a burst that decayed to the floor (sentence-like ending),
    /// under « Réactivité » Rapide.</summary>
    public int VadPauseRapideMs { get; init; } = 500;
    /// <summary>Hands-free pause (ms) for an ambiguous ending, under « Réactivité » Rapide.</summary>
    public int VadPauseNormalMs { get; init; } = 700;
    /// <summary>Hands-free pause (ms) under « Réactivité » Équilibré when the burst decayed to the floor
    /// (today's 900 ms is unchanged unless this is set lower).</summary>
    public int VadPauseEquilibreMs { get; init; } = (int)VoiceActivityDetector.EndSilenceMs;
    /// <summary>Conversation mode: most characters of earlier turns sent with an answer
    /// (latest whole turns first); 0 sends none.</summary>
    public int ConversationMaxChars { get; init; } = 8000;

    /// <summary>Speaker recognition: the sherpa-onnx speaker model (relative paths start at the app folder).</summary>
    public string SpeakerModel { get; init; } = DefaultSpeakerModel;
    /// <summary>The voice-profile file; empty = <c>speakers.json</c> next to the preferences.</summary>
    public string SpeakerProfilesPath { get; init; } = "";
    /// <summary>Lowest cosine similarity (0 to 1) at which a voice is taken for a profile.</summary>
    public double SpeakerThreshold { get; init; } = 0.5;
    /// <summary>Recordings with less speech than this (ms) are not identified.</summary>
    public int SpeakerMinAudioMs { get; init; } = 1000;
    public string SpeakerGreetPrompt { get; init; } = DefaultPrompts.SpeakerGreet;
    /// <summary>The assistant's first name, said in the greeting at launch (default « Georges »).</summary>
    public string AssistantName { get; init; } = "Georges";
    /// <summary>The greeting phrases said at launch, separated by « | », with {bonjour} and {nom} (see <see cref="Text.StartupGreeting"/>).</summary>
    public string StartupGreetingText { get; init; } = Text.StartupGreeting.DefaultText;
    /// <summary>What is said when a voice is recognised, before its answer: phrases separated by « | », with {prenom}, {bonjour} and {nom}.</summary>
    public string WelcomeText { get; init; } = Text.Welcome.DefaultText;
    public string SpeakerContextPrompt { get; init; } = DefaultPrompts.SpeakerContext;
    /// <summary>Tells the models the assistant's name; {nom} becomes <see cref="AssistantName"/>.</summary>
    public string AssistantIdentityPrompt { get; init; } = DefaultPrompts.AssistantIdentity;
    /// <summary>Added to the answer prompts when the question is about the user: answer from the memories, say when none holds it.</summary>
    public string AboutUserPrompt { get; init; } = DefaultPrompts.AboutUser;
    /// <summary>Seconds after launch of the first relance, and between the next ones (while nobody has spoken).</summary>
    public int NudgeStartupSeconds { get; init; } = 60;
    /// <summary>How many relances at launch (0: none).</summary>
    public int NudgeStartupCount { get; init; } = 3;
    /// <summary>Minutes without speech or answer before a relance, and between the next ones.</summary>
    public int NudgeSilenceMinutes { get; init; } = 10;
    /// <summary>How many relances in a row after a silence (0: none).</summary>
    public int NudgeSilenceCount { get; init; } = 2;
    /// <summary>Asks the fast model for a relance built from what it knows of the user; {nom} is <see cref="AssistantName"/>.</summary>
    public string NudgePrompt { get; init; } = DefaultPrompts.Nudge;
    /// <summary>The general invitations said when the memory has nothing to ask about (separated by « | »).</summary>
    public string NudgeFallbackText { get; init; } = DefaultPrompts.NudgeFallback;
    /// <summary>The assistant's character, added to every answer prompt; {nom} becomes <see cref="AssistantName"/>. Empty: none.</summary>
    public string AssistantCharacterPrompt { get; init; } = DefaultPrompts.AssistantCharacter;
    /// <summary>The answers say « tu » to the user (true, the default) or « vous ».</summary>
    public bool AssistantTutoiement { get; init; } = true;
    /// <summary>The assistant is a man (« homme », the default) or a woman (« femme »): how it speaks of itself in French.</summary>
    public string AssistantSex { get; init; } = Sexes.Man;
    /// <summary>The questions of the onboarding's about-you step: <c>topic=question</c> separated by « | » (empty: the built-in ones).</summary>
    public string OnboardingAboutQuestions { get; init; } = "";
    /// <summary>Asks the fast model to write the assistant's character from what the person described in the onboarding.</summary>
    public string OnboardingCharacterPrompt { get; init; } = Onboarding.OnboardingLines.DefaultCharacterPrompt;
    /// <summary>Tells the models the assistant's sex; {genre} and {accord} (see <see cref="DefaultPrompts.AssistantSex"/>).</summary>
    public string AssistantSexPrompt { get; init; } = DefaultPrompts.AssistantSex;
    /// <summary>Tells the models the speaker's sex when it is known; {name}, {genre}, {accord}.</summary>
    public string SpeakerSexPrompt { get; init; } = DefaultPrompts.SpeakerSex;
    /// <summary>Gives the models what the speaker said about themselves (their card); {name} and {about}.</summary>
    public string SpeakerAboutPrompt { get; init; } = DefaultPrompts.SpeakerAbout;
    /// <summary>Tells the models since when the assistant has been at the speaker's service; {name}, {date}, {duree}.</summary>
    public string SpeakerSincePrompt { get; init; } = DefaultPrompts.SpeakerSince;
    public const string DefaultSpeakerModel = @"models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx";

    /// <summary>« Commandes vocales »: the Vosk French model folder (relative paths start at the folder holding .env).</summary>
    public string CommandModel { get; init; } = DefaultCommandModel;
    public const string DefaultCommandModel = @"models\commands\vosk-model-small-fr-0.22";

    /// <summary>Another address to read the voice list (<c>/v1/audio/voices</c>) from, such as Voice Studio itself.
    /// Empty (the default) = through the LiteLLM proxy (<see cref="VoicesEndpoint"/>), whose callback serves the list.
    /// Speech always goes to <see cref="LiteLlmBaseUrl"/>.</summary>
    public string VoicesUrl { get; init; } = "";
    /// <summary>Voice Studio's own key (its <c>OMNIVOICE_API_KEY</c>), sent only with a voice list read from
    /// <see cref="VoicesUrl"/> when it is not the proxy; empty = no key. Through the proxy: the LiteLLM key.</summary>
    public string VoicesApiKey { get; init; } = "";
    /// <summary>The proxy's own name for speech synthesis; it rejects any other model name.</summary>
    public string VoiceStudioModel { get; init; } = "voicestudio-tts";
    public string VoiceStudioVoice { get; init; } = "default";
    /// <summary>Empty = not sent (Voice Studio guesses).</summary>
    public string VoiceStudioLanguage { get; init; } = "fr";
    public int? VoiceStudioNumStep { get; init; }
    public int? VoiceStudioSeed { get; init; } = 42;
    /// <summary>Voices the user may pick (names or ids), in display order; empty = every voice.</summary>
    public IReadOnlyList<string> VoiceStudioVoices { get; init; } = [];

    /// <summary>LiteLLM search tool name (<c>search_tools:</c>); empty = web search off.</summary>
    public string WebSearchTool { get; init; } = "";
    public int WebSearchMaxResults { get; init; } = 5;
    /// <summary>Read and validated for <c>.env</c> compatibility; the answer flow runs at most
    /// the one search the user confirmed, so it has no effect.</summary>
    public int WebSearchMaxCalls { get; init; } = 2;
    public string WebSearchPrompt { get; init; } = DefaultPrompts.WebSearch;
    public string OpenerSearchPrompt { get; init; } = DefaultPrompts.OpenerSearch;
    public string SearchDecidePrompt { get; init; } = DefaultPrompts.SearchDecide;
    public string SearchReplyPrompt { get; init; } = DefaultPrompts.SearchReply;
    /// <summary>Prompt that classifies a spoken reply during voice registration (oui, non, jamais, annuler, autre).</summary>
    public string RegistrationReplyPrompt { get; init; } = DefaultPrompts.RegistrationReply;
    /// <summary>Prompt that finds the first name in a spoken reply during voice registration.</summary>
    public string RegistrationNamePrompt { get; init; } = DefaultPrompts.RegistrationName;
    public string SearchAcceptedText { get; init; } = "D'accord, je lance la recherche.";
    public string SearchDeclinedText { get; init; } = "D'accord.";
    /// <summary>Said instead of the opener when « Recherche automatique » runs a search without asking.</summary>
    public string SearchAutoText { get; init; } = "Je regarde sur le web.";

    /// <summary>Headless browser for « Lire les pages web »: "msedge" or "chrome", as installed on the PC.</summary>
    public string BrowserChannel { get; init; } = "msedge";
    /// <summary>Result pages (from distinct sites) opened after a confirmed search.</summary>
    public int BrowseInitialPages { get; init; } = 2;
    /// <summary>Most pages opened for one answer, followed links included (0 = no browsing).</summary>
    public int BrowseMaxPages { get; init; } = 4;
    public int BrowsePageTimeoutMs { get; init; } = 8000;
    public int BrowseTotalTimeoutMs { get; init; } = 20000;
    /// <summary>Most characters of one page's text given to the model.</summary>
    public int BrowseMaxChars { get; init; } = 6000;
    /// <summary>Give the relay model screenshots of the last pages read (at most 2).</summary>
    public bool BrowseScreenshots { get; init; } = true;
    /// <summary>Said once when browsing has run 3 s with nothing said since the acknowledgement.</summary>
    public string BrowseWaitText { get; init; } = "Je consulte la page…";
    /// <summary>Said when the user named a site, before it is opened.</summary>
    public string BrowseOpenText { get; init; } = "Je vais voir sur ce site.";

    /// <summary>The proxy's MCP server holding the NotebookLM tools (<c>server_id</c> of <c>/mcp-rest/tools/call</c>).</summary>
    public string NotebookServer { get; init; } = "notebooklm";
    /// <summary>Tool listing the notebooks; empty turns notebook answers off.</summary>
    public string NotebookListTool { get; init; } = "notebook_list";
    /// <summary>Tool asking one notebook; empty turns notebook answers off.</summary>
    public string NotebookAskTool { get; init; } = "notebook_ask";
    /// <summary>Longest wait for a notebook's answer (ms).</summary>
    public int NotebookTimeoutMs { get; init; } = 90000;
    /// <summary>How long the notebook titles are kept before they are read again (seconds).</summary>
    public int NotebookListCacheS { get; init; } = 300;
    /// <summary>Wait before the first wait line (ms).</summary>
    public int NotebookWaitAfterMs { get; init; } = 15000;
    /// <summary>Wait between wait lines (ms); 0 = said once.</summary>
    public int NotebookWaitRepeatMs { get; init; } = 30000;
    public string NotebookDecidePrompt { get; init; } = DefaultPrompts.NotebookDecide;
    public string NotebookAnswerPrompt { get; init; } = DefaultPrompts.NotebookAnswer;
    /// <summary>Said at once when a notebook is asked; {notebook} is its title.</summary>
    public string NotebookStartText { get; init; } = "Je regarde dans le carnet « {notebook} ».";
    /// <summary>Said while the notebook has not answered; empty = no wait line.</summary>
    public string NotebookWaitText { get; init; } = "Je cherche encore dans le carnet…";
    /// <summary>Said when the question is about the notebooks but none fits; {notebooks} lists the titles.</summary>
    public string NotebookWhichText { get; init; } = "Dans quel carnet faut-il regarder ? Les carnets sont : {notebooks}.";
    /// <summary>Said when the named notebook does not exist; {notebooks} lists the titles.</summary>
    public string NotebookNotFoundText { get; init; } = "Je ne trouve pas ce carnet. Les carnets sont : {notebooks}.";
    public string NotebookTimeoutText { get; init; } = "Le carnet met trop de temps à répondre. On pourra réessayer plus tard.";
    public string NotebookFailedText { get; init; } = "Je n'ai pas pu consulter le carnet.";

    /// <summary>Level (dBFS) a recording must reach for 250 ms to be sent; fainter ones are dropped
    /// so Gemma does not make up a sentence for a breath or a distant noise.</summary>
    public double VadMinVoiceDb { get; init; } = VoiceActivityDetector.DefaultMinVoiceDb;

    /// <summary>Local control point for an AI agent (MCP on 127.0.0.1); off by default.</summary>
    public bool ControlMcpEnabled { get; init; }
    public int ControlMcpPort { get; init; } = 8765;
    /// <summary>Bearer token every control request must carry; required when enabled.</summary>
    public string ControlMcpToken { get; init; } = "";

    public const string DefaultUpdateRepo = "GuillemefrancAdmin/personalassistant_voicechat";
    /// <summary>The GitHub repo (<c>owner/name</c>) whose releases the app offers as updates.</summary>
    public string GitHubUpdateRepo { get; init; } = DefaultUpdateRepo;
    /// <summary>Read-only token for that repo's releases; empty turns update checks off.</summary>
    public string GitHubUpdateToken { get; init; } = "";
    /// <summary>Hours between two update checks; 0 = only « Vérifier maintenant ».</summary>
    public int UpdateCheckHours { get; init; } = 6;

    /// <summary>Problems found while loading (bad numbers, bad URLs), one message per setting.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public const string DotEnvFileName = ".env";

    /// <summary>Loads from <c>.env</c> in <paramref name="directory"/> merged over the process environment, and the
    /// user's overrides (<paramref name="overridesPath"/>, the « Serveur » view's <c>settings.env</c>) over both.</summary>
    public static AppSettings Load(string directory, string? overridesPath = null)
    {
        var dotEnv = EnvFile.Read(Path.Combine(directory, DotEnvFileName));
        if (overridesPath is not null)
            foreach (var (k, v) in EnvFile.Read(overridesPath)) dotEnv[k] = v;
        return FromSources(ProcessEnvironment(), dotEnv);
    }

    /// <summary>The process environment variables, the lowest settings source.</summary>
    public static Dictionary<string, string> ProcessEnvironment()
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string?)e.Value ?? "";
        return env;
    }

    /// <summary>Merges <paramref name="dotEnv"/> over <paramref name="environment"/> and parses the settings.</summary>
    public static AppSettings FromSources(
        IReadOnlyDictionary<string, string> environment, IReadOnlyDictionary<string, string> dotEnv)
    {
        var merged = new Dictionary<string, string>(environment, StringComparer.Ordinal);
        foreach (var (k, v) in dotEnv) merged[k] = v;
        return FromValues(merged);
    }

    public static AppSettings FromValues(IReadOnlyDictionary<string, string> values)
    {
        var d = new AppSettings();
        var errors = new List<string>();
        string Str(string key, string fallback) => values.TryGetValue(key, out var v) ? v : fallback;

        int? OptInt(string key, int? fallback)
        {
            if (!values.TryGetValue(key, out var v)) return fallback;
            v = v.Trim();
            if (v.Length == 0) return null;
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
            errors.Add($"{key} must be an integer (got \"{v}\").");
            return fallback;
        }

        double? OptDouble(string key, double? fallback)
        {
            if (!values.TryGetValue(key, out var v)) return fallback;
            v = v.Trim();
            if (v.Length == 0) return null;
            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= 0) return n;
            errors.Add($"{key} must be a number of 0 or more (got \"{v}\").");
            return fallback;
        }

        string Url(string key, string fallback)
        {
            var v = Str(key, fallback).Trim().TrimEnd('/');
            if (!Uri.TryCreate(v, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            {
                errors.Add($"{key} must be an absolute http(s) URL (got \"{v}\").");
                return fallback.TrimEnd('/');
            }
            return v;
        }

        var controlEnabled = values.TryGetValue("CONTROL_MCP_ENABLED", out var cme)
            && cme.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";
        var controlToken = Str("CONTROL_MCP_TOKEN", d.ControlMcpToken).Trim();
        if (controlEnabled && controlToken.Length == 0)
            errors.Add("CONTROL_MCP_TOKEN must be set when CONTROL_MCP_ENABLED is on.");
        var controlPort = d.ControlMcpPort;
        if (values.TryGetValue("CONTROL_MCP_PORT", out var cmp))
        {
            if (int.TryParse(cmp.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535)
                controlPort = port;
            else
                errors.Add($"CONTROL_MCP_PORT must be a whole number from 1 to 65535 (got \"{cmp.Trim()}\").");
        }

        var answerFromText = values.TryGetValue("ANSWER_FROM_TEXT", out var aft)
            ? aft.Trim().ToLowerInvariant() is not ("0" or "false" or "no" or "")
            : d.AnswerFromText;

        int ReqInt(string key, int fallback)
        {
            var n = OptInt(key, fallback);
            if (n is not null) return n.Value;
            errors.Add($"{key} must be an integer (got \"\").");
            return fallback;
        }

        int NonNegative(string key, int fallback)
        {
            var n = ReqInt(key, fallback);
            if (n >= 0) return n;
            errors.Add($"{key} must be 0 or more (got {n}).");
            return fallback;
        }

        int AtLeast(string key, int fallback, int min)
        {
            var n = ReqInt(key, fallback);
            if (n >= min) return n;
            errors.Add($"{key} must be {min} or more (got {n}).");
            return fallback;
        }

        int Positive(string key, int fallback)
        {
            var n = ReqInt(key, fallback);
            if (n > 0) return n;
            errors.Add($"{key} must be 1 or more (got {n}).");
            return fallback;
        }

        double Unit(string key, double fallback)
        {
            if (!values.TryGetValue(key, out var v)) return fallback;
            if (double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 1)
                return n;
            errors.Add($"{key} must be a number from 0 to 1 (got \"{v.Trim()}\").");
            return fallback;
        }

        var minVoiceDb = d.VadMinVoiceDb;
        if (values.TryGetValue("VAD_MIN_VOICE_DB", out var mv))
        {
            if (double.TryParse(mv.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var db) && db is >= -90 and <= 0)
                minVoiceDb = db;
            else
                errors.Add($"VAD_MIN_VOICE_DB must be a number from -90 to 0 (got \"{mv.Trim()}\").");
        }

        var channel = Str("BROWSER_CHANNEL", d.BrowserChannel).Trim().ToLowerInvariant();
        if (channel is not ("msedge" or "chrome"))
        {
            errors.Add($"BROWSER_CHANNEL must be \"msedge\" or \"chrome\" (got \"{channel}\").");
            channel = d.BrowserChannel;
        }
        var screenshots = values.TryGetValue("BROWSE_SCREENSHOTS", out var bs)
            ? bs.Trim().ToLowerInvariant() is not ("0" or "false" or "no" or "off" or "")
            : d.BrowseScreenshots;

        var whisperUrl = Str("WHISPER_URL", d.WhisperUrl).Trim().Length > 0 ? Url("WHISPER_URL", d.WhisperUrl) : "";
        var liteLlmUrl = Url("LITELLM_BASE_URL", d.LiteLlmBaseUrl);
        var whisperKey = Str("WHISPER_API_KEY", d.WhisperApiKey).Trim();
        if (whisperKey.Length == 0 && (whisperUrl.Length == 0 || string.Equals(whisperUrl, liteLlmUrl, StringComparison.OrdinalIgnoreCase)))
            whisperKey = Str("LITELLM_API_KEY", d.LiteLlmApiKey); // through LiteLLM: its key

        var settings = new AppSettings
        {
            WhisperUrl = whisperUrl,
            WhisperApiKey = whisperKey,
            WhisperModel = Str("WHISPER_MODEL", d.WhisperModel).Trim() is { Length: > 0 } wm ? wm : d.WhisperModel,
            WhisperLanguage = Str("WHISPER_LANGUAGE", d.WhisperLanguage).Trim(),
            LiteLlmBaseUrl = liteLlmUrl,
            LiteLlmApiKey = Str("LITELLM_API_KEY", d.LiteLlmApiKey),
            LiteLlmModel = Str("LITELLM_MODEL", d.LiteLlmModel),
            TranscribePrompt = Str("TRANSCRIBE_PROMPT", d.TranscribePrompt),
            AnswerPrompt = Str("ANSWER_PROMPT", d.AnswerPrompt),
            AnswerTextPrompt = Str("ANSWER_TEXT_PROMPT", d.AnswerTextPrompt),
            OpenerPrompt = Str("OPENER_PROMPT", d.OpenerPrompt),
            ContinuePrompt = Str("CONTINUE_PROMPT", d.ContinuePrompt),
            ContinueSpeculativePrompt = Str("CONTINUE_SPECULATIVE_PROMPT", d.ContinueSpeculativePrompt),
            ExpressivePrompt = Str("EXPRESSIVE_PROMPT", d.ExpressivePrompt),
            EmotionPrompt = Str("EMOTION_PROMPT", d.EmotionPrompt),
            AnswerFromText = answerFromText,
            TranscribeTemperature = OptDouble("TRANSCRIBE_TEMPERATURE", d.TranscribeTemperature),
            ContinueModel = Str("CONTINUE_MODEL", d.ContinueModel).Trim(),
            ContinueModelFast = Str("CONTINUE_MODEL_FAST", d.ContinueModelFast).Trim(),
            ContinueReasoningEffort = Str("CONTINUE_REASONING_EFFORT", d.ContinueReasoningEffort).Trim(),
            RelayMaxWords = ReqInt("RELAY_MAX_WORDS", d.RelayMaxWords),
            EchoMarginDb = NonNegative("ECHO_MARGIN_DB", (int)d.EchoMarginDb),
            EarlyTranscriptAfterMs = NonNegative("EARLY_TRANSCRIPT_AFTER_MS", d.EarlyTranscriptAfterMs),
            TurnContinuesPauseMs = Positive("TURN_CONTINUES_PAUSE_MS", d.TurnContinuesPauseMs),
            RelayFastMs = NonNegative("RELAY_FAST_MS", d.RelayFastMs),
            VadPauseRapideMs = Positive("VAD_PAUSE_RAPIDE_MS", d.VadPauseRapideMs),
            VadPauseNormalMs = Positive("VAD_PAUSE_NORMAL_MS", d.VadPauseNormalMs),
            VadPauseEquilibreMs = Positive("VAD_PAUSE_EQUILIBRE_MS", d.VadPauseEquilibreMs),
            ConversationMaxChars = NonNegative("CONVERSATION_MAX_CHARS", d.ConversationMaxChars),
            SpeakerModel = Str("SPEAKER_MODEL", d.SpeakerModel).Trim() is { Length: > 0 } m ? m : d.SpeakerModel,
            CommandModel = Str("COMMAND_MODEL", d.CommandModel).Trim() is { Length: > 0 } cm ? cm : d.CommandModel,
            SpeakerProfilesPath = Str("SPEAKER_PROFILES_PATH", d.SpeakerProfilesPath).Trim(),
            SpeakerThreshold = Unit("SPEAKER_THRESHOLD", d.SpeakerThreshold),
            SpeakerMinAudioMs = NonNegative("SPEAKER_MIN_AUDIO_MS", d.SpeakerMinAudioMs),
            SpeakerGreetPrompt = Str("SPEAKER_GREET_PROMPT", d.SpeakerGreetPrompt),
            AssistantName = Str("ASSISTANT_NAME", d.AssistantName).Trim() is { Length: > 0 } assistantName ? assistantName : d.AssistantName,
            StartupGreetingText = Str("STARTUP_GREETING_TEXT", d.StartupGreetingText),
            WelcomeText = Str("WELCOME_TEXT", d.WelcomeText),
            SpeakerContextPrompt = Str("SPEAKER_CONTEXT_PROMPT", d.SpeakerContextPrompt),
            AssistantIdentityPrompt = Str("ASSISTANT_IDENTITY_PROMPT", d.AssistantIdentityPrompt),
            AboutUserPrompt = Str("ABOUT_USER_PROMPT", d.AboutUserPrompt),
            NudgeStartupSeconds = AtLeast("NUDGE_STARTUP_SECONDS", d.NudgeStartupSeconds, 5),
            NudgeStartupCount = NonNegative("NUDGE_STARTUP_COUNT", d.NudgeStartupCount),
            NudgeSilenceMinutes = Positive("NUDGE_SILENCE_MINUTES", d.NudgeSilenceMinutes),
            NudgeSilenceCount = NonNegative("NUDGE_SILENCE_COUNT", d.NudgeSilenceCount),
            NudgePrompt = Str("NUDGE_PROMPT", d.NudgePrompt),
            NudgeFallbackText = Str("NUDGE_FALLBACK_TEXT", d.NudgeFallbackText),
            AssistantCharacterPrompt = Str("ASSISTANT_CHARACTER_PROMPT", d.AssistantCharacterPrompt),
            AssistantSex = Sexes.Parse(Str("ASSISTANT_SEX", d.AssistantSex)) ?? d.AssistantSex,
            OnboardingAboutQuestions = Str("ONBOARDING_ABOUT_QUESTIONS", d.OnboardingAboutQuestions),
            OnboardingCharacterPrompt = Str("ONBOARDING_CHARACTER_PROMPT", d.OnboardingCharacterPrompt),
            AssistantSexPrompt = Str("ASSISTANT_SEX_PROMPT", d.AssistantSexPrompt),
            SpeakerSexPrompt = Str("SPEAKER_SEX_PROMPT", d.SpeakerSexPrompt),
            SpeakerAboutPrompt = Str("SPEAKER_ABOUT_PROMPT", d.SpeakerAboutPrompt),
            SpeakerSincePrompt = Str("SPEAKER_SINCE_PROMPT", d.SpeakerSincePrompt),
            AssistantTutoiement = values.TryGetValue("ASSISTANT_TUTOIEMENT", out var tutoie)
                ? tutoie.Trim().ToLowerInvariant() is not ("0" or "false" or "no" or "off" or "")
                : d.AssistantTutoiement,
            VoicesUrl = Str("VOICE_STUDIO_VOICES_URL", d.VoicesUrl).Trim().Length > 0 ? Url("VOICE_STUDIO_VOICES_URL", d.VoicesUrl) : "",
            VoicesApiKey = Str("VOICE_STUDIO_VOICES_API_KEY", d.VoicesApiKey).Trim(),
            VoiceStudioModel = Str("VOICE_STUDIO_MODEL", d.VoiceStudioModel).Trim() is { Length: > 0 } vm ? vm : d.VoiceStudioModel,
            VoiceStudioVoice = Str("VOICE_STUDIO_VOICE", d.VoiceStudioVoice),
            VoiceStudioLanguage = Str("VOICE_STUDIO_LANGUAGE", d.VoiceStudioLanguage).Trim(),
            VoiceStudioNumStep = OptInt("VOICE_STUDIO_NUM_STEP", d.VoiceStudioNumStep),
            VoiceStudioSeed = OptInt("VOICE_STUDIO_SEED", d.VoiceStudioSeed),
            VoiceStudioVoices = Str("VOICE_STUDIO_VOICES", "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            WebSearchTool = Str("WEB_SEARCH_TOOL", d.WebSearchTool).Trim(),
            WebSearchMaxResults = ReqInt("WEB_SEARCH_MAX_RESULTS", d.WebSearchMaxResults),
            WebSearchMaxCalls = ReqInt("WEB_SEARCH_MAX_CALLS", d.WebSearchMaxCalls),
            WebSearchPrompt = Str("WEB_SEARCH_PROMPT", d.WebSearchPrompt),
            OpenerSearchPrompt = Str("OPENER_SEARCH_PROMPT", d.OpenerSearchPrompt),
            SearchDecidePrompt = Str("SEARCH_DECIDE_PROMPT", d.SearchDecidePrompt),
            SearchReplyPrompt = Str("SEARCH_REPLY_PROMPT", d.SearchReplyPrompt),
            RegistrationReplyPrompt = Str("REGISTRATION_REPLY_PROMPT", d.RegistrationReplyPrompt),
            RegistrationNamePrompt = Str("REGISTRATION_NAME_PROMPT", d.RegistrationNamePrompt),
            SearchAcceptedText = Str("SEARCH_ACCEPTED_TEXT", d.SearchAcceptedText),
            SearchDeclinedText = Str("SEARCH_DECLINED_TEXT", d.SearchDeclinedText),
            SearchAutoText = Str("SEARCH_AUTO_TEXT", d.SearchAutoText),
            BrowserChannel = channel,
            BrowseInitialPages = NonNegative("BROWSE_INITIAL_PAGES", d.BrowseInitialPages),
            BrowseMaxPages = NonNegative("BROWSE_MAX_PAGES", d.BrowseMaxPages),
            BrowsePageTimeoutMs = NonNegative("BROWSE_PAGE_TIMEOUT_MS", d.BrowsePageTimeoutMs),
            BrowseTotalTimeoutMs = NonNegative("BROWSE_TOTAL_TIMEOUT_MS", d.BrowseTotalTimeoutMs),
            BrowseMaxChars = NonNegative("BROWSE_MAX_CHARS", d.BrowseMaxChars),
            VadMinVoiceDb = minVoiceDb,
            BrowseScreenshots = screenshots,
            BrowseWaitText = Str("BROWSE_WAIT_TEXT", d.BrowseWaitText),
            BrowseOpenText = Str("BROWSE_OPEN_TEXT", d.BrowseOpenText),
            NotebookServer = Str("NOTEBOOK_SERVER", d.NotebookServer).Trim(),
            NotebookListTool = Str("NOTEBOOK_LIST_TOOL", d.NotebookListTool).Trim(),
            NotebookAskTool = Str("NOTEBOOK_ASK_TOOL", d.NotebookAskTool).Trim(),
            NotebookTimeoutMs = AtLeast("NOTEBOOK_TIMEOUT_MS", d.NotebookTimeoutMs, 1000),
            NotebookListCacheS = AtLeast("NOTEBOOK_LIST_CACHE_S", d.NotebookListCacheS, 1),
            NotebookWaitAfterMs = NonNegative("NOTEBOOK_WAIT_AFTER_MS", d.NotebookWaitAfterMs),
            NotebookWaitRepeatMs = NonNegative("NOTEBOOK_WAIT_REPEAT_MS", d.NotebookWaitRepeatMs),
            NotebookDecidePrompt = Str("NOTEBOOK_DECIDE_PROMPT", d.NotebookDecidePrompt),
            NotebookAnswerPrompt = Str("NOTEBOOK_ANSWER_PROMPT", d.NotebookAnswerPrompt),
            NotebookStartText = Str("NOTEBOOK_START_TEXT", d.NotebookStartText),
            NotebookWaitText = Str("NOTEBOOK_WAIT_TEXT", d.NotebookWaitText),
            NotebookWhichText = Str("NOTEBOOK_WHICH_TEXT", d.NotebookWhichText),
            NotebookNotFoundText = Str("NOTEBOOK_NOT_FOUND_TEXT", d.NotebookNotFoundText),
            NotebookTimeoutText = Str("NOTEBOOK_TIMEOUT_TEXT", d.NotebookTimeoutText),
            NotebookFailedText = Str("NOTEBOOK_FAILED_TEXT", d.NotebookFailedText),
            GitHubUpdateRepo = Str("GITHUB_UPDATE_REPO", d.GitHubUpdateRepo).Trim() is { Length: > 0 } repo ? repo : d.GitHubUpdateRepo,
            GitHubUpdateToken = Str("GITHUB_UPDATE_TOKEN", d.GitHubUpdateToken).Trim(),
            UpdateCheckHours = NonNegative("UPDATE_CHECK_HOURS", d.UpdateCheckHours),
            ControlMcpEnabled = controlEnabled,
            ControlMcpPort = controlPort,
            ControlMcpToken = controlToken,
            Errors = errors,
        };
        
        // Validate remote access configuration after settings are created
        ValidateRemoteAccessConfiguration(settings.LiteLlmBaseUrl, settings.WhisperUrl);
        
        return settings;
    }

    /// <summary>Validates URLs for Tailscale/remote access misconfigurations and logs warnings about local hostnames.</summary>
    private static void ValidateRemoteAccessConfiguration(string liteLlmUrl, string whisperUrl)
    {
        CheckHostname("LITELLM_BASE_URL", liteLlmUrl);
        if (whisperUrl.Length > 0)
            CheckHostname("WHISPER_URL", whisperUrl);
    }

    /// <summary>Checks if a URL contains a local hostname and logs a warning if it does.</summary>
    private static void CheckHostname(string settingName, string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return;

            var hostname = uri.Host;
            
            // Check if hostname is "localhost" - that's fine for local access
            if (string.Equals(hostname, "localhost", StringComparison.OrdinalIgnoreCase))
                return;

            // Check if it's an IP address (contains dots or colons for IPv6)
            if (hostname.Contains('.') || hostname.Contains(':'))
            {
                // If it's an IP address starting with 100.x.x.x, that's Tailscale (fine)
                // Otherwise it's a fully qualified domain name (also fine)
                return;
            }

            // It's a local hostname without dots (like "localaitools")
            // This likely won't resolve on Tailscale
            Trace.WriteLine($"⚠ WARNING: {settingName} hostname '{hostname}' may not resolve via Tailscale. For remote access, use Tailscale IP address (100.x.x.x) instead.");
        }
        catch { }
    }

    /// <summary>An absolute http(s) address without its trailing slash, or null when the text is not one
    /// (the check <c>VOICE_STUDIO_VOICES_URL</c> and the control point's <c>voices_url</c> share).</summary>
    public static string? NormalizeUrl(string? text)
    {
        var v = text?.Trim().TrimEnd('/') ?? "";
        return Uri.TryCreate(v, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? v : null;
    }

    /// <summary>Configuration problems to show at startup (empty when valid).</summary>
    public IReadOnlyList<string> Validate() => Errors;

    public bool RelayAvailable => ContinueModel.Length > 0;

    public bool WebSearchConfigured => WebSearchTool.Length > 0;

    /// <summary>Update checks can run: a token is set (and the repo is named <c>owner/name</c>).</summary>
    public bool UpdatesConfigured => GitHubUpdateToken.Length > 0 && GitHubUpdateRepo.Contains('/');

    /// <summary>Notebook answers can be offered: the server and both NotebookLM tools are named.</summary>
    public bool NotebooksConfigured => NotebookServer.Length > 0 && NotebookListTool.Length > 0 && NotebookAskTool.Length > 0;

    /// <summary>The LiteLLM proxy's root (<see cref="LiteLlmBaseUrl"/> without its « /v1 »).</summary>
    public string LiteLlmRoot => LiteLlmBaseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? LiteLlmBaseUrl[..^3] : LiteLlmBaseUrl;

    /// <summary>Where transcriptions go: <see cref="WhisperUrl"/>, or the LiteLLM proxy when it is empty.</summary>
    public string WhisperEndpoint => WhisperUrl.Length > 0 ? WhisperUrl : LiteLlmBaseUrl;

    /// <summary>Where the voice list is read from: <see cref="VoicesUrl"/>, or the LiteLLM proxy's root when it is empty.</summary>
    public string VoicesEndpoint => VoicesUrl.Length > 0 ? VoicesUrl : LiteLlmRoot;

    public bool WhisperConfigured => WhisperEndpoint.Length > 0;

    /// <summary>Speech goes through the LiteLLM endpoint, so it is configured when that endpoint is set.</summary>
    public bool VoiceStudioConfigured => LiteLlmBaseUrl.Length > 0;
}
