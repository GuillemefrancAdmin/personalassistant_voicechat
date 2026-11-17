using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Gemma4Transcribe.Core.Configuration;
using Gemma4Transcribe.Core.Text;

namespace Gemma4Transcribe.Core.Llm;

public enum PipelineMode { Transcribe, Answer }

/// <summary>One recording to transcribe or answer.</summary>
/// <param name="Wav">16 kHz mono 16-bit WAV.</param>
/// <param name="Expressive">Ask for sound tags (answer mode only).</param>
/// <param name="Relay">Gemma writes the opening, CONTINUE_MODEL the rest (answer mode only).</param>
/// <param name="AudioMs">Recording duration.</param>
/// <param name="ConvertMs">Time spent resampling/encoding the recording.</param>
public sealed record AnswerRequest(
    byte[] Wav, PipelineMode Mode, bool Expressive = false, bool Relay = false, double AudioMs = 0, double ConvertMs = 0);

public abstract record PipelineEvent;
/// <summary>The transcribed question (answer mode), sent once.</summary>
public sealed record QuestionReady(string Text) : PipelineEvent;
/// <summary>A chunk of transcript/answer text, already on one line.</summary>
public sealed record TextDelta(string Text) : PipelineEvent;
/// <summary>Timing and token stats, sent once at the end.</summary>
public sealed record Completed(AnswerStats Stats) : PipelineEvent;

/// <summary>Per-request stats (milliseconds and token counts). Same meaning as the former SSE "stats" event.</summary>
public sealed class AnswerStats
{
    public PipelineMode Mode { get; set; }
    public bool Expressive { get; set; }
    public double AudioMs { get; set; }
    public double ConvertMs { get; set; }
    public double? QuestionMs { get; set; }
    public int? QuestionTokens { get; set; }
    /// <summary>"text" or "audio" (answer mode).</summary>
    public string? AnswerFrom { get; set; }
    public bool Relay { get; set; }
    public int? OpenerChars { get; set; }
    public bool? OpenerCut { get; set; }
    public bool? Continued { get; set; }
    public double? ContinueFirstTokenMs { get; set; }
    public double? ContinueMs { get; set; }
    public double? FirstTokenMs { get; set; }
    public double? GenerateMs { get; set; }
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public double? TokensPerS { get; set; }
    public double ServerMs { get; set; }
}

/// <summary>Transcribes a recording or answers the spoken question, streaming
/// events. Port of the former <c>/transcribe</c> endpoint, in-process.</summary>
public sealed class AnswerPipeline(LiteLlmClient client, AppSettings settings, TimeProvider? timeProvider = null)
{
    private TimeProvider Time { get; } = timeProvider ?? TimeProvider.System;

    private double MsSince(long start) => Math.Round(Time.GetElapsedTime(start).TotalMilliseconds, 1);

    private double MsBetween(long start, long end) => Math.Round(Time.GetElapsedTime(start, end).TotalMilliseconds, 1);

