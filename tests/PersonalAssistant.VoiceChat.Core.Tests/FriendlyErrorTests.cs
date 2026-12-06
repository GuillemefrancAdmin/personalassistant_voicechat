using System.Net;
using System.Runtime.InteropServices;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class FriendlyErrorTests
{
    private static string[] Ids(FriendlyError e) => [.. e.Actions.Select(a => a.Id)];

    [Fact]
    public void A_refused_key_names_the_setting_and_offers_the_server_and_the_checks()
    {
        var e = FriendlyError.From(new ModelException("LiteLLM 401: Authentication Error, sk-secret123 is invalid", statusCode: 401), ["sk-secret123"]);
        Assert.Equal(FriendlyError.KeyRefused, e.Kind);
        Assert.Equal("Clé d'accès refusée", e.Title);
        Assert.Equal("Vérifie LITELLM_API_KEY dans Outils › Serveur.", e.Hint);
        Assert.Equal([FriendlyError.OpenServer, FriendlyError.Checks], Ids(e));
        Assert.Equal(["Ouvrir Outils › Serveur", "Vérifications"], e.Actions.Select(a => a.Label));
        Assert.Contains("Authentication Error", e.Detail);
        Assert.DoesNotContain("sk-secret123", e.Detail);
    }

    [Fact]
    public void A_refused_whisper_key_names_whisper_s_setting() =>
        Assert.Equal("Vérifie WHISPER_API_KEY dans Outils › Serveur.",
            FriendlyError.From(new ModelException("Whisper: HTTP 403 forbidden", statusCode: 403, service: ModelService.Whisper)).Hint);

    [Fact]
    public void An_unreachable_server_keeps_the_original_message_as_detail()
    {
        var e = FriendlyError.From(new ModelException("LiteLLM unreachable: No such host is known.", new HttpRequestException("x"), failure: ModelFailure.Unreachable));
        Assert.Equal(FriendlyError.ServerUnreachable, e.Kind);
        Assert.Equal("Le serveur ne répond pas", e.Title);
        Assert.False(string.IsNullOrWhiteSpace(e.Hint));
        Assert.Equal("LiteLLM unreachable: No such host is known.", e.Detail);
        Assert.Equal([FriendlyError.Retry, FriendlyError.Checks, FriendlyError.OpenServer], Ids(e));
    }

    [Fact]
    public void A_timeout_is_a_server_timeout()
    {
        Assert.Equal(FriendlyError.ServerTimeout, FriendlyError.From(new ModelException("LiteLLM: timeout", failure: ModelFailure.Timeout)).Kind);
        Assert.Equal(FriendlyError.ServerTimeout, FriendlyError.From(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout")).Kind);
    }

    [Fact]
    public void A_denied_microphone_offers_windows_settings_and_retry()
    {
        var e = FriendlyError.From(new MicrophoneUnavailableException(new COMException("denied", unchecked((int)0x80070005))));
        Assert.Equal(FriendlyError.MicrophoneDenied, e.Kind);
        Assert.Equal("Le micro n'est pas accessible", e.Title);
        Assert.Equal([FriendlyError.OpenMicSettings, FriendlyError.Retry], Ids(e));
        Assert.Equal("Ouvrir les paramètres du micro", e.Actions[0].Label);
    }

    [Fact]
    public void A_missing_microphone_asks_to_plug_one_in()
    {
        var e = FriendlyError.From(new MicrophoneUnavailableException(new COMException("none", unchecked((int)0x80070490))));
        Assert.Equal(FriendlyError.MicrophoneMissing, e.Kind);
        Assert.Equal("Aucun micro trouvé", e.Title);
        Assert.Contains("Branche un micro", e.Hint);
    }

    [Fact]
    public void Another_http_status_is_a_model_error_with_the_status_in_the_hint()
    {
        var e = FriendlyError.From(new ModelException("LiteLLM 500: boom", statusCode: 500));
        Assert.Equal(FriendlyError.ModelError, e.Kind);
        Assert.Contains("(500)", e.Hint);
    }

    [Fact]
    public void A_whisper_failure_is_a_transcription_failure() =>
        Assert.Equal(FriendlyError.TranscriptionFailed,
            FriendlyError.From(new ModelException("Whisper: HTTP 500 oops", statusCode: 500, service: ModelService.Whisper)).Kind);

    [Fact]
    public void A_voice_studio_failure_is_a_voice_failure() =>
        Assert.Equal(FriendlyError.VoiceFailed, FriendlyError.From(new VoiceStudioException("Voice Studio 500: engine crashed")).Kind);

    [Fact]
    public void A_file_held_by_windows_is_a_busy_conversation() =>
        Assert.Equal(FriendlyError.ConversationBusy,
            FriendlyError.From(new IOException("The process cannot access the file", unchecked((int)0x80070020))).Kind);

    [Fact]
    public void An_http_error_without_status_is_unreachable_and_with_401_a_refused_key()
    {
        Assert.Equal(FriendlyError.ServerUnreachable, FriendlyError.From(new HttpRequestException("Connection refused")).Kind);
        Assert.Equal(FriendlyError.KeyRefused, FriendlyError.From(new HttpRequestException("nope", null, HttpStatusCode.Unauthorized)).Kind);
    }

    [Fact]
    public void An_unknown_error_is_generic_with_its_text_under_details()
    {
        var e = FriendlyError.From(new InvalidOperationException("Sequence contains no elements"));
        Assert.Equal(FriendlyError.Generic, e.Kind);
        Assert.Equal("Une erreur est survenue", e.Title);
        Assert.Equal("Sequence contains no elements", e.Detail);
        Assert.Equal([FriendlyError.OpenLog], Ids(e));
    }

    [Fact]
    public void A_known_cause_inside_an_unknown_error_is_found()
    {
        var e = FriendlyError.From(new InvalidOperationException("wrapper", new ModelException("LiteLLM 401: bad key", statusCode: 401)));
        Assert.Equal(FriendlyError.KeyRefused, e.Kind);
        Assert.Equal("wrapper", e.Detail);
    }

    [Theory]
    [InlineData("LiteLLM unreachable: No such host is known.", FriendlyError.ServerUnreachable)]
    [InlineData("LiteLLM unreachable: request timed out", FriendlyError.ServerTimeout)]
    [InlineData("LiteLLM 401: Authentication Error", FriendlyError.KeyRefused)]
    [InlineData("LiteLLM 404: model not found", FriendlyError.ModelError)]
    [InlineData("Whisper: unreadable reply <html>", FriendlyError.TranscriptionFailed)]
    [InlineData("Voice Studio unreachable: request timed out", FriendlyError.ServerTimeout)]
    [InlineData("Voice Studio 500: engine crashed", FriendlyError.VoiceFailed)]
    [InlineData("Microphone access denied by Windows.", FriendlyError.MicrophoneDenied)]
    [InlineData("No microphone found.", FriendlyError.MicrophoneMissing)]
    [InlineData("Cette conversation est en cours d'utilisation : attends la fin de la réponse.", FriendlyError.ConversationBusy)]
    [InlineData("Quelque chose d'imprévu", FriendlyError.Generic)]
    public void Messages_are_classified_when_only_the_text_is_known(string message, string kind) =>
        Assert.Equal(kind, FriendlyError.From(message).Kind);

    [Fact]
    public void Keys_written_in_the_text_are_hidden_even_when_unknown()
    {
        var e = FriendlyError.From("failed with LITELLM_API_KEY=sk-abc123 set");
        Assert.DoesNotContain("sk-abc123", e.Detail);
    }

    [Fact]
    public void Every_kind_has_a_french_title_and_hint()
    {
        foreach (var kind in FriendlyError.Kinds)
        {
            var e = FriendlyError.Of(kind, "detail");
            Assert.Equal(kind, e.Kind);
            Assert.False(string.IsNullOrWhiteSpace(e.Title), kind);
            Assert.False(string.IsNullOrWhiteSpace(e.Hint), kind);
            Assert.All(e.Actions, a => Assert.NotEqual(a.Id, a.Label));
        }
    }

    [Fact]
    public void The_text_is_the_title_then_the_hint_and_retry_can_be_removed()
    {
        var e = FriendlyError.Of(FriendlyError.ServerTimeout, "x");
        Assert.StartsWith("Le serveur met trop de temps à répondre. ", e.Text);
        Assert.True(e.CanRetry);
        Assert.False(e.WithoutRetry().CanRetry);
        Assert.Equal([FriendlyError.Checks], Ids(e.WithoutRetry()));
    }
}
