using System.Diagnostics;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Stt;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Llm;

/// <summary>One warm-up step: what was loaded, whether it worked, and how long it took.</summary>
public sealed record WarmUpStep(string Name, bool Ok, double ElapsedMs, string? Error = null);

/// <summary>Loads every model the app uses with tiny requests (results discarded), so the
/// first question doesn't pay the model loading: the relay model, then Gemma with text and
/// with a short silent clip (last, since every question starts with it and it shares GPU 0
/// with the relay model), and alongside, Whisper (when configured), the web search and each voice. Never throws.</summary>
public sealed class ModelWarmUp(
    LiteLlmClient llm, AppSettings settings, ISpeechSynthesizer? speech = null, WebSearchClient? search = null,
    SpeakerIdentifier? speakers = null, ISpeechToText? whisper = null)
{
    public async Task<IReadOnlyList<WarmUpStep>> RunAsync(IReadOnlyList<string> voices, CancellationToken ct = default)
    {
        var models = ModelsAsync(ct);
        var others = SearchAndVoicesAsync(voices, ct);
        await Task.WhenAll(models, others).ConfigureAwait(false);
        return [.. models.Result, .. others.Result];
    }

    private static JsonObject Chat(string model, string text) => new()
    {
        ["model"] = model,
        ["stream"] = false,
        ["max_tokens"] = 5,
        ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = text }),
    };

    private async Task<List<WarmUpStep>> ModelsAsync(CancellationToken ct)
    {
        var steps = new List<WarmUpStep>();
        if (settings.RelayAvailable)
        {
            var p = Chat(settings.ContinueModel, "Dis bonjour.");
            if (settings.ContinueReasoningEffort.Length > 0) p["reasoning_effort"] = settings.ContinueReasoningEffort;
            steps.Add(await StepAsync($"relay model {settings.ContinueModel}", () => llm.CompleteAsync(p, ct)).ConfigureAwait(false));
        }
        steps.Add(await StepAsync($"gemma text {settings.LiteLlmModel}",
            () => llm.CompleteAsync(Chat(settings.LiteLlmModel, "Dis bonjour."), ct)).ConfigureAwait(false));
        var silence = new float[Resampler.ModelSampleRate / 2];
        var wav = Convert.ToBase64String(WavEncoder.Encode16BitMono(silence, Resampler.ModelSampleRate));
        var audio = ChatPayloads.Audio(settings.LiteLlmModel, wav, settings.TranscribePrompt, stream: false, settings.TranscribeTemperature);
        audio["max_tokens"] = 5;
        steps.Add(await StepAsync($"gemma audio {settings.LiteLlmModel}", () => llm.CompleteAsync(audio, ct)).ConfigureAwait(false));
        return steps;
    }

    private async Task<List<WarmUpStep>> SearchAndVoicesAsync(IReadOnlyList<string> voices, CancellationToken ct)
    {
        var steps = new List<WarmUpStep>();
        if (whisper is not null)
        {
            var silence = WavEncoder.Encode16BitMono(new float[Resampler.ModelSampleRate / 2], Resampler.ModelSampleRate);
            steps.Add(await StepAsync($"whisper {settings.WhisperModel}", () => whisper.TranscribeAsync(silence, ct)).ConfigureAwait(false));
        }
        if (speakers is not null)
        {
            // The speaker model and the profile file (CPU). A failure is reported, never fatal.
            steps.Add(await StepAsync("speaker model", () => Task.Run(() =>
            {
                speakers.Preload();
                if (speakers.UnavailableReason is { } reason) throw new InvalidOperationException(reason);
            }, ct)).ConfigureAwait(false));
        }
        if (search is not null)
        {
            steps.Add(await StepAsync($"web search {settings.WebSearchTool}", async () =>
            {
                var outcome = await search.SearchAsync("météo Montréal", ct).ConfigureAwait(false);
                // "no results" still loaded the provider; a real failure is reported.
                if (outcome.Error is { } e && e != "no results") throw new InvalidOperationException(e);
            }).ConfigureAwait(false));
        }
        if (speech is not null)
        {
            foreach (var voice in voices.Distinct())
                steps.Add(await StepAsync($"voice {voice}", () => speech.SynthesizeAsync("Bonjour.", voice, ct)).ConfigureAwait(false));
        }
        return steps;
    }

    private static async Task<WarmUpStep> StepAsync(string name, Func<Task> action)
    {
        var t0 = Stopwatch.GetTimestamp();
        try
        {
            await action().ConfigureAwait(false);
            return new WarmUpStep(name, true, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new WarmUpStep(name, false, Stopwatch.GetElapsedTime(t0).TotalMilliseconds, e.Message);
        }
    }
}