    public async IAsyncEnumerable<PipelineEvent> RunAsync(
        AnswerRequest req, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var tRequest = Time.GetTimestamp();
        var answerMode = req.Mode == PipelineMode.Answer;
        var expressive = req.Expressive && answerMode;
        var prompt = answerMode ? settings.AnswerPrompt : settings.TranscribePrompt;
        if (expressive) prompt = $"{prompt} {settings.ExpressivePrompt}";
        var stats = new AnswerStats
        {
            Mode = req.Mode,
            Expressive = expressive,
            AudioMs = req.AudioMs,
            ConvertMs = req.ConvertMs,
        };
        var wavB64 = Convert.ToBase64String(req.Wav);
        using var questionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // In answer mode, transcribe the question so the UI can show "question +
        // answer". With ANSWER_FROM_TEXT the answer is generated from that
        // transcription; otherwise both run in parallel from the audio and the
        // question is sent between answer tokens as soon as it is ready.
        Task<CompletionResult>? questionTask = null;
        var question = "";
        if (answerMode)
        {
            questionTask = client.CompleteAsync(
                ChatPayloads.Audio(settings.LiteLlmModel, wavB64, settings.TranscribePrompt, stream: false,
                    settings.TranscribeTemperature), questionCts.Token);
        }
        if (answerMode && settings.AnswerFromText)
        {
            question = await AwaitQuestionAsync(questionTask!, stats).ConfigureAwait(false) ?? "";
            ct.ThrowIfCancellationRequested();
            questionTask = null;
        }

        var relay = req.Relay && question.Length > 0 && settings.RelayAvailable;
        stats.Relay = relay;
        JsonObject payload;
        if (question.Length > 0)
        {
            var baseSystem = relay ? settings.OpenerPrompt : settings.AnswerTextPrompt;
            var system = expressive ? $"{baseSystem} {settings.ExpressivePrompt}" : baseSystem;
            payload = ChatPayloads.Text(settings.LiteLlmModel, system, question, stream: true,
                relay ? ChatPayloads.OpenerMaxTokens : ChatPayloads.TextMaxTokens);
            stats.AnswerFrom = "text";
        }
        else
        {
            // Transcrire mode is a transcription; answering from the audio is not.
            payload = ChatPayloads.Audio(settings.LiteLlmModel, wavB64, prompt, stream: true,
                answerMode ? null : settings.TranscribeTemperature);
            if (answerMode) stats.AnswerFrom = "audio";
        }
        ChatPayloads.WithUsage(payload);

        var tSend = Time.GetTimestamp();
        ChatStream upstream;
        try
        {
            upstream = await client.OpenStreamAsync(payload, ct).ConfigureAwait(false);
        }
        catch
        {
            await questionCts.CancelAsync().ConfigureAwait(false);
            throw;
        }

        long? tFirst = null, tLast = null;
        TokenUsage usage = new(null, null);
        var answer = ""; // Gemma's text sent so far
        var cut = false;
        if (question.Length > 0) yield return new QuestionReady(TextNormalizer.OneLine(question));
        var questionSent = questionTask is null;
        try
        {
            await foreach (var chunk in upstream.ReadAsync(ct).ConfigureAwait(false))
            {
                // Send the question as soon as it is ready, between answer tokens.
                if (!questionSent && questionTask!.IsCompleted)
                {
                    questionSent = true;
                    if (await AwaitQuestionAsync(questionTask, stats).ConfigureAwait(false) is { Length: > 0 } q)
                        yield return new QuestionReady(TextNormalizer.OneLine(q));
                }
                if (chunk.IsDone) break;
                usage = chunk.Usage ?? usage;
                var delta = chunk.Delta;
                if (string.IsNullOrEmpty(delta)) continue;
                tLast = Time.GetTimestamp();
                tFirst ??= tLast;
                if (relay && RelayCutter.FindCut(answer, answer + delta, settings.RelayMaxWords) is { } end)
                {
                    delta = (answer + delta)[answer.Length..end];
                    cut = true;
                }
                answer += delta;
                if (delta.Length > 0) yield return new TextDelta(TextNormalizer.OneLine(delta));
                if (cut) break;
            }
            if (!questionSent)
            {
                questionSent = true;
                if (await AwaitQuestionAsync(questionTask!, stats).ConfigureAwait(false) is { Length: > 0 } q)
                    yield return new QuestionReady(TextNormalizer.OneLine(q));
            }
        }
        finally
        {
            if (questionTask is { IsCompleted: false }) await questionCts.CancelAsync().ConfigureAwait(false);
            await upstream.DisposeAsync().ConfigureAwait(false);
        }

        if (relay && answer.Trim().Length > 0)
        {
            stats.OpenerChars = answer.Length;
            stats.OpenerCut = cut;
            var filter = new ContinuationFilter();
            await foreach (var delta in ContinuationAsync(question, answer, expressive, stats, ct).ConfigureAwait(false))
            {
                var output = filter.Push(delta);
                if (output.Length > 0) yield return new TextDelta(TextNormalizer.OneLine(output));
            }
            var tail = filter.Flush();
            if (tail.Length > 0) yield return new TextDelta(TextNormalizer.OneLine(tail));
            stats.Continued = filter.Continued;
        }

        stats.PromptTokens = usage.PromptTokens;
        stats.CompletionTokens = usage.CompletionTokens;
        if (tFirst is { } first && tLast is { } last)
        {
            stats.FirstTokenMs = MsBetween(tSend, first);
            stats.GenerateMs = MsBetween(tSend, last);
            var decodeS = Time.GetElapsedTime(first, last).TotalSeconds;
            if (usage.CompletionTokens is int tokens && tokens > 1 && decodeS > 0)
                stats.TokensPerS = Math.Round((tokens - 1) / decodeS, 1);
        }
        stats.ServerMs = Math.Round(req.ConvertMs + MsSince(tRequest), 1);
        yield return new Completed(stats);
    }

    /// <summary>Awaits the question transcription; null (logged) when it failed.</summary>
    private static async Task<string?> AwaitQuestionAsync(Task<CompletionResult> task, AnswerStats stats)
    {
        try
        {
            var r = await task.ConfigureAwait(false);
            stats.QuestionMs = r.ElapsedMs;
            stats.QuestionTokens = r.Usage.CompletionTokens;
            return r.Text;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Trace.WriteLine($"[question transcription failed] {e.Message}");
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Streams CONTINUE_MODEL's continuation of the spoken opener (raw deltas).
    /// Failures end the continuation quietly: the answer stays with the opener.</summary>
    private async IAsyncEnumerable<string> ContinuationAsync(
        string question, string opener, bool expressive, AnswerStats stats, [EnumeratorCancellation] CancellationToken ct)
    {
        var system = expressive ? $"{settings.AnswerTextPrompt} {settings.ExpressivePrompt}" : settings.AnswerTextPrompt;
        var payload = ChatPayloads.Continuation(
            settings.ContinueModel, $"{system} {settings.ContinuePrompt}", question, opener, settings.ContinueReasoningEffort);
        var t0 = Time.GetTimestamp();
        var stream = await TryOpenAsync(payload, ct).ConfigureAwait(false);
        if (stream is null) yield break;
        await using (stream.ConfigureAwait(false))
        {
            var e = stream.ReadAsync(ct).GetAsyncEnumerator(ct);
            try
            {
                while (await TryMoveNextAsync(e, ct).ConfigureAwait(false))
                {
                    if (e.Current.IsDone) break;
                    var delta = e.Current.Delta;
                    if (string.IsNullOrEmpty(delta)) continue;
                    if (delta.Replace("*", "").Replace("#", "").Length > 0)
                        stats.ContinueFirstTokenMs ??= MsSince(t0);
                    yield return delta;
                }
            }
            finally
            {
                await e.DisposeAsync().ConfigureAwait(false);
            }
        }
        stats.ContinueMs = MsSince(t0);
    }

    private async Task<ChatStream?> TryOpenAsync(JsonObject payload, CancellationToken ct)
    {
        try
        {
            return await client.OpenStreamAsync(payload, ct).ConfigureAwait(false);
        }
        catch (ModelException e)
        {
            Trace.WriteLine($"[continuation] {e.Message}");
            return null;
        }
    }

    private static async Task<bool> TryMoveNextAsync(IAsyncEnumerator<SseChunk> e, CancellationToken ct)
    {
        try
        {
            return await e.MoveNextAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !ct.IsCancellationRequested)
        {
            Trace.WriteLine($"[continuation] {ex.Message}");
            return false;
        }
    }
}
