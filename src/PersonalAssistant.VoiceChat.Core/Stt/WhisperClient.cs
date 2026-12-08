using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Network;
using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Stt;

/// <summary>Turns a recording into text (no prompt, no answer: a transcription only).</summary>
public interface ISpeechToText
{
    /// <summary>The transcript of a 16 kHz mono WAV; throws <see cref="ModelException"/> on failure.</summary>
    Task<CompletionResult> TranscribeAsync(byte[] wav, CancellationToken ct);
}

/// <summary>Whisper (large-v3-turbo by default) through an OpenAI-compatible <c>/audio/transcriptions</c> endpoint
/// (faster-whisper behind speaches, see deploy/whisper).</summary>
public sealed class WhisperClient(HttpClient http, AppSettings settings) : ISpeechToText
{
    private Uri Endpoint => new($"{settings.WhisperEndpoint.TrimEnd('/')}/audio/transcriptions");

    public async Task<CompletionResult> TranscribeAsync(byte[] wav, CancellationToken ct)
    {
        var t0 = Stopwatch.GetTimestamp();
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "audio.wav");
        form.Add(new StringContent(settings.WhisperModel), "model");
        if (settings.WhisperLanguage.Length > 0) form.Add(new StringContent(settings.WhisperLanguage), "language");
        form.Add(new StringContent("0"), "temperature");
        form.Add(new StringContent("json"), "response_format");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = form };
        if (settings.WhisperApiKey.Length > 0)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.WhisperApiKey);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            var message = NetworkErrorHelper.DescribeNetworkError(e, Endpoint.ToString(), "Whisper");
            throw new ModelException(message, e, (int?)e.StatusCode, ModelFailure.Unreachable, ModelService.Whisper);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            var message = NetworkErrorHelper.DescribeNetworkError(e, Endpoint.ToString(), "Whisper");
            throw new ModelException(message, e, failure: ModelFailure.Timeout, service: ModelService.Whisper);
        }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new ModelException($"Whisper: HTTP {(int)response.StatusCode} {Shorten(body)}", statusCode: (int)response.StatusCode, service: ModelService.Whisper);
            string text;
            try
            {
                using var doc = JsonDocument.Parse(body);
                text = doc.RootElement.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            }
            catch (JsonException e)
            {
                throw new ModelException($"Whisper: unreadable reply {Shorten(body)}", e, failure: ModelFailure.BadReply, service: ModelService.Whisper);
            }
            return new CompletionResult(WhisperText.Clean(text), new TokenUsage(null, null),
                Math.Round(Stopwatch.GetElapsedTime(t0).TotalMilliseconds, 1));
        }
    }

    private static string Shorten(string s) => s.Length > 200 ? s[..200] + "…" : s;
}

/// <summary>Whisper's transcript tidied: the stock sentences it makes up for silence or noise (learned
/// from subtitled videos) are dropped when they are all it heard.</summary>
public static class WhisperText
{
    private static readonly string[] Inventions =
    [
        "sous-titres réalisés par la communauté d'amara.org",
        "sous-titrage st' 501",
        "sous-titrage fr",
        "sous-titrage société radio-canada",
        "sous-titres par la communauté d'amara.org",
        "merci d'avoir regardé cette vidéo",
        "merci d'avoir regardé",
        "abonnez-vous",
        "thank you for watching",
        "thanks for watching",
    ];

    public static string Clean(string text)
    {
        var t = text.Trim();
        var key = Key(t);
        return key.Length == 0 || Inventions.Any(i => Key(i) == key) ? "" : t;
    }

    /// <summary>Lower case, no accents, letters and digits only (so punctuation and "!" do not matter).</summary>
    private static string Key(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
