using System.Diagnostics;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Stt;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Diagnostics;

/// <summary>What one check was about: a stable id, the name written to the log, and whether it needs a server or not.</summary>
public enum CheckKind
{
    /// <summary>A small request to a model or a service.</summary>
    Server,

    /// <summary>Answered locally: a file, a setting.</summary>
    Local,
}

/// <summary>One check result: what was checked, whether it worked, how long it took, and when it does not apply, the
/// setting that leaves it out. Never throws: a failure is a step with <see cref="Ok"/> false and the reason.</summary>
public sealed record CheckStep(string Id, string Name, bool Ok, double ElapsedMs, string? Error = null, string? SkippedBecause = null)
{
    /// <summary>The check runs but does not apply: its setting is off or empty.</summary>
    public bool Skipped => SkippedBecause is not null;
}

/// <summary>The whole run: every step, the counts and what the user can still do. Worded in French for the window.</summary>
public sealed record DiagnosticsRun(DateTimeOffset At, IReadOnlyList<CheckStep> Steps)
{
    public int OkCount => Steps.Count(s => s.Ok);
    public int FailedCount => Steps.Count(s => !s.Ok && !s.Skipped);
    public int SkippedCount => Steps.Count(s => s.Skipped);

    /// <summary>Transcription works when at least one transcriber answers: Gemma with audio, or Whisper when it is configured.
    /// « Transcription Whisper » picks Whisper, and the checkbox off picks Gemma; either answering is enough to transcribe.</summary>
    public bool CanTranscribe => Steps.Any(s => (s.Id == CheckIds.GemmaAudio || s.Id == CheckIds.Whisper) && s.Ok);

    /// <summary>The answer model answers, which is what answering a question needs.</summary>
    public bool CanAnswer => Steps.Any(s => s.Id == CheckIds.GemmaText && s.Ok);

    /// <summary>One line: how many lines are ok, failed or not configured, and whether the app can transcribe and answer.</summary>
    public string Summary =>
        $"{OkCount} ok, {FailedCount} échoué{(FailedCount > 1 ? "s" : "")}, {SkippedCount} non configuré" +
        (SkippedCount > 1 ? "s" : "") + " · " +
        (CanTranscribe && CanAnswer ? "l'application peut transcrire et répondre"
            : CanTranscribe ? "l'application peut transcrire, mais pas répondre"
            : CanAnswer ? "l'application peut répondre, mais pas transcrire"
            : "l'application ne peut ni transcrire ni répondre");
}

/// <summary>Stable ids for every check, so an agent and the window agree on what a line means.</summary>
public static class CheckIds
{
    public const string Settings = "settings";
    public const string Relay = "relay";
    public const string RelaySpeculative = "relay_speculative";
    public const string GemmaText = "gemma-text";
    public const string GemmaAudio = "gemma-audio";
    public const string Whisper = "whisper";
    public const string SpeakerModel = "speaker-model";
    public const string CommandModel = "command-model";
    public const string WebSearch = "web-search";
    public const string Voice = "voice";
    public const string ControlPort = "control-port";
}

