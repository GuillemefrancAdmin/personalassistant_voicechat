using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Tts;

/// <summary>A Voice Studio failure, with the message shown to the user
/// ("Voice Studio unreachable: …", "Voice Studio 500: …").</summary>
public sealed class VoiceStudioException(string message, Exception? inner = null) : Exception(message, inner);

public sealed record VoiceInfo(string Id, string Name, string Type, string Language)
{
    public bool IsProfile => Type == "profile";
    public string Display => Language.Length > 0 ? $"{Name} ({Language})" : Name;
}

/// <param name="AllowedIds">Ids the user may pick (<c>VOICE_STUDIO_VOICES</c>), or null when every voice is allowed.</param>
/// <param name="Variants">The emotion variants of the voices (« Male-standard - joyeux »), hidden from <paramref name="Voices"/>: see <see cref="EmotionVoices"/>.</param>
public sealed record VoiceList(IReadOnlyList<VoiceInfo> Voices, string Default, IReadOnlySet<string>? AllowedIds = null,
    IReadOnlyDictionary<(string Voice, string Emotion), string>? Variants = null)
{
    /// <summary>The id of the voice <paramref name="voiceId"/> recorded in <paramref name="emotion"/>, or null when it has no such variant.</summary>
    public string? VariantOf(string? voiceId, string emotion) =>
        Variants is { Count: > 0 } && Voices.FirstOrDefault(v => v.Id == voiceId) is { } voice ? EmotionVoices.VariantId(Variants, voice.Name, emotion) : null;

    /// <summary>Keeps only the wanted voices (matched by id, or by name ignoring case), in the
    /// wanted order; the default stays if allowed, else the first one. No wanted list, or none
    /// of them found: every voice, unchanged default (port of <c>filter_voices</c>).</summary>
    public static VoiceList Filter(IReadOnlyList<VoiceInfo> items, IReadOnlyList<string> wanted, string defaultVoice)
    {
        if (wanted.Count == 0) return new VoiceList(items, defaultVoice);
        var kept = new List<VoiceInfo>();
        foreach (var w in wanted)
        {
            var match = items.FirstOrDefault(v => v.Id == w || string.Equals(v.Name, w, StringComparison.OrdinalIgnoreCase));
            if (match is not null && !kept.Contains(match)) kept.Add(match);
        }
        if (kept.Count == 0)
        {
            Trace.WriteLine($"[voices] none of VOICE_STUDIO_VOICES={string.Join(',', wanted)} exists in Voice Studio; listing all");
            return new VoiceList(items, defaultVoice);
        }
        var ids = kept.Select(v => v.Id).ToHashSet(StringComparer.Ordinal);
        return new VoiceList(kept, ids.Contains(defaultVoice) ? defaultVoice : kept[0].Id, ids);
    }

    public bool IsAllowed(string? voice) => AllowedIds is null || (voice is not null && AllowedIds.Contains(voice));

    /// <summary>The voice to synthesize with (port of <c>allowed_voice</c>): the chosen one if
    /// allowed, else the allowed default. With <c>VOICE_STUDIO_VOICES</c> set and the list not
    /// loaded (Voice Studio down), <c>VOICE_STUDIO_VOICE</c>.</summary>
    public static string ResolveVoice(VoiceList? list, string? voice, AppSettings settings)
    {
        voice = string.IsNullOrEmpty(voice) ? null : voice;
        if (settings.VoiceStudioVoices.Count == 0) return voice ?? settings.VoiceStudioVoice;
        if (list is null) return settings.VoiceStudioVoice;
        return list.IsAllowed(voice) ? voice ?? list.Default : list.Default;
    }
}

/// <summary>Synthesizes one chunk of text to audio.</summary>
public interface ISpeechSynthesizer
{
    /// <summary>Returns mono samples at <see cref="VoiceStudioClient.PcmSampleRate"/>
    /// (empty when the text is empty after tag normalization).</summary>
    Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct);

    /// <summary>The same at a speaking <paramref name="speed"/> (1 is normal). A synthesizer that cannot change it speaks at its own pace.</summary>
    Task<float[]> SynthesizeAsync(string text, string? voice, double speed, CancellationToken ct) => SynthesizeAsync(text, voice, ct);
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

    /// <summary>Where the voice list is read from: the LiteLLM proxy unless <c>VOICE_STUDIO_VOICES_URL</c> names another
    /// address; changing it applies from the next load.</summary>
    public string VoicesUrl { get; set; } = settings.VoicesEndpoint;

    /// <summary>Speech goes through the LiteLLM proxy with the LiteLLM key.</summary>
    private void Authorize(HttpRequestMessage r)
    {
        if (settings.LiteLlmApiKey.Length > 0)
            r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.LiteLlmApiKey);
    }

    /// <summary>Lists the voices: saved profiles first, then the other voices, each sorted by
    /// name; with <c>VOICE_STUDIO_VOICES</c>, only those, in that order.</summary>
    public async Task<VoiceList> ListVoicesAsync(CancellationToken ct)
    {
        HttpRequestMessage NewRequest()
        {
            // Through the proxy: the LiteLLM key. Elsewhere (Voice Studio itself): its own key, never the LiteLLM one.
            var r = new HttpRequestMessage(HttpMethod.Get, $"{VoicesUrl}/v1/audio/voices");
            var viaProxy = string.Equals(VoicesUrl.TrimEnd('/'), settings.LiteLlmRoot, StringComparison.OrdinalIgnoreCase);
            var key = viaProxy ? settings.LiteLlmApiKey : settings.VoicesApiKey;
            if (key.Length > 0)
                r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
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
        var (plain, variants) = EmotionVoices.Split(sorted);
        return VoiceList.Filter(plain, settings.VoiceStudioVoices, settings.VoiceStudioVoice) with { Variants = variants };
    }

    /// <summary>The <c>/v1/audio/speech</c> request body for a (normalized) text.</summary>
    public JsonObject BuildPayload(string text, string? voice, double speed = 1.0)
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
        if (Math.Abs(speed - 1.0) > 0.001) p["speed"] = Math.Round(Math.Clamp(speed, 0.25, 4.0), 3);
        return p;
    }

    /// <summary>Synthesizes text. Asks for streamed raw PCM: Voice Studio sends it as soon as
    /// it is generated, about 1 s sooner than its WAV response. Retries while Voice Studio is
    /// busy (429). Cancelling closes the connection, so Voice Studio stops generating.</summary>
    public Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct) => SynthesizeAsync(text, voice, 1.0, ct);

    /// <summary>Synthesizes text at a speaking <paramref name="speed"/> (1 is normal; the emotion's speed).</summary>
    public async Task<float[]> SynthesizeAsync(string text, string? voice, double speed, CancellationToken ct)
    {
        text = SoundTags.NormalizeForSynthesis(text).Trim();
        if (text.Length == 0) return [];
        var payload = BuildPayload(text, voice, speed).ToJsonString();
        var deadline = Stopwatch.GetTimestamp() + (long)(_busyWait.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            HttpRequestMessage NewRequest()
            {
                var r = new HttpRequestMessage(HttpMethod.Post, $"{settings.LiteLlmBaseUrl}/audio/speech")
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
