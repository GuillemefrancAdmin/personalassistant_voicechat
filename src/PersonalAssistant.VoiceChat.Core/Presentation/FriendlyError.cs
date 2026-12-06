using System.Net;
using System.Text.RegularExpressions;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Properties;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Presentation;

/// <summary>A button of the error card: a stable id (what agents see in <c>errorActions</c>) and its French label.</summary>
public sealed record ErrorAction(string Id, string Label);

/// <summary>An error as the window shows it: a stable kind, a short French title, a sentence saying what to do, the
/// technical text with no key in it, and the buttons that apply.</summary>
public sealed partial record FriendlyError(string Kind, string Title, string Hint, string Detail, IReadOnlyList<ErrorAction> Actions)
{
    public const string MicrophoneDenied = "microphone_denied";
    public const string MicrophoneMissing = "microphone_missing";
    public const string ServerUnreachable = "server_unreachable";
    public const string ServerTimeout = "server_timeout";
    public const string KeyRefused = "key_refused";
    public const string ModelError = "model_error";
    public const string VoiceFailed = "voice_failed";
    public const string TranscriptionFailed = "transcription_failed";
    public const string ConversationBusy = "conversation_busy";
    public const string Generic = "generic";

    public const string OpenMicSettings = "open_mic_settings";
    public const string Retry = "retry";
    public const string Checks = "checks";
    public const string OpenServer = "open_server";
    public const string OpenLog = "open_log";

    /// <summary>Every kind, in the order of the spec.</summary>
    public static IReadOnlyList<string> Kinds { get; } =
        [MicrophoneDenied, MicrophoneMissing, ServerUnreachable, ServerTimeout, KeyRefused, ModelError, VoiceFailed, TranscriptionFailed, ConversationBusy, Generic];

    private static readonly Dictionary<string, string[]> ActionsOf = new()
    {
        [MicrophoneDenied] = [OpenMicSettings, Retry],
        [MicrophoneMissing] = [Retry],
        [ServerUnreachable] = [Retry, Checks, OpenServer],
        [ServerTimeout] = [Retry, Checks],
        [KeyRefused] = [OpenServer, Checks],
        [ModelError] = [Retry, Checks, OpenLog],
        [VoiceFailed] = [Checks, OpenLog],
        [TranscriptionFailed] = [Retry, Checks],
        [ConversationBusy] = [],
        [Generic] = [OpenLog],
    };

    /// <summary>The text of <c>Error</c> and <c>get_state.error</c>: the title, then what to do.</summary>
    public string Text => $"{Title}. {Hint}";

    public bool CanRetry => Actions.Any(a => a.Id == Retry);

    /// <summary>The same card without « Réessayer » (when there is nothing to repeat).</summary>
    public FriendlyError WithoutRetry() => CanRetry ? this with { Actions = [.. Actions.Where(a => a.Id != Retry)] } : this;

    /// <summary>The card for a known kind, with its technical text (keys hidden).</summary>
    public static FriendlyError Of(string kind, string detail, IEnumerable<string>? secrets = null, int? status = null, bool whisper = false)
    {
        if (!ActionsOf.ContainsKey(kind)) kind = Generic;
        var hint = kind switch
        {
            KeyRefused when whisper => Errors.key_refused_Hint_Whisper,
            ModelError => string.Format(Errors.model_error_Hint, status is { } s ? string.Format(Errors.StatusSuffix, s) : ""),
            _ => Errors.ResourceManager.GetString($"{kind}_Hint", Errors.Culture)!,
        };
        return new(kind, Errors.ResourceManager.GetString($"{kind}_Title", Errors.Culture)!, hint,
            LogRedaction.Redact(detail, secrets ?? []), [.. ActionsOf[kind].Select(Action)]);
    }

    public static ErrorAction Action(string id) => new(id, Errors.ResourceManager.GetString($"Action_{id}", Errors.Culture) ?? id);