/// <summary>Loads every model the app uses with tiny requests (results discarded), so the first question doesn't pay the
/// model loading, and answers the same questions again on demand for the « Vérifications » view: the relay model, then
/// Gemma with text and with a short silent clip (last, since every question starts with it and it shares GPU 0 with the
/// relay model), and alongside, Whisper (when configured), the web search and each voice. Local checks (a model file, a
/// setting) need no request. Never throws.</summary>
public sealed class DiagnosticsRunner(
    LiteLlmClient llm, AppSettings settings, ISpeechSynthesizer? speech = null, WebSearchClient? search = null,
    SpeakerIdentifier? speakers = null, ISpeechToText? whisper = null, string? appDirectory = null,
    Func<VoskCommandRecognizer?>? commands = null, Func<bool>? controlPortListening = null)
{
    public async Task<DiagnosticsRun> RunAsync(IReadOnlyList<string> voices, CancellationToken ct = default)
    {
        var models = ModelsAsync(ct);
        var others = SearchAndVoicesAsync(voices, ct);
        await Task.WhenAll(models, others).ConfigureAwait(false);
        return new DiagnosticsRun(TimeProvider.System.GetLocalNow(), [.. LocalChecks(), .. models.Result, .. others.Result]);
    }

    private static JsonObject Chat(string model, string text) => new()
    {
        ["model"] = model,
        ["stream"] = false,
        ["max_tokens"] = 5,
        ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = text }),
    };

    private async Task<List<CheckStep>> ModelsAsync(CancellationToken ct)
    {
        var steps = new List<CheckStep>();
        if (settings.RelayAvailable)
        {
            var p = Chat(settings.ContinueModel, "Dis bonjour.");
            if (settings.ContinueReasoningEffort.Length > 0) p["reasoning_effort"] = settings.ContinueReasoningEffort;
            // The checks read memories like any request but must not leave any (MemoryHeaders.StoreNothing).
            steps.Add(await StepAsync(CheckIds.Relay, $"relay model {settings.ContinueModel}", () => llm.CompleteAsync(p, ct, MemoryHeaders.StoreNothing)).ConfigureAwait(false));
            // The speculative relay needs the route to stream an answer to its payload: ask for one and
            // read what comes back. Ok = the answer pipeline may speculate; not Ok = it keeps the serial order.
            steps.Add(await SpeculativeProbeAsync(ct).ConfigureAwait(false));
        }
        else
        {
            steps.Add(Skipped(CheckIds.Relay, "relay model", "CONTINUE_MODEL"));
            steps.Add(Skipped(CheckIds.RelaySpeculative, "relais spéculatif", "CONTINUE_MODEL"));
        }
        steps.Add(await StepAsync(CheckIds.GemmaText, $"gemma text {settings.LiteLlmModel}",
            () => llm.CompleteAsync(Chat(settings.LiteLlmModel, "Dis bonjour."), ct, MemoryHeaders.StoreNothing)).ConfigureAwait(false));
        var silence = new float[Resampler.ModelSampleRate / 2];
        var wav = Convert.ToBase64String(WavEncoder.Encode16BitMono(silence, Resampler.ModelSampleRate));
        var audio = ChatPayloads.Audio(settings.LiteLlmModel, wav, settings.TranscribePrompt, stream: false, settings.TranscribeTemperature);
        audio["max_tokens"] = 5;
        steps.Add(await StepAsync(CheckIds.GemmaAudio, $"gemma audio {settings.LiteLlmModel}", () => llm.CompleteAsync(audio, ct)).ConfigureAwait(false));
        return steps;
    }

    /// <summary>The « relais spéculatif » probe: open the continuation route with the payload the speculative
    /// relay sends and read its first content delta.
    /// Ok when text arrives; Ok false, naming what came back instead, when the route answers with
    /// reasoning only, with nothing, or fails — the pipeline then keeps the serial order.</summary>
    private async Task<CheckStep> SpeculativeProbeAsync(CancellationToken ct)
    {
        var t0 = Stopwatch.GetTimestamp();
        try
        {
            var payload = ChatPayloads.SpeculativeContinuation(
                settings.ContinueModel, "Continue la phrase.", "Quelle est la capitale de la France ?",
                settings.ContinueReasoningEffort);
            payload["max_tokens"] = 8; // a probe, not an answer
            await using var stream = await llm.OpenStreamAsync(payload, ct, MemoryHeaders.StoreNothing).ConfigureAwait(false);
            string? text = null;
            string only = "aucun delta";
            await foreach (var chunk in stream.ReadAsync(ct).ConfigureAwait(false))
            {
                if (chunk.IsDone) break;
                if (chunk.Delta is { Length: > 0 } d) { text = d; break; }
            }
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            return text is not null
                ? new CheckStep(CheckIds.RelaySpeculative, "relais spéculatif", true, ms)
                : new CheckStep(CheckIds.RelaySpeculative, "relais spéculatif", false, ms,
                    $"le modèle n'a rien continué ({only})");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new CheckStep(CheckIds.RelaySpeculative, "relais spéculatif", false,
                Stopwatch.GetElapsedTime(t0).TotalMilliseconds, e.Message);
        }
    }

    private async Task<List<CheckStep>> SearchAndVoicesAsync(IReadOnlyList<string> voices, CancellationToken ct)
    {
        var steps = new List<CheckStep>();
        if (whisper is not null)
        {
            var silence = WavEncoder.Encode16BitMono(new float[Resampler.ModelSampleRate / 2], Resampler.ModelSampleRate);
            steps.Add(await StepAsync(CheckIds.Whisper, $"whisper {settings.WhisperModel}", () => whisper.TranscribeAsync(silence, ct)).ConfigureAwait(false));
        }
        else steps.Add(Skipped(CheckIds.Whisper, "whisper", "WHISPER_URL"));
        if (speakers is not null)
        {
            // The model file and the profile file (CPU). A failure is reported, never fatal.
            steps.Add(await StepAsync(CheckIds.SpeakerModel, "speaker model", () => Task.Run(() =>
            {
                speakers.Preload();
                if (speakers.UnavailableReason is { } reason) throw new InvalidOperationException(reason);
            }, ct)).ConfigureAwait(false));
        }
        else steps.Add(Skipped(CheckIds.SpeakerModel, "speaker model", "RECOGNIZE_SPEAKERS"));
        if (search is not null)
        {
            steps.Add(await StepAsync(CheckIds.WebSearch, $"web search {settings.WebSearchTool}", async () =>
            {
                var outcome = await search.SearchAsync("météo Montréal", ct).ConfigureAwait(false);
                // "no results" still loaded the provider; a real failure is reported.
                if (outcome.Error is { } e && e != "no results") throw new InvalidOperationException(e);
            }).ConfigureAwait(false));
        }
        else steps.Add(Skipped(CheckIds.WebSearch, "web search", "WEB_SEARCH_TOOL"));
        if (speech is not null && settings.VoiceStudioConfigured)
        {
            foreach (var voice in voices.Distinct())
                steps.Add(await StepAsync($"{CheckIds.Voice} {voice}", $"voice {voice}", () => speech.SynthesizeAsync("Bonjour.", voice, ct)).ConfigureAwait(false));
        }
        else steps.Add(Skipped(CheckIds.Voice, "voice", "LITELLM_BASE_URL"));
        return steps;
    }

    /// <summary>Checks answered without a request: the settings themselves, the model files and the control port.</summary>
    private List<CheckStep> LocalChecks()
    {
        var steps = new List<CheckStep>();
        steps.Add(settings.Errors.Count > 0
            ? new CheckStep(CheckIds.Settings, "settings", false, 0, string.Join(" ; ", settings.Errors))
            : new CheckStep(CheckIds.Settings, "settings", true, 0));

        var dir = appDirectory ?? AppContext.BaseDirectory;
        if (speakers is not null)
        {
            var model = Speakers.SpeakerRecognition.ResolvePath(settings.SpeakerModel, dir);
            steps.Add(new CheckStep($"{CheckIds.SpeakerModel} file", "speaker model file", File.Exists(model), 0,
                File.Exists(model) ? null : $"modèle introuvable ({model})"));
        }
        // The Vosk folder is usable when it holds its am\ subfolder, as loading it checks.
        if (commands?.Invoke() is { } recognizer)
        {
            var command = SpeakerRecognition.ResolvePath(settings.CommandModel, dir);
            bool ready = Directory.Exists(Path.Combine(command, "am"));
            steps.Add(new CheckStep($"{CheckIds.CommandModel} file", "command model folder", ready, 0,
                ready ? null : $@"modèle de commandes introuvable ({command}) : lance deploy\command-model\download.ps1"));
        }
        else steps.Add(Skipped($"{CheckIds.CommandModel} file", "command model folder", "VOICE_COMMANDS"));

        if (settings.ControlMcpEnabled)
        {
            bool listening = controlPortListening?.Invoke() ?? true;
            steps.Add(new CheckStep(CheckIds.ControlPort, $"control port {settings.ControlMcpPort}", listening, 0,
                listening ? null : $"port {settings.ControlMcpPort} occupé ou injoignable"));
        }
        else steps.Add(Skipped(CheckIds.ControlPort, "control port", "CONTROL_MCP_ENABLED"));

        return steps;
    }

    private static CheckStep Skipped(string id, string name, string setting) =>
        new(id, name, false, 0, SkippedBecause: setting);

    private static async Task<CheckStep> StepAsync(string id, string name, Func<Task> action)
    {
        var t0 = Stopwatch.GetTimestamp();
        try
        {
            await action().ConfigureAwait(false);
            return new CheckStep(id, name, true, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new CheckStep(id, name, false, Stopwatch.GetElapsedTime(t0).TotalMilliseconds, e.Message);
        }
    }
}
