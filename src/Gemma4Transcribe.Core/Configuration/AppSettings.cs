using System.Collections;
using System.Globalization;

namespace Gemma4Transcribe.Core.Configuration;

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
    public string ExpressivePrompt { get; init; } = DefaultPrompts.Expressive;

    public bool AnswerFromText { get; init; } = true;
    /// <summary>Sampling temperature of transcription requests only (answers keep the
    /// server's default); null = not sent. 0 stops Gemma from carrying out a spoken
    /// request instead of transcribing it.</summary>
    public double? TranscribeTemperature { get; init; } = 0;
    /// <summary>Empty = relay off.</summary>
    public string ContinueModel { get; init; } = "reasoning-local";
    /// <summary>Empty = not sent.</summary>
    public string ContinueReasoningEffort { get; init; } = "low";
    public int RelayMaxWords { get; init; } = 25;

    public string VoiceStudioUrl { get; init; } = "http://localaitools:3900";
    public string VoiceStudioApiKey { get; init; } = "";
    public string VoiceStudioModel { get; init; } = "omnivoice";
    public string VoiceStudioVoice { get; init; } = "default";
    /// <summary>Empty = not sent (Voice Studio guesses).</summary>
    public string VoiceStudioLanguage { get; init; } = "fr";
    public int? VoiceStudioNumStep { get; init; }
    public int? VoiceStudioSeed { get; init; } = 42;

    /// <summary>Problems found while loading (bad numbers, bad URLs), one message per setting.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public const string DotEnvFileName = ".env";

    /// <summary>Loads from <c>.env</c> in <paramref name="directory"/> merged over the process environment.</summary>
    public static AppSettings Load(string directory)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string?)e.Value ?? "";
        return FromSources(env, EnvFile.Read(Path.Combine(directory, DotEnvFileName)));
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

        var answerFromText = values.TryGetValue("ANSWER_FROM_TEXT", out var aft)
            ? aft.Trim().ToLowerInvariant() is not ("0" or "false" or "no" or "")
            : d.AnswerFromText;

        var relayMaxWords = OptInt("RELAY_MAX_WORDS", d.RelayMaxWords);
        if (relayMaxWords is null)
        {
            errors.Add("RELAY_MAX_WORDS must be an integer (got \"\").");
            relayMaxWords = d.RelayMaxWords;
        }

        return new AppSettings
        {
            LiteLlmBaseUrl = Url("LITELLM_BASE_URL", d.LiteLlmBaseUrl),
            LiteLlmApiKey = Str("LITELLM_API_KEY", d.LiteLlmApiKey),
            LiteLlmModel = Str("LITELLM_MODEL", d.LiteLlmModel),
            TranscribePrompt = Str("TRANSCRIBE_PROMPT", d.TranscribePrompt),
            AnswerPrompt = Str("ANSWER_PROMPT", d.AnswerPrompt),
            AnswerTextPrompt = Str("ANSWER_TEXT_PROMPT", d.AnswerTextPrompt),
            OpenerPrompt = Str("OPENER_PROMPT", d.OpenerPrompt),
            ContinuePrompt = Str("CONTINUE_PROMPT", d.ContinuePrompt),
            ExpressivePrompt = Str("EXPRESSIVE_PROMPT", d.ExpressivePrompt),
            AnswerFromText = answerFromText,
            TranscribeTemperature = OptDouble("TRANSCRIBE_TEMPERATURE", d.TranscribeTemperature),
            ContinueModel = Str("CONTINUE_MODEL", d.ContinueModel).Trim(),
            ContinueReasoningEffort = Str("CONTINUE_REASONING_EFFORT", d.ContinueReasoningEffort).Trim(),
            RelayMaxWords = relayMaxWords.Value,
            VoiceStudioUrl = Url("VOICE_STUDIO_URL", d.VoiceStudioUrl),
            VoiceStudioApiKey = Str("VOICE_STUDIO_API_KEY", d.VoiceStudioApiKey),
            VoiceStudioModel = Str("VOICE_STUDIO_MODEL", d.VoiceStudioModel),
            VoiceStudioVoice = Str("VOICE_STUDIO_VOICE", d.VoiceStudioVoice),
            VoiceStudioLanguage = Str("VOICE_STUDIO_LANGUAGE", d.VoiceStudioLanguage).Trim(),
            VoiceStudioNumStep = OptInt("VOICE_STUDIO_NUM_STEP", d.VoiceStudioNumStep),
            VoiceStudioSeed = OptInt("VOICE_STUDIO_SEED", d.VoiceStudioSeed),
            Errors = errors,
        };
    }

    /// <summary>Configuration problems to show at startup (empty when valid).</summary>
    public IReadOnlyList<string> Validate() => Errors;

    public bool RelayAvailable => ContinueModel.Length > 0;
}