    /// <summary>Classify an exception by its type and status, then by its message.</summary>
    public static FriendlyError From(Exception e, IEnumerable<string>? secrets = null)
    {
        var detail = e.Message;
        switch (e)
        {
            case MicrophoneUnavailableException mic:
                return Of(mic.Problem == MicrophoneProblem.Denied ? MicrophoneDenied : MicrophoneMissing, detail, secrets);
            case ModelException { StatusCode: 401 or 403 } m:
                return Of(KeyRefused, detail, secrets, whisper: m.Service == ModelService.Whisper);
            case ModelException { Failure: ModelFailure.Unreachable }:
                return Of(ServerUnreachable, detail, secrets);
            case ModelException { Failure: ModelFailure.Timeout }:
                return Of(ServerTimeout, detail, secrets);
            case ModelException { Service: ModelService.Whisper }:
                return Of(TranscriptionFailed, detail, secrets);
            case ModelException { Failure: ModelFailure.Status or ModelFailure.BadReply } m:
                return Of(ModelError, detail, secrets, m.StatusCode);
            case VoiceStudioException:
                return Of(IsKeyRefused(detail) ? KeyRefused : VoiceFailed, detail, secrets);
            case HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }:
                return Of(KeyRefused, detail, secrets);
            case HttpRequestException { StatusCode: null }:
                return Of(ServerUnreachable, detail, secrets);
            case HttpRequestException h:
                return Of(ModelError, detail, secrets, (int)h.StatusCode!.Value);
            case TimeoutException or TaskCanceledException:
                return Of(ServerTimeout, detail, secrets);
            case IOException { HResult: SharingViolation or LockViolation }:
                return Of(ConversationBusy, detail, secrets);
        }
        var byMessage = From(detail, secrets);
        return byMessage.Kind == Generic && e.InnerException is { } inner && From(inner, secrets) is { Kind: not Generic } deeper
            ? deeper with { Detail = byMessage.Detail }
            : byMessage;
    }

    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    /// <summary>Classify an error that only arrives as text (events, older code paths).</summary>
    public static FriendlyError From(string message, IEnumerable<string>? secrets = null)
    {
        var kind = message switch
        {
            _ when Contains(message, "Microphone access denied", "accès au micro refusé") => MicrophoneDenied,
            _ when Contains(message, "No microphone", "aucun micro") => MicrophoneMissing,
            _ when IsKeyRefused(message) => KeyRefused,
            _ when Contains(message, "timed out", "timeout", "délai dépassé") => ServerTimeout,
            _ when Contains(message, "unreachable", "injoignable", "No such host", "Connection refused", "actively refused", "No connection could be made") => ServerUnreachable,
            _ when message.StartsWith("Whisper", StringComparison.OrdinalIgnoreCase) => TranscriptionFailed,
            _ when message.StartsWith("Voice Studio", StringComparison.OrdinalIgnoreCase) => VoiceFailed,
            _ when StatusLine().IsMatch(message) => ModelError,
            _ when Contains(message, "en cours d'utilisation", "being used by another process") => ConversationBusy,
            _ => Generic,
        };
        var status = StatusLine().Match(message) is { Success: true } m ? int.Parse(m.Groups[1].Value) : (int?)null;
        return Of(kind, message, secrets, status, whisper: message.StartsWith("Whisper", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsKeyRefused(string message) =>
        KeyStatus().IsMatch(message) || Contains(message, "Authentication Error", "Unauthorized", "invalid api key", "Invalid API Key");

    private static bool Contains(string text, params string[] needles) =>
        needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\b(?:LiteLLM|Whisper: HTTP|Voice Studio|HTTP)\s*(?:40[13])\b")]
    private static partial Regex KeyStatus();

    [GeneratedRegex(@"\b(?:LiteLLM|HTTP)\s*([45]\d\d)\b")]
    private static partial Regex StatusLine();
}
