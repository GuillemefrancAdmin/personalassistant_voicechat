namespace PersonalAssistant.VoiceChat.Core.Llm;

/// <summary>What went wrong with a model request, for the error the window shows.</summary>
public enum ModelFailure
{
    /// <summary>Not classified (an error raised by the app itself).</summary>
    Other,
    /// <summary>The server could not be reached (no connection, unknown host, refused).</summary>
    Unreachable,
    /// <summary>No reply in time.</summary>
    Timeout,
    /// <summary>The server answered with an HTTP error: see <see cref="ModelException.StatusCode"/>.</summary>
    Status,
    /// <summary>The server answered with something unreadable.</summary>
    BadReply,
}

/// <summary>Which service a model request went to.</summary>
public enum ModelService
{
    LiteLlm,
    Whisper,
}

/// <summary>A LiteLLM or Whisper failure, with the technical message ("LiteLLM unreachable: …", "LiteLLM 400: …"), the
/// HTTP status when the server answered with one, the kind of failure and the service.</summary>
public sealed class ModelException(
    string message, Exception? inner = null, int? statusCode = null, ModelFailure failure = ModelFailure.Other,
    ModelService service = ModelService.LiteLlm) : Exception(message, inner)
{
    /// <summary>The HTTP status the server answered with (401, 404, 500…), or null when it did not answer.</summary>
    public int? StatusCode { get; } = statusCode;

    public ModelFailure Failure { get; } = statusCode is not null && failure == ModelFailure.Other ? ModelFailure.Status : failure;

    public ModelService Service { get; } = service;
}
