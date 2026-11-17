using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gemma4Transcribe.Core.Configuration;
using Gemma4Transcribe.Core.Text;

namespace Gemma4Transcribe.Core.Tts;

/// <summary>A Voice Studio failure, with the message shown to the user
/// ("Voice Studio unreachable: …", "Voice Studio 500: …").</summary>
public sealed class VoiceStudioException(string message, Exception? inner = null) : Exception(message, inner);

public sealed record VoiceInfo(string Id, string Name, string Type, string Language)
{
    public bool IsProfile => Type == "profile";
    public string Display => Language.Length > 0 ? $"{Name} ({Language})" : Name;
}

public sealed record VoiceList(IReadOnlyList<VoiceInfo> Voices, string Default);

/// <summary>Synthesizes one chunk of text to audio.</summary>
public interface ISpeechSynthesizer
{
    /// <summary>Returns mono samples at <see cref="VoiceStudioClient.PcmSampleRate"/>
    /// (empty when the text is empty after tag normalization).</summary>
    Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct);
}

/// <summary>Voice Studio's OpenAI-compatible speech API.</summary>
public sealed class VoiceStudioClient(
    HttpClient http, AppSettings settings, TimeSpan? busyWait = null, TimeSpan? busyRetryDelay = null) : ISpeechSynthesizer
{
    /// <summary>Voice Studio's raw PCM output: 24 kHz 16-bit mono.</summary>
    public const int PcmSampleRate = 24000;

    /// <summary>Voice Studio runs one generation and queues one more; it answers 429 beyond that.</summary>
    private readonly TimeSpan _busyWait = busyWait ?? TimeSpan.FromSeconds(20);
    private readonly TimeSpan _busyRetryDelay = busyRetryDelay ?? TimeSpan.FromMilliseconds(200);

    private void Authorize(HttpRequestMessage r)
    {
        if (settings.VoiceStudioApiKey.Length > 0)
            r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.VoiceStudioApiKey);
    }

    /// <summary>Lists the voices: saved profiles first, then the other voices, each sorted by name.</summary>
    public async Task<VoiceList> ListVoicesAsync(CancellationToken ct)
    {
        HttpRequestMessage NewRequest()
        {
            var r = new HttpRequestMessage(HttpMethod.Get, $"{settings.VoiceStudioUrl}/v1/audio/voices");
            Authorize(r);
            return r;
        }
        using var response = await SendAsync(NewRequest, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var items = new List<VoiceInfo>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("voices", out var voices) && voices.ValueKind == JsonValueKind.Array)
            {
                foreach (var v in voices.EnumerateArray())
                {
                    var id = Str(v, "id") ?? Str(v, "voice_id");
                    if (id is null) continue;
                    items.Add(new VoiceInfo(id, Str(v, "name") ?? id, Str(v, "type", allowEmpty: true) ?? "", Str(v, "language") ?? ""));
                }
            }
        }
        catch (JsonException e)
        {
            throw new VoiceStudioException($"Voice Studio: unexpected response: {body}", e);
        }
        var sorted = items
            .OrderBy(v => v.IsProfile ? 0 : 1)
            .ThenBy(v => v.Name.ToLowerInvariant(), StringComparer.Ordinal)
            .ToList();
        return new VoiceList(sorted, settings.VoiceStudioVoice);
    }

    /// <summary>The <c>/v1/audio/speech</c> request body for a (normalized) text.</summary>
    public JsonObject BuildPayload(string text, string? voice)
    {
        var p = new JsonObject
        {
            ["model"] = settings.VoiceStudioModel,
            ["voice"] = string.IsNullOrEmpty(voice) ? settings.VoiceStudioVoice : voice,
            ["input"] = text,
            ["response_format"] = "pcm", // raw 24 kHz 16-bit little-endian mono
            ["stream_format"] = "audio",
        };
        if (settings.VoiceStudioLanguage.Length > 0) p["language"] = settings.VoiceStudioLanguage;
        if (settings.VoiceStudioNumStep is { } steps) p["num_step"] = steps;
        if (settings.VoiceStudioSeed is { } seed) p["seed"] = seed;
        return p;
    }

    /// <summary>Synthesizes text. Asks for streamed raw PCM: Voice Studio sends it as soon as
    /// it is generated, about 1 s sooner than its WAV response. Retries while Voice Studio is
    /// busy (429). Cancelling closes the connection, so Voice Studio stops generating.</summary>
    public async Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct)
    {
        text = SoundTags.NormalizeForSynthesis(text).Trim();
        if (text.Length == 0) return [];
        var payload = BuildPayload(text, voice).ToJsonString();
        var deadline = Stopwatch.GetTimestamp() + (long)(_busyWait.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            HttpRequestMessage NewRequest()
            {
                var r = new HttpRequestMessage(HttpMethod.Post, $"{settings.VoiceStudioUrl}/v1/audio/speech")
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                };
                Authorize(r);
                return r;
            }
            using var response = await SendAsync(NewRequest, HttpCompletionOption.ResponseHeadersRead, ct, allowBusy: true).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                // GPU worker busy (another app, or a previous answer): wait and retry.
                if (Stopwatch.GetTimestamp() > deadline) throw await ErrorAsync(response, ct).ConfigureAwait(false);
                await Task.Delay(_busyRetryDelay, ct).ConfigureAwait(false);
                continue;
            }
            var pcm = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return Pcm16ToFloat(pcm);
        }
    }

    public static float[] Pcm16ToFloat(ReadOnlySpan<byte> pcm)
    {
        var samples = new float[pcm.Length / 2];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(i * 2, 2)) / 32768f;
        return samples;
    }

    /// <summary>Sends a request built by <paramref name="newRequest"/>. A connection failure before
    /// any response (typically a pooled keep-alive connection the server just closed) is retried
    /// once on a fresh connection; synthesizing the same text twice is harmless.</summary>
    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> newRequest, HttpCompletionOption option, CancellationToken ct, bool allowBusy = false)
    {
        HttpResponseMessage response;
        try
        {
            using var request = newRequest();
            response = await http.SendAsync(request, option, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException first)
        {
            Trace.WriteLine($"[Voice Studio] send failed, retrying once: {Describe(first)}");
            try
            {
                using var retry = newRequest();
                response = await http.SendAsync(retry, option, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException e)
            {
                throw new VoiceStudioException($"Voice Studio unreachable: {Describe(e)}", e);
            }
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new VoiceStudioException("Voice Studio unreachable: request timed out", e);
        }
        if (response.IsSuccessStatusCode || (allowBusy && response.StatusCode == HttpStatusCode.TooManyRequests))
            return response;
        using (response) throw await ErrorAsync(response, ct).ConfigureAwait(false);
    }

    /// <summary>The exception message plus its innermost cause ("Connection reset by peer"…).</summary>
    private static string Describe(Exception e)
    {
        var inner = e;
        while (inner.InnerException is not null) inner = inner.InnerException;
        return ReferenceEquals(inner, e) ? e.Message : $"{e.Message} ({inner.Message})";
    }

    private static async Task<VoiceStudioException> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var message = ErrorMessage(body);
        Trace.WriteLine($"[Voice Studio {(int)response.StatusCode}] {message}");
        return new VoiceStudioException($"Voice Studio {(int)response.StatusCode}: {message}");
    }

    /// <summary><c>error</c> (string or <c>{message}</c>) or <c>detail</c> from a JSON body, else the raw body.</summary>
    internal static string ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                string? message = null;
                if (root.TryGetProperty("error", out var err))
                {
                    message = err.ValueKind switch
                    {
                        JsonValueKind.Object => Str(err, "message"),
                        JsonValueKind.String => err.GetString(),
                        _ => null,
                    };
                }
                if (string.IsNullOrEmpty(message) && root.TryGetProperty("detail", out var detail))
                    message = detail.ValueKind == JsonValueKind.String ? detail.GetString() : detail.GetRawText();
                if (!string.IsNullOrEmpty(message)) return message;
            }
        }
        catch (JsonException) { }
        return body;
    }

    private static string? Str(JsonElement obj, string name, bool allowEmpty = false) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && (allowEmpty || v.GetString()!.Length > 0) ? v.GetString() : null;
}
