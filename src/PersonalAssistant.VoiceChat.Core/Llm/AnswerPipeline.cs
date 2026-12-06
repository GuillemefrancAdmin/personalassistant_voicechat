using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using PersonalAssistant.VoiceChat.Core.Browsing;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Stt;
using PersonalAssistant.VoiceChat.Core.Text;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Llm;

public enum PipelineMode { Transcribe, Answer }

/// <summary>The engines that turn a recording into text (option « Transcription »).</summary>
public static class Transcribers
{
    public const string Gemma = "gemma";
    public const string Whisper = "whisper";

    public static bool IsKnown(string? id) => id is Gemma or Whisper;
}

/// <summary>One recording to transcribe or answer.</summary>
/// <param name="Wav">16 kHz mono 16-bit WAV.</param>
/// <param name="Expressive">Ask for sound tags (answer mode only).</param>
/// <param name="Relay">Gemma writes the opening, CONTINUE_MODEL the rest (answer mode only).</param>
/// <param name="AudioMs">Recording duration.</param>
/// <param name="ConvertMs">Time spent resampling/encoding the recording.</param>
/// <param name="WebSearch">The "Recherche web" option (used with relay only).</param>
/// <param name="Pending">The search proposed by the previous answer, taken once: this
/// recording is then read as the user's reply to it.</param>
/// <param name="RecognizeSpeakers">The "Reconnaître les voix" option (answer mode only).</param>
/// <param name="PreviousSpeakerId">Speaker of the previous completed answer; a known speaker is greeted
/// by name only when they differ from it (null at the start of a session or conversation).</param>
/// <param name="CiteMemory">« Citer la mémoire »: answer streams ask the proxy to tag the long-term memories
/// it gives the model, and the model to cite them (answer mode only).</param>
/// <param name="Whisper">« Transcription : Whisper »: Whisper writes the transcript (Transcrire) or the question
/// (Répondre) instead of Gemma; ignored when no Whisper server is configured.</param>
/// <param name="Transcript">A transcription of <see cref="Wav"/> already started with
/// <see cref="AnswerPipeline.TranscribeQuestionAsync"/> (a barge-in checked for echo, an early transcript of a
/// hands-free pause): the question is read from it instead of transcribing again.</param>
/// <param name="SettingsFor">The settings of a recognised voice (its id): when the speaker is known, this answer uses that
/// person's expressions, relay, web search, page reading, automatic search and memory citation instead of the request's.
/// Null, or null for a voice, keeps the request's values.</param>
/// <param name="Person">Who the assistant is for the active profile and what is known of them (see <see cref="Persona"/>): used
/// when the speaker is not recognised in this recording (a text question, a short « oui »). Null: the computer's identity.</param>
/// <param name="PersonaFor">The <see cref="Persona"/> of a recognised voice (its id), including the active profile's: when the
/// speaker is known, this answer's prompts use it. Null, or null for a voice, keeps <paramref name="Person"/>.</param>
/// <param name="SpokenWelcome">The app says its own welcome (« Content de te revoir, … ! ») to a recognised person who is not
/// <paramref name="WelcomedSpeakerId"/>: the prompts then give the name as context only, so it is not said twice.</param>
/// <param name="WelcomedSpeakerId">The person welcomed last (null: nobody yet).</param>
/// <param name="Preceding">A relance the assistant said on its own (« Alors, ton imprimante ? »): the models get it as the
/// assistant's previous turn, so the user's short reply makes sense, and the memory proxy gets it as context.</param>
/// <param name="LastAnswer">The assistant's last answer (when it is recent): its last sentence goes to the memory proxy
/// as context, even when the conversation option is off. <see cref="Preceding"/> wins.</param>
/// <param name="Notebooks">« Carnets NotebookLM »: Gemma decides whether the question is about one of the user's notebooks
/// (relay only).</param>
/// <param name="PendingNotebook">A question about the notebooks waiting for the user to say which notebook, taken once.</param>
/// <param name="Emotion">« Émotion de la voix » is on and the answer is read aloud: the conversation's emotion so far. The model is asked to
/// choose it at the start of its answer (<see cref="EmotionChosen"/>). Null: no emotion is asked.</param>
/// <param name="StoreNothing">The exchange leaves no memory (<c>X-Mem0-Readonly</c>): a scheduled task's instruction is not something the person said.</param>
public sealed record AnswerRequest(
    byte[] Wav, PipelineMode Mode, bool Expressive = false, bool Relay = false, double AudioMs = 0, double ConvertMs = 0,
    bool WebSearch = false, PendingSearch? Pending = null, IReadOnlyList<ConversationTurn>? History = null,
    bool RecognizeSpeakers = false, string? PreviousSpeakerId = null, string? QuestionText = null,
    bool CiteMemory = false, bool BrowsePages = false, bool AutoSearch = false, bool WebView = false,
    bool Whisper = false, Task<CompletionResult>? Transcript = null, Func<string, PersonalSettings?>? SettingsFor = null,
    bool SpokenWelcome = false, string? WelcomedSpeakerId = null, string? Preceding = null, string? LastAnswer = null,
    Persona? Person = null, Func<string, Persona?>? PersonaFor = null, bool Notebooks = false, PendingNotebook? PendingNotebook = null,
    bool StoreNothing = false, EmotionContext? Emotion = null);

public abstract record PipelineEvent;
/// <summary>The transcribed question (answer mode), sent once.</summary>
public sealed record QuestionReady(string Text) : PipelineEvent;
/// <summary>A chunk of transcript/answer text, already on one line.</summary>
public sealed record TextDelta(string Text) : PipelineEvent;
/// <summary>Gemma asks the user to confirm this search; the answer ends after the opener.
/// Keep <see cref="Pending"/> and pass it with the next recording.</summary>
public sealed record SearchProposed(PendingSearch Pending) : PipelineEvent;
/// <summary>A confirmed search starts (shown on the answer, never spoken).</summary>
public sealed record SearchStarted(string Query) : PipelineEvent;
/// <summary>Who spoke, when recognition ran: sent right after <see cref="QuestionReady"/> (before it when the
/// answer is made from the audio, where the question comes later). Keep the id for the next recording.</summary>
public sealed record SpeakerIdentified(SpeakerResult Result) : PipelineEvent;
/// <summary>The long-term memories the proxy gave the model for an answer stream, sent when that stream opens
/// (the opener's and the continuation's carry the same tags: merge them by tag).</summary>
public sealed record MemoriesUsed(IReadOnlyList<UsedMemory> Memories) : PipelineEvent;
/// <summary>A web page was read for the answer (« Lire les pages web »): shown, never spoken.</summary>
public sealed record PageVisited(string Title, Uri Url, Uri? Requested = null) : PipelineEvent;
/// <summary>A web page could not be read (timeout, blocked address, download, error).</summary>
public sealed record PageSkipped(Uri Url, string Reason) : PipelineEvent;
/// <summary>A page starts loading (only when the web view is on).</summary>
public sealed record PageLoading(Uri Url) : PipelineEvent;
/// <summary>A live picture of a page being read (only when the web view is on).</summary>
public sealed record PageFrameReady(Uri Url, byte[] Jpeg) : PipelineEvent;
/// <summary>A notebook is asked (shown on the answer as « 📓 Carnet : … », never spoken).</summary>
public sealed record NotebookStarted(string Notebook, string? NotebookId, string Question) : PipelineEvent;
/// <summary>A wait line was said while the notebook had not answered.</summary>
public sealed record NotebookWaiting(string Text) : PipelineEvent;
/// <summary>The sources the notebook's answer cites, in citation order (shown, never spoken).</summary>
public sealed record NotebookSourcesCited(IReadOnlyList<NotebookSource> Sources) : PipelineEvent;
/// <summary>The question is about the notebooks but none fits: the assistant asked which one. Keep <see cref="Pending"/>
/// and pass it with the next question.</summary>
public sealed record NotebookAskedWhich(IReadOnlyList<string> Titles, PendingNotebook Pending) : PipelineEvent;
/// <summary>The named notebook does not exist: the assistant said so and named the notebooks. Keep <see cref="Pending"/>.</summary>
public sealed record NotebookNotFound(IReadOnlyList<string> Titles, PendingNotebook Pending) : PipelineEvent;
/// <summary>The notebook did not answer: <c>timeout</c> or <c>error</c> (a stop ends the answer without this event).</summary>
public sealed record NotebookFailed(string Reason) : PipelineEvent;
/// <summary>The proxy created this notebook while answering (shown as « 📓 Carnet créé : … », never spoken).
/// <see cref="Address"/> is its NotebookLM page, checked.</summary>
public sealed record NotebookCreated(string Id, string Title, string? Address) : PipelineEvent;
/// <summary>The emotion this answer is spoken with (the model's marker, else the conversation's), sent once right before its first text:
/// the voice and the speed are chosen from it. Never sent without « Émotion de la voix ».</summary>
public sealed record EmotionChosen(string Emotion) : PipelineEvent;
/// <summary>Timing and token stats, sent once at the end.</summary>
public sealed record Completed(AnswerStats Stats) : PipelineEvent;

/// <summary>Per-request stats (milliseconds and token counts). Same meaning as the former SSE "stats" event.</summary>
public sealed class AnswerStats
{
    public PipelineMode Mode { get; set; }
    public bool Expressive { get; set; }
    /// <summary>The emotion this answer was spoken with (a <see cref="ConversationEmotion"/> id), or null without « Émotion de la voix ».</summary>
    public string? Emotion { get; set; }
    public double AudioMs { get; set; }
    public double ConvertMs { get; set; }
    public double? QuestionMs { get; set; }
    public int? QuestionTokens { get; set; }
    /// <summary>"text" or "audio" (answer mode).</summary>
    public string? AnswerFrom { get; set; }
    public bool Relay { get; set; }
    public int? OpenerChars { get; set; }
    public bool? OpenerCut { get; set; }
    /// <summary>Gemma's opener and why it was replaced (OpenerGuard: « Le Louvre, je vois ! (je vois) »); null when kept.</summary>
    public string? OpenerReplaced { get; set; }
    public bool? Continued { get; set; }
    /// <summary>Chinese, Japanese or Korean characters removed from the continuation (« 探讨 »); null when none.</summary>
    public string? ForeignDropped { get; set; }
    public double? ContinueFirstTokenMs { get; set; }
    public double? ContinueMs { get; set; }
    /// <summary>When the continuation request opened, measured from the start of the answer (speculative
    /// continuation: it opens with the question, before Gemma's opener ends); null when it was not speculative.</summary>
    public double? ContinueOpenMs { get; set; }
    /// <summary>Équilibré kept the serial order because the relay model starts fast (<c>RELAY_FAST_MS</c>).</summary>
    public bool? SpeculationSkipped { get; set; }
    public double? FirstTokenMs { get; set; }
    public double? GenerateMs { get; set; }
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public double? TokensPerS { get; set; }
    public double ServerMs { get; set; }
    /// <summary>Who wrote the transcript or the question: "gemma" or "whisper"; null for a question given as text.</summary>
    public string? Transcriber { get; set; }

    /// <summary>Web search offered for this answer (relay + WEB_SEARCH_TOOL + option).</summary>
    public bool WebSearch { get; set; }
    /// <summary>Time of Gemma's search decision and/or reply classification.</summary>
    public double? SearchDecisionMs { get; set; }
    /// <summary>Search proposed to the user, waiting for « oui » / « non ».</summary>
    public string? SearchPending { get; set; }
    /// <summary>The search ran at once because « Recherche automatique » is on (no confirmation asked).</summary>
    public bool? SearchAuto { get; set; }
    /// <summary>"oui", "non" or "autre": how the reply to a proposed search was understood.</summary>
    public string? ConfirmReply { get; set; }
    public List<string>? SearchQueries { get; set; }
    /// <summary>Results kept, per query.</summary>
    public List<int>? SearchResults { get; set; }
    public double? SearchMs { get; set; }
    public string? WebSearchError { get; set; }

    /// <summary>Speaker recognition outcome; null when it didn't run (option off, no profile, Transcrire mode).
    /// <c>Error</c> is "timeout" when it was not ready in time.</summary>
    public SpeakerResult? Speaker { get; set; }

    /// <summary>The voice profile id the long-term memory was asked for (<c>X-Mem0-Speaker</c>); null for the guest.</summary>
    public string? MemorySpeaker { get; set; }

    /// <summary>« Lire les pages web »: pages read, time spent browsing, link choices asked, and why browsing could
    /// not run; null when no browsing was attempted.</summary>
    public int? BrowsePages { get; set; }
    public double? BrowseMs { get; set; }
    public int? BrowseChoices { get; set; }
    public string? BrowseError { get; set; }
    /// <summary>The site the user named (opened without confirmation).</summary>
    public string? BrowseSite { get; set; }

    /// <summary>Notebook answers offered for this answer (relay + option + notebooks known).</summary>
    public bool Notebooks { get; set; }
    /// <summary>Time of Gemma's notebook decision.</summary>
    public double? NotebookDecisionMs { get; set; }
    /// <summary>The question asked to create a notebook: no notebook decision, the usual answer.</summary>
    public bool NotebookCreateRequest { get; set; }
    /// <summary>The notebook asked, and the standalone question sent to it.</summary>
    public string? Notebook { get; set; }
    public string? NotebookQuestion { get; set; }
    /// <summary>How long the notebook took to answer.</summary>
    public double? NotebookMs { get; set; }
    /// <summary>Sources the notebook's answer cites.</summary>
    public int? NotebookSources { get; set; }
    /// <summary><c>timeout</c>, <c>not_found</c>, <c>error: …</c> or the decision's failure.</summary>
    public string? NotebookError { get; set; }
}

/// <summary>Transcribes a recording or answers the spoken question, streaming
/// events. Port of the former <c>/transcribe</c> endpoint, in-process.</summary>
public sealed class AnswerPipeline(
    LiteLlmClient client, AppSettings settings, TimeProvider? timeProvider = null, WebSearchClient? searchClient = null,
    SpeakerIdentifier? speakers = null, IPageBrowser? pageBrowser = null, ILinkChooser? linkChooser = null,
    ISpeechToText? whisper = null, string reactivity = Reactif.Equilibre,
    NotebookClient? notebookClient = null, NotebookCatalog? notebookCatalog = null,
    TimeSpan? speakerGrace = null)
{
    /// <summary>How long browsing runs before <c>BROWSE_WAIT_TEXT</c> is said.</summary>
    public static readonly TimeSpan BrowseWaitAfter = TimeSpan.FromSeconds(3);

    /// <summary>« Réactivité » (<see cref="Reactif"/>): read once at the start of each answer, so changing it
    /// mid-answer applies from the next one.</summary>
    public string Reactivity { get; set; } = reactivity;

    /// <summary>Whether the continuation route accepts a partial assistant turn (the « relais spéculatif »
    /// check). False keeps the serial order of Qualité whatever the Réactivité.</summary>
    public bool SpeculativeSupported { get; set; } = true;

    /// <summary>How many recent openers the opener is told not to repeat.</summary>
    public const int RecentOpenerCount = 3;

    private readonly Queue<string> _recentOpeners = new();
    private readonly Lock _recentOpenersLock = new();

    /// <summary>The last openers Gemma said (at most <see cref="RecentOpenerCount"/>, oldest first), for the next opener
    /// to vary its wording: without it the small model starts nearly every answer with « …, bonne question. ».</summary>
    public IReadOnlyList<string> RecentOpeners
    {
        get { lock (_recentOpenersLock) return [.. _recentOpeners]; }
    }

    private void RememberOpener(string opener)
    {
        opener = opener.Trim();
        if (opener.Length == 0) return;
        lock (_recentOpenersLock)
        {
            _recentOpeners.Enqueue(opener.Length > 160 ? opener[..160] : opener);
            while (_recentOpeners.Count > RecentOpenerCount) _recentOpeners.Dequeue();
        }
    }

    /// <summary>How many recent relay answers <see cref="RelayStartMs"/> is the median of.</summary>
    public const int RelayStartSamples = 3;

    private readonly Queue<double> _relayStarts = new();
    private readonly Lock _relayStartsLock = new();

    /// <summary>The relay model's time to first token (ms, from opening its request) over the last
    /// <see cref="RelayStartSamples"/> answers continued by <c>CONTINUE_MODEL</c> (median); null before the first.</summary>
    public double? RelayStartMs
    {
        get
        {
            lock (_relayStartsLock)
            {
                if (_relayStarts.Count == 0) return null;
                var sorted = _relayStarts.Order().ToArray();
                return sorted.Length % 2 == 1
                    ? sorted[sorted.Length / 2]
                    : Math.Round((sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2, 1);
            }
        }
    }

    /// <summary>The relay model starts within <c>RELAY_FAST_MS</c>: waiting for the opener costs less than the
    /// speculation's repeated introductions, so Équilibré keeps the serial order.</summary>
    public bool RelayIsFast => settings.RelayFastMs > 0 && RelayStartMs is { } ms && ms <= settings.RelayFastMs;

    /// <summary>Whether the next relay answer opens its continuation early: Rapide always (when the route
    /// supports it), Équilibré unless the relay model starts fast (<see cref="RelayIsFast"/>), Qualité never.</summary>
    public bool WillSpeculate => SpeculativeSupported && Reactivity switch
    {
        Reactif.Rapide => true,
        Reactif.Qualite => false,
        _ => !RelayIsFast,
    };

    private void RecordRelayStart(double ms)
    {
        lock (_relayStartsLock)
        {
            _relayStarts.Enqueue(ms);
            while (_relayStarts.Count > RelayStartSamples) _relayStarts.Dequeue();
        }
    }

    private readonly ILinkChooser _chooser = linkChooser ?? new ModelLinkChooser(client, settings);

    /// <summary>How long a proposed search waits for the user's reply.</summary>
    public static readonly TimeSpan PendingSearchTtl = TimeSpan.FromMinutes(5);

    /// <summary>How long the answer waits for the speaker's identification once the question is transcribed.</summary>
    public static readonly TimeSpan SpeakerGrace = TimeSpan.FromMilliseconds(50);

    /// <summary>The grace this pipeline actually gives the identification: <see cref="SpeakerGrace"/> unless the caller
    /// replaces it. The race is against a wall clock, so a test that needs the identification to finish gives it room
    /// instead of betting on the machine being fast; the one that studies the timeout keeps the production value.</summary>
    private readonly TimeSpan _speakerGrace = speakerGrace ?? SpeakerGrace;

    private static readonly TimeSpan GemmaLineTimeout = TimeSpan.FromSeconds(20);

    /// <summary>How long the answer's finally waits for a still-running opener read to settle before it
    /// disposes the reader anyway (a transport that ignores cancellation would otherwise stop the answer).</summary>
    public static readonly TimeSpan DrainTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>Reasoning held back (characters) after which the continuation stops being read.</summary>
    public const int MaxThinkingChars = 4000;

    /// <summary>Memories reported by a continuation stream, handed to the main loop, and the Mem0 headers answer
    /// streams send (null for audio: the proxy gives no memories to audio).</summary>
    private sealed class MemorySink(bool textAnswer, bool cite, string? context = null, bool profile = false, string? speakerId = null, bool storeNothing = false)
    {
        public IReadOnlyDictionary<string, string>? HeadersFor(string question) =>
            textAnswer && question.Trim().Length > 0 ? MemoryHeaders.ForAnswer(question, cite, context, profile, speakerId, storeNothing) : null;
        public IReadOnlyList<UsedMemory>? Pending { get; set; }

        public MemoriesUsed? Take()
        {
            var m = Pending;
            Pending = null;
            return m is { Count: > 0 } ? new MemoriesUsed(m) : null;
        }

        // Notebooks the proxy reported as created by any of the answer's streams, each once (by id).
        private readonly List<CreatedNotebook> _created = [];
        private readonly HashSet<string> _createdIds = [];

        public void AddCreated(IEnumerable<CreatedNotebook>? created)
        {
            if (created is null) return;
            lock (_created)
                foreach (var n in created)
                    if (_createdIds.Add(n.Id)) _created.Add(n);
        }

        public IReadOnlyList<CreatedNotebook> TakeCreated()
        {
            lock (_created)
            {
                if (_created.Count == 0) return [];
                var taken = _created.ToList();
                _created.Clear();
                return taken;
            }
        }
    }

    private TimeProvider Time { get; } = timeProvider ?? TimeProvider.System;

    /// <summary>The speculative continuation (design D1): opened when the question is ready, read only once
    /// Gemma's opener is final. The payload carries an empty partial assistant turn so the model starts from
    /// the question alone; the real opener is prepended client-side and ContinuationFilter drops any overlap.
    /// Dropping one cancels its request through a token of its own and closes the stream: never read after
    /// that, because disposing mid-body makes later reads throw.</summary>
    private sealed class Speculation(ChatStream stream, long openedAt, CancellationToken answerToken) : IAsyncDisposable
    {
        public ChatStream Stream { get; } = stream;
        public long OpenedAt { get; } = openedAt;

        /// <summary>The speculation's deltas: the live stream (the route kept generating while the opener
        /// ran). Ends at [DONE], on cancel, or on a failure.</summary>
        public async IAsyncEnumerable<string> DeltasAsync(Action<IReadOnlyList<CreatedNotebook>> created, [EnumeratorCancellation] CancellationToken ct)
        {
            await using var e = Stream.ReadAsync(ct).GetAsyncEnumerator();
            while (await TryMoveNextAsync(e, ct).ConfigureAwait(false))
            {
                if (e.Current.Created is { } c) created(c);
                if (e.Current.IsDone) yield break;
                if (e.Current.Delta is { Length: > 0 } d) yield return d;
            }
        }

        /// <summary>Drops the speculation without producing answer text. Cancelling its request closes the
        /// response, which is what releases the connection (the same way the serial path's using does it);
        /// nothing is ever read after that.</summary>
        public async Task DiscardAsync()
        {
            if (_spent) return;
            _spent = true;
            await _cancel.CancelAsync().ConfigureAwait(false); // closes the response on any transport
            await Stream.DisposeAsync().ConfigureAwait(false);
        }

        private bool _spent;

        /// <summary>MoveNext that treats any failed read as the end of the stream (the speculation never
        /// fails the answer).</summary>
        private static async Task<bool> TryMoveNextAsync(IAsyncEnumerator<SseChunk> e, CancellationToken ct)
        {
            try
            {
                return await e.MoveNextAsync().ConfigureAwait(false);
            }
            catch (Exception x) when (x is OperationCanceledException or ModelException or IOException or ObjectDisposedException)
            {
                return false; // cancelled or failed: keep what arrived, the rest is lost with the stream
            }
        }

        /// <summary>Cancels the speculation's own request when the speculation is dropped.</summary>
        private readonly CancellationTokenSource _cancel = CancellationTokenSource.CreateLinkedTokenSource(answerToken);

        public async ValueTask DisposeAsync()
        {
            if (!_spent) await DiscardAsync().ConfigureAwait(false); // cancel and drain, never leave a read pending
            _cancel.Dispose();
        }
    }

    /// <summary>How a continuation is written: with « Expressions » (sound tags), and in the conversation's tone (null: no emotion).</summary>
    private readonly record struct Style(bool Expressive, string? Tone);

    private double MsSince(long start) => Math.Round(Time.GetElapsedTime(start).TotalMilliseconds, 1);

    private double MsBetween(long start, long end) => Math.Round(Time.GetElapsedTime(start, end).TotalMilliseconds, 1);

    /// <summary>What the emotion layer needs to know from the run: whether the emotion applies to this answer (the recognised person's
    /// own option can switch it off) and, once chosen, the emotion.</summary>
    private sealed class EmotionState { public EmotionContext? Context; }

    /// <summary>Runs the answer. With « Émotion de la voix », the first text of the answer is read for the model's emotion marker, which is
    /// taken off before anything is shown or spoken, and <see cref="EmotionChosen"/> is sent before the first text.</summary>
    public async IAsyncEnumerable<PipelineEvent> RunAsync(
        AnswerRequest req, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var state = new EmotionState { Context = req.Emotion };
        var reader = req.Emotion is { } start ? new EmotionStream(start.Current) : null;
        var sent = false;
        await foreach (var e in RunCoreAsync(req, state, ct).ConfigureAwait(false))
        {
            if (reader is null || state.Context is null || e is not (TextDelta or Completed))
            {
                yield return e;
                continue;
            }
            if (e is TextDelta delta)
            {
                var text = reader.Feed(delta.Text);
                if (!reader.Decided) continue;
                if (!sent) { sent = true; yield return new EmotionChosen(reader.Emotion); }
                if (text.Length > 0) yield return new TextDelta(text);
                continue;
            }
            // The end: a held start that never became a marker is text after all.
            var rest = reader.Flush();
            if (rest.Length > 0 || (!sent && reader.Decided))
            {
                if (!sent) { sent = true; yield return new EmotionChosen(reader.Emotion); }
                if (rest.Length > 0) yield return new TextDelta(rest);
            }
            if (e is Completed done && sent) done.Stats.Emotion = reader.Emotion;
            yield return e;
        }
    }

    private async IAsyncEnumerable<PipelineEvent> RunCoreAsync(
        AnswerRequest req, EmotionState emotionState, [EnumeratorCancellation] CancellationToken ct)
    {
        var tRequest = Time.GetTimestamp();
        var speculates = WillSpeculate;
        var fastRelaySerial = Reactivity == Reactif.Equilibre && SpeculativeSupported && !speculates;
        // « Réactivité » Rapide: the continuation goes to the fast route when one is configured, and to
        // CONTINUE_MODEL when that route fails to open. The search continuation always uses CONTINUE_MODEL.
        var fastModel = Reactivity == Reactif.Rapide && settings.ContinueModelFast.Length > 0 ? settings.ContinueModelFast : null;
        var answerMode = req.Mode == PipelineMode.Answer;
        var expressive = req.Expressive && answerMode;
        // « Émotion de la voix »: the answer prompts ask for a tone marker, the continuation prompts only for the tone's wording.
        var emotion = answerMode ? req.Emotion : null;
        emotionState.Context = emotion;
        string Tone(string system) => emotion is null ? system : $"{system} {ConversationEmotion.Instruction(settings.EmotionPrompt, emotion)}";
        string? ContinueTone() => emotion is null ? null : ConversationEmotion.ContinuationInstruction(DefaultPrompts.EmotionContinue, emotion);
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
        // Conversation mode: the latest earlier turns that fit, sent with every answer request.
        IReadOnlyList<ConversationTurn> history = answerMode ? Conversation.Window(req.History ?? [], settings.ConversationMaxChars) : [];
        // What the assistant had just said, for the memory proxy: a relance, else its last answer's last sentence.
        var memoryContext = answerMode
            ? (string.IsNullOrWhiteSpace(req.Preceding) ? MemoryHeaders.LastSentence(req.LastAnswer ?? history.LastOrDefault()?.Assistant) : MemoryHeaders.LastSentence(req.Preceding))
            : null;
        // A relance has no user message before it: a « (silence) » turn keeps the roles alternating, as chat templates need.
        if (answerMode && !string.IsNullOrWhiteSpace(req.Preceding))
            history = [.. history, new ConversationTurn(Conversation.SilenceMarker, req.Preceding.Trim())];
        using var questionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var useWhisper = req.Whisper && whisper is not null;

        // Transcrire with Whisper: one request, its text in one piece.
        if (!answerMode && useWhisper)
        {
            stats.Transcriber = Transcribers.Whisper;
            var r = await whisper!.TranscribeAsync(req.Wav, ct).ConfigureAwait(false);
            if (r.Text.Length > 0) yield return new TextDelta(TextNormalizer.OneLine(r.Text));
            stats.FirstTokenMs = r.ElapsedMs;
            stats.GenerateMs = r.ElapsedMs;
            stats.ServerMs = Math.Round(req.ConvertMs + MsSince(tRequest), 1);
            yield return new Completed(stats);
            yield break;
        }

        // In answer mode, transcribe the question so the UI can show "question +
        // answer". With ANSWER_FROM_TEXT the answer is generated from that
        // transcription; otherwise both run in parallel from the audio and the
        // question is sent between answer tokens as soon as it is ready.
        Task<CompletionResult>? questionTask = null;
        var question = "";
        // Speaker recognition runs on the CPU next to the transcription. With the speaker model
        // unavailable it still reports why, since that is worth showing.
        Task<SpeakerResult>? speakerTask = null;
        // A question given as text (local control point): no transcription, no speaker recognition;
        // everything after is the same as for a transcribed question.
        var textQuestion = answerMode && !string.IsNullOrWhiteSpace(req.QuestionText);
        if (textQuestion)
        {
            question = req.QuestionText!.Trim();
        }
        else if (answerMode)
        {
            stats.Transcriber = useWhisper ? Transcribers.Whisper : Transcribers.Gemma;
            questionTask = req.Transcript ?? TranscribeQuestionAsync(req.Wav, useWhisper, questionCts.Token);
            if (req.RecognizeSpeakers && speakers is not null && (!speakers.Available || speakers.HasProfiles))
                speakerTask = Task.Run(() => speakers.Identify(req.Wav), CancellationToken.None);
        }
        if (answerMode && settings.AnswerFromText && !textQuestion)
        {
            var tAwait = Time.GetTimestamp();
            question = await AwaitQuestionAsync(questionTask!, stats).ConfigureAwait(false) ?? "";
            // A transcript that was already running (an early one) is timed by what was left to wait, not by its own length.
            if (req.Transcript is not null) stats.QuestionMs = MsSince(tAwait);
            ct.ThrowIfCancellationRequested();
            questionTask = null;
        }
        // Waits at most SpeakerGrace after the transcription (after the start of the request when the
        // answer is made from the audio, which waited for nothing).
        var speaker = speakerTask is null
            ? null
            : await AwaitSpeakerAsync(speakerTask, answerMode && settings.AnswerFromText ? Time.GetTimestamp() : tRequest, tRequest, ct)
                .ConfigureAwait(false);
        stats.Speaker = speaker;
        // Who is named in the prompts: a known speaker, greeted unless it is the same person as in the
        // previous answer.
        var known = speaker is { Known: true } ? speaker : null;
        var speakerName = known?.Name;
        var welcomed = req.SpokenWelcome && known is not null && known.Id != req.WelcomedSpeakerId;
        var greet = known is not null && known.Id != req.PreviousSpeakerId && !welcomed;
        // Gemma says the name anyway when told not to: after the app's own welcome it does not get it at all.
        var gemmaSpeakerName = welcomed ? null : speakerName;
        // Another person's settings apply to their own answer, as soon as their voice is known.
        if (known?.Id is { } knownId && req.SettingsFor?.Invoke(knownId) is { } mine)
        {
            req = req with
            {
                Expressive = mine.Expressive, Relay = mine.Relay, WebSearch = mine.WebSearch, BrowsePages = mine.BrowsePages,
                AutoSearch = mine.AutoSearch, CiteMemory = mine.CiteMemory,
            };
            expressive = req.Expressive && answerMode;
            if (!mine.VoiceEmotion) emotion = null; // this person turned the emotion off
            emotionState.Context = emotion;
            prompt = answerMode ? settings.AnswerPrompt : settings.TranscribePrompt;
            if (expressive) prompt = $"{prompt} {settings.ExpressivePrompt}";
            stats.Expressive = expressive;
        }

        // Who the assistant is for this person, and what it knows of them: the recognised voice's, else the active profile's.
        var persona = req.Person ?? Persona.Guest(settings);
        if (known?.Id is { } personaId && req.PersonaFor?.Invoke(personaId) is { } theirs) persona = theirs;
        persona = persona.Named(known?.Name);
        var now = Time.GetUtcNow();
        // Gemma is not given the name when the app welcomed the person itself, so nothing about them either.
        string AddPerson(string system, bool forGemma = false) =>
            AppendPerson(system, forGemma && welcomed ? null : persona, now);

        var relay = req.Relay && question.Length > 0 && settings.RelayAvailable;
        stats.Relay = relay;
        // « Réactivité »: 1 = Rapide, 2 = Équilibré (default), 3 = Qualité. Rapide and Équilibré open the
        // continuation as soon as the question is ready (D1); Qualité keeps the serial order.
        var speculative = relay && speculates;
        var search = relay && req.WebSearch && settings.WebSearchConfigured && searchClient is not null;
        stats.WebSearch = search;
        Task<SearchOutcome>? searchTask = null; // the confirmed search, already running
        var searchQuery = "";
        string? fixedText = null; // said instead of Gemma's opener, in reply to a proposed search
        var pendingQuery = ""; // Gemma asks the user to confirm this search; no continuation
        var answerQuestion = question; // the question the continuation answers
        var searchSpeakerName = speakerName; // a « oui » is too short to be identified: keep who asked
        var browse = req.BrowsePages && pageBrowser is not null && settings.BrowseMaxPages > 0;
        Uri? siteUrl = null; // a site the user named, opened without confirmation
        // « Carnets NotebookLM »: Gemma decides, alongside the search decision, whether the question is about a notebook.
        IReadOnlyList<NotebookInfo> notebookList =
            relay && req.Notebooks && settings.NotebooksConfigured && notebookClient is not null && notebookCatalog is not null
                ? notebookCatalog.Current : [];
        stats.Notebooks = notebookList.Count > 0;
        // A short message is the reply naming a notebook (« Celui sur la gestion de projet. »); a longer one is a new question.
        var pendingNotebook = req.PendingNotebook is { } pn && pn.ExpiresAt >= Time.GetUtcNow() && IsShortReply(question) ? pn : null;
        var tNotebookDecide = Time.GetTimestamp();
        // A request to create a notebook is not a question to one: the usual answer, where the proxy's tools create it.
        var createsNotebook = stats.Notebooks && NotebookRequests.IsCreate(question);
        if (createsNotebook) stats.NotebookCreateRequest = true;
        var notebookDecisionTask = stats.Notebooks && !createsNotebook ? DecideNotebookAsync(question, history, notebookList, pendingNotebook, ct) : null;
        NotebookDecision? notebookDecision = null;
        async Task<NotebookDecision> AwaitNotebookDecisionAsync()
        {
            if (notebookDecision is not null) return notebookDecision;
            if (notebookDecisionTask is null) return notebookDecision = NotebookDecision.None;
            var (decided, decisionError) = await notebookDecisionTask.ConfigureAwait(false);
            stats.NotebookDecisionMs = MsSince(tNotebookDecide);
            if (decisionError is not null) stats.NotebookError = decisionError;
            return notebookDecision = decided;
        }
        if (search && req.Pending is { } pending && pending.ExpiresAt >= Time.GetUtcNow())
        {
            var tDecide = Time.GetTimestamp();
            var reply = await ClassifyReplyAsync(question, ct).ConfigureAwait(false);
            stats.SearchDecisionMs = MsSince(tDecide);
            stats.ConfirmReply = reply;
            if (reply == ConfirmReply.Yes)
            {
                searchQuery = pending.Query;
                answerQuestion = pending.Question;
                searchSpeakerName ??= pending.SpeakerName;
                fixedText = settings.SearchAcceptedText;
                searchTask = searchClient!.SearchAsync(searchQuery, ct);
            }
            else if (reply == ConfirmReply.No)
            {
                fixedText = settings.SearchDeclinedText; // and stop there
            }
            // "autre": another question, handled as a new one below
        }
        if (search && fixedText is null)
        {
            var tDecide = Time.GetTimestamp();
            var (query, site, error) = await DecideSearchAsync(question, history, ct).ConfigureAwait(false);
            stats.SearchDecisionMs = Math.Round((stats.SearchDecisionMs ?? 0) + MsSince(tDecide), 1);
            if (error is not null) stats.WebSearchError = error;
            if ((await AwaitNotebookDecisionAsync().ConfigureAwait(false)).Kind != NotebookDecisionKind.None)
            {
                query = ""; // the notebooks take this question: no search proposed or run
                site = null;
            }
            pendingQuery = query;
            if (query.Length > 0 && site is null && req.AutoSearch)
            {
                // « Recherche automatique »: the confirmed-search path without the question. Nothing stays pending.
                searchQuery = query;
                pendingQuery = "";
                fixedText = settings.SearchAutoText;
                searchTask = searchClient!.SearchAsync(searchQuery, ct);
                stats.SearchAuto = true;
            }
            else if (site is not null && browse)
            {
                // The user named a site: opened at once, no « oui / non ».
                siteUrl = site;
                stats.BrowseSite = site.ToString();
                fixedText = settings.BrowseOpenText;
                searchQuery = site.ToString();
                searchTask = Task.FromResult(new SearchOutcome(
                    $"L'utilisateur a demandé d'ouvrir le site {site}.", 0, null, 0, [site]));
            }
            else if (site is not null) pendingQuery = site.Host; // no browser: propose a search for it instead
            if (pendingQuery.Length > 0) stats.SearchPending = pendingQuery;
        }

        // The notebook path: the notebook is asked at once behind a fixed line, or the user is asked which notebook.
        Task<NotebookAnswer>? notebookAsk = null;
        Task<IReadOnlyList<NotebookSource>>? notebookSourcesTask = null;
        NotebookInfo? notebookAsked = null;
        var notebookQuestion = "";
        long tNotebookAsk = 0;
        PipelineEvent? notebookPrompt = null; // asked which notebook, or not found: the answer ends after the line
        if (fixedText is null && stats.Notebooks)
        {
            var decided = await AwaitNotebookDecisionAsync().ConfigureAwait(false);
            var keptQuestion = pendingNotebook?.Question ?? question;
            var titles = notebookList.Select(n => n.Title).ToList();
            if (decided.Kind == NotebookDecisionKind.Pick)
            {
                notebookAsked = notebookList[decided.Index];
                notebookQuestion = decided.Question.Length > 0 ? decided.Question : keptQuestion;
                answerQuestion = keptQuestion;
                searchSpeakerName ??= pendingNotebook?.SpeakerName;
                stats.Notebook = notebookAsked.Title;
                stats.NotebookQuestion = notebookQuestion;
                var start = settings.NotebookStartText.Trim().Length > 0 ? settings.NotebookStartText : new AppSettings().NotebookStartText;
                fixedText = start.Trim().Replace("{notebook}", notebookAsked.Title);
                tNotebookAsk = Time.GetTimestamp();
                notebookAsk = notebookClient!.AskAsync(notebookQuestion, notebookAsked.Title, TimeSpan.FromMilliseconds(settings.NotebookTimeoutMs), ct);
                notebookSourcesTask = notebookClient.GetSourcesAsync(notebookAsked.Id, ct);
            }
            else if (decided.Kind is NotebookDecisionKind.Which or NotebookDecisionKind.Unknown)
            {
                var which = decided.Kind == NotebookDecisionKind.Which;
                var kept = new PendingNotebook(keptQuestion, Time.GetUtcNow() + PendingSearchTtl,
                    pendingNotebook?.SpeakerId ?? known?.Id, pendingNotebook?.SpeakerName ?? speakerName);
                fixedText = (which ? settings.NotebookWhichText : settings.NotebookNotFoundText).Trim()
                    .Replace("{notebooks}", NotebookReplies.Spoken(titles));
                notebookPrompt = which ? new NotebookAskedWhich(titles, kept) : new NotebookNotFound(titles, kept);
                if (!which) stats.NotebookError = "not_found";
            }
        }

        // Answer streams made from the question's text name it to the proxy's Mem0 hook, and ask for citations when on.
        var aboutUser = answerMode && PersonalQuestions.IsAboutUser(question);
        // Whose memory this is: the voice recognised in this question, else who asked the pending search or notebook question
        // (a « oui » is too short to identify), else the shared guest store for a voice analysed that matched nobody, else
        // the active profile (whose guest persona names the guest store when recognition is on). A voice too short to judge,
        // or an identification that failed, was not judged: it keeps the active profile.
        var pendingAsker = req.Pending is { } asked && asked.ExpiresAt >= Time.GetUtcNow() ? asked.SpeakerId : null;
        var unknownVoice = speaker is { Known: false, Skipped: null, Error: null };
        var memorySpeaker = known?.Id ?? pendingAsker ?? pendingNotebook?.SpeakerId
            ?? (unknownVoice ? MemoryHeaders.GuestSpeaker : req.Person?.Id);
        if (!MemoryHeaders.IsSpeakerId(memorySpeaker)) memorySpeaker = null;
        stats.MemorySpeaker = answerMode ? memorySpeaker : null;
        var memories = new MemorySink(answerMode && question.Length > 0, req.CiteMemory, memoryContext, aboutUser, memorySpeaker, req.StoreNothing);
        // Notebooks the proxy created while answering: shown at once, and the notebook list is read again.
        IEnumerable<NotebookCreated> TakeCreated()
        {
            var created = memories.TakeCreated();
            if (created.Count > 0) notebookCatalog?.Invalidate();
            return created.Select(n => new NotebookCreated(n.Id, n.Title, NotebookLinks.Address(n.Id, n.Url)));
        }
        JsonObject payload;
        if (question.Length > 0)
        {
            var baseSystem = relay
                ? (pendingQuery.Length > 0 ? settings.OpenerSearchPrompt : settings.OpenerPrompt)
                : settings.AnswerTextPrompt;
            if (relay) baseSystem = ChatPayloads.AvoidOpeners(baseSystem, RecentOpeners);
            // With the relay, the continuation answers from memory (Gemma gets none): the opener only leads in.
            baseSystem = SpeakerPrompts.WithAssistant(baseSystem, settings, aboutUser && !relay, persona.Assistant);
            if (relay && aboutUser) baseSystem = $"{baseSystem} {DefaultPrompts.AboutUserOpener}";
            var system = Tone(expressive ? $"{baseSystem} {settings.ExpressivePrompt}" : baseSystem);
            system = AddPerson(SpeakerPrompts.Apply(system, gemmaSpeakerName, greet, settings), forGemma: true);
            payload = ChatPayloads.Text(settings.LiteLlmModel, system, question, stream: true,
                relay ? ChatPayloads.OpenerMaxTokens : ChatPayloads.TextMaxTokens, history);
            stats.AnswerFrom = "text";
        }
        else
        {
            // Transcrire mode is a transcription; answering from the audio is not.
            if (answerMode) prompt = AddPerson(SpeakerPrompts.Apply(SpeakerPrompts.WithAssistant(Tone(prompt), settings, identity: persona.Assistant), gemmaSpeakerName, greet, settings), forGemma: true);
            payload = ChatPayloads.Audio(settings.LiteLlmModel, wavB64, prompt, stream: true,
                answerMode ? null : settings.TranscribeTemperature, history);
            if (answerMode) stats.AnswerFrom = "audio";
            else stats.Transcriber = Transcribers.Gemma;
        }
        ChatPayloads.WithUsage(payload);

        var tSend = Time.GetTimestamp();

        // Speculative continuation: the request opens while Gemma's opener is still streaming.
        Speculation? spec = null;
        // The speculation opens in the background: its response headers come only once the route has read the
        // prompt (seconds on the relay model), and the opener must not wait for that.
        Task<Speculation?>? specOpening = null;
        CancellationTokenSource? specCts = null;
        void StartSpeculation()
        {
            if (specOpening is not null || !speculative || fixedText is not null || searchTask is not null) return;
            specCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stats.ContinueOpenMs = MsSince(tRequest);
            specOpening = OpenSpeculationAsync(specCts.Token);
        }
        // Waits for the speculation to be open (use) or cancels it, even mid-open, without reading its text.
        async Task<Speculation?> TakeSpeculationAsync(bool use)
        {
            if (specOpening is null) return null;
            var opening = specOpening;
            specOpening = null;
            if (!use) await specCts!.CancelAsync().ConfigureAwait(false);
            Speculation? opened;
            try { opened = await opening.ConfigureAwait(false); }
            catch (OperationCanceledException) { opened = null; }
            if (opened is not null && !use)
            {
                await opened.DiscardAsync().ConfigureAwait(false);
                await opened.DisposeAsync().ConfigureAwait(false);
                opened = null;
            }
            return opened;
        }

        // The question was settled before the answer stream began (given as text, or transcribed first):
        // open the speculation at once, so its route works in parallel with Gemma's opener.
        if (question.Length > 0)
        {
            yield return new QuestionReady(TextNormalizer.OneLine(question));
            StartSpeculation();
        }

        ChatStream? upstream = null;
        try
        {
            if (fixedText is null) upstream = await client.OpenStreamAsync(payload, ct, memories.HeadersFor(question)).ConfigureAwait(false);
        }
        catch
        {
            await questionCts.CancelAsync().ConfigureAwait(false);
            throw;
        }

        async Task<Speculation?> OpenSpeculationAsync(CancellationToken openToken)
        {
            var answerSystem = SpeakerPrompts.WithAssistant(settings.AnswerTextPrompt, settings, aboutUser, persona.Assistant);
            var baseSystem = expressive ? $"{answerSystem} {settings.ExpressivePrompt}" : answerSystem;
            if (ContinueTone() is { } tone) baseSystem = $"{baseSystem} {tone}";
            baseSystem = AddPerson(SpeakerPrompts.Apply(baseSystem, speakerName, greet: false, settings));
            // The speculative prompt says the introduction comes later (the model never sees it).
            var system = $"{baseSystem} {settings.ContinueSpeculativePrompt}";
            // The request carries its own token so dropping the speculation cancels it, even while it opens.
            ChatStream? opened = null;
            if (fastModel is not null)
                opened = await TryOpenAsync(
                    ChatPayloads.SpeculativeContinuation(fastModel, system, question, settings.ContinueReasoningEffort, history),
                    memories.HeadersFor(question), openToken).ConfigureAwait(false);
            opened ??= await TryOpenAsync(
                ChatPayloads.SpeculativeContinuation(settings.ContinueModel, system, question, settings.ContinueReasoningEffort, history),
                memories.HeadersFor(question), openToken).ConfigureAwait(false);
            if (opened is null) return null;
            // The request is open: the route starts generating now. Its deltas are read when the answer
            // needs them (the opener still streams meanwhile). Dropping it cancels through _cancel.
            return new Speculation(opened, tRequest, ct);
        }

        long? tFirst = null, tLast = null;
        TokenUsage usage = new(null, null);
        var answer = ""; // Gemma's text sent so far
        var cut = false;
        int? heldFrom = null; // where the held plain opener starts in answer (not yet sent)
        if (speaker is not null) yield return new SpeakerIdentified(speaker);
        if (searchTask is not null && siteUrl is null) yield return new SearchStarted(TextNormalizer.OneLine(searchQuery));
        if (notebookAsked is not null) yield return new NotebookStarted(notebookAsked.Title, notebookAsked.Id, notebookQuestion);
        if (answerMode && upstream is { Memories.Count: > 0 }) yield return new MemoriesUsed(upstream.Memories);
        memories.AddCreated(upstream?.CreatedNotebooks);
        if (fixedText is not null)
        {
            // A trailing space marks the sentence as complete, so it is spoken at once
            // instead of waiting for the first word of the continuation.
            answer = fixedText + " ";
            yield return new TextDelta(TextNormalizer.OneLine(answer));
        }
        var questionSent = questionTask is null;
        // The transcription usually lands while the opener streams (the check inside the loop); when it
        // never does, a task running alongside the loop completes it so the loop ends and the finally can
        // cancel the pending read below.
        var questionDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var questionWatcher = questionSent ? null : Task.Run(async () =>
        {
            try { await questionTask!.ConfigureAwait(false); }
            catch (Exception e) when (e is not OperationCanceledException) { Trace.WriteLine($"question task failed: {e}"); }
            catch (OperationCanceledException) { }
            questionDone.TrySetResult();
        });
        // See the readCts in the loop: it must outlive the loop so its cancellation reaches the pending read.
        var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        IAsyncEnumerator<SseChunk>? chunkReader = null;
        try
        {
            // readCts: cancelled by the finally below when the transcription never lands, which unblocks a
            // read on an opener stream that has nothing left to give (the answer token would otherwise
            // stay registered until the whole enumeration unwinds, too late for this finally).
            // The chunks and the transcription race: a pending read on an opener that has nothing left
            // must not hide the fact that the question just landed.
            chunkReader = (upstream?.ReadAsync(readCts.Token) ?? EmptyChunks()).GetAsyncEnumerator();
            while (true)
            {
                // One MoveNextAsync per enumeration step; its task identity is stable across AsTask().
                var nextChunk = chunkReader.MoveNextAsync().AsTask();
                var winner = questionSent ? nextChunk : await Task.WhenAny(nextChunk, questionDone.Task).ConfigureAwait(false);
                if (winner != nextChunk && !nextChunk.IsCompleted)
                {
                    // The transcription landed while the opener had nothing to give: send the question and open
                    // the speculation now, then go on reading the opener where it is.
                    questionSent = true;
                    // The local feeds the speculation and the continuation prompts.
                    question = await AwaitQuestionAsync(questionTask!, stats).ConfigureAwait(false) ?? "";
                    answerQuestion = question;
                    if (question.Length > 0)
                    {
                        // The relay gate was computed with no question yet: it landed mid-opener.
                        relay = req.Relay && settings.RelayAvailable;
                        speculative = relay && speculates;
                        stats.Relay = relay;
                        yield return new QuestionReady(TextNormalizer.OneLine(question));
                    }
                    // The question arrived while the opener streams: open the speculation now.
                    StartSpeculation();
                }
                if (!await nextChunk.ConfigureAwait(false)) break;
                var chunk = chunkReader.Current;
                {
                // Send the question as soon as it is ready, between answer tokens.
                if (!questionSent && questionTask!.IsCompleted)
                {
                    questionSent = true;
                    // The local feeds the speculation and the continuation prompts.
                    question = await AwaitQuestionAsync(questionTask, stats).ConfigureAwait(false) ?? "";
                    answerQuestion = question;
                    if (question.Length > 0)
                    {
                        // The relay gate was computed with no question yet: it landed mid-opener.
                        relay = req.Relay && settings.RelayAvailable;
                        speculative = relay && speculates;
                        stats.Relay = relay;
                        yield return new QuestionReady(TextNormalizer.OneLine(question));
                    }
                    // The question arrived while the opener streams: open the speculation now.
                    StartSpeculation();
                }
                memories.AddCreated(chunk.Created);
                foreach (var created in TakeCreated()) yield return created;
                if (chunk.IsDone) break; // the stream ended on its own: no read is pending, so nothing to drain
                usage = chunk.Usage ?? usage;
                var delta = chunk.Delta;
                if (string.IsNullOrEmpty(delta)) continue;
                tLast = Time.GetTimestamp();
                tFirst ??= tLast;
                // The plain opener is one short sentence: anything after its first sentence end starts answering in
                // Gemma's words (« Ah, la tour Eiffel ! C'est un monument… »), so it stops there. The search opener says
                // two sentences (no information at hand, then the question), so it keeps the RELAY_MAX_WORDS cap.
                if (relay && RelayCutter.FindCut(answer, answer + delta, pendingQuery.Length > 0 ? settings.RelayMaxWords : 1) is { } end)
                {
                    delta = (answer + delta)[answer.Length..end];
                    cut = true;
                }
                // The plain opener is held until it is whole, then checked (OpenerGuard) before it is shown or spoken:
                // it is one short sentence, and the voice waits for its end anyway, so holding it costs nothing.
                heldFrom ??= relay && pendingQuery.Length == 0 && fixedText is null ? answer.Length : null;
                answer += delta;
                if (delta.Length > 0 && heldFrom is null) yield return new TextDelta(TextNormalizer.OneLine(delta));
                if (cut) break;
                }
            }
            if (!questionSent)
            {
                questionSent = true;
                if (await AwaitQuestionAsync(questionTask!, stats).ConfigureAwait(false) is { Length: > 0 } q)
                {
                    question = q;
                    answerQuestion = q;
                    // The relay gate was computed with no question yet: it landed after the opener.
                    relay = req.Relay && settings.RelayAvailable;
                    speculative = relay && speculates;
                    stats.Relay = relay;
                    yield return new QuestionReady(TextNormalizer.OneLine(q));
                }
                // The opener ended before the question did: open the speculation with it now.
                StartSpeculation();
            }
        }
        finally
        {
            // The enumeration can end at any yield (a cancelled answer, a caller that stops reading):
            // release the speculation here so its request is never left open. When the answer reaches the
            // continuation handoff below, that code reads or discards it first and clears the field.
            if (ct.IsCancellationRequested) await TakeSpeculationAsync(use: false).ConfigureAwait(false);
            if (questionWatcher is not null) await questionWatcher.ConfigureAwait(false);
            if (questionTask is { IsCompleted: false })
            {
                // The transcription never landed and never will: stop it, and unblock the read above.
                await questionCts.CancelAsync().ConfigureAwait(false);
                await readCts.CancelAsync().ConfigureAwait(false);
            }
            // Settle the chunk reader before anything else goes: while a read is pending (an opener cut
            // mid-stream, or an endless opener cancelled above), its iterator's own DisposeAsync would
            // throw, and it runs inside upstream's dispose below. Settling means waiting out any read
            // that is still running — the cancellation above makes one end on its own — so by the time
            // DisposeAsync starts no read is in flight.
            if (chunkReader is not null)
            {
                // One deadline for the whole drain: a stream that keeps going (or hangs after its last
                // chunk) is cancelled, which makes the pending read end on its own.
                var deadline = Task.Delay(DrainTimeout, Time);
                try
                {
                    while (true)
                    {
                        var next = chunkReader.MoveNextAsync().AsTask();
                        if (await Task.WhenAny(next, deadline).ConfigureAwait(false) != next)
                        {
                            await readCts.CancelAsync().ConfigureAwait(false);
                            try { await next.ConfigureAwait(false); }
                            catch { /* cancelled or failed: the read is over either way */ }
                            break;
                        }
                        if (!await next.ConfigureAwait(false) || chunkReader.Current.IsDone) break;
                    }
                }
                catch
                {
                    // A failed read after the answer is over: nothing left to use.
                }
                await chunkReader.DisposeAsync().ConfigureAwait(false);
            }
            if (upstream is not null) await upstream.DisposeAsync().ConfigureAwait(false);
            readCts.Dispose();
        }

        if (heldFrom is { } from && !ct.IsCancellationRequested)
        {
            // A whole opener that breaks the rules (a question, « je vois »…) is replaced; one the question
            // landing mid-stream made a relay opener was partly sent already, so it is sent as is.
            if (from == 0 && OpenerGuard.Problem(answer) is { } problem)
            {
                stats.OpenerReplaced = $"{answer.Trim()} ({problem})";
                answer = OpenerGuard.Fallback(RecentOpeners);
            }
            if (answer.Length > from) yield return new TextDelta(TextNormalizer.OneLine(answer[from..]));
        }

        // A cut opener still ends on a sentence end (RelayCutter), so the speculation stays valid: dropping it
        // made the serial continuation wait behind the dropped generation on the relay model (11-17 s measured).
        if (pendingQuery.Length > 0 || answer.Trim().Length == 0 || stats.ConfirmReply == ConfirmReply.No || notebookPrompt is not null)
        {
            // No continuation will run from the speculation (a search is proposed, nothing was said, or the
            // search was declined): cancel it without reading its text.
            await TakeSpeculationAsync(use: false).ConfigureAwait(false); // cancel without reading its text
        }
        // The opener is final: the continuation reads the speculation (waiting for it to open if needed).
        spec = await TakeSpeculationAsync(use: true).ConfigureAwait(false);
        if (spec is null && specCts is not null) stats.ContinueOpenMs = null; // it never opened: the serial path runs

        if (notebookPrompt is not null)
        {
            // The assistant asked which notebook, or said the notebook does not exist: wait for the user's reply.
            yield return notebookPrompt;
        }
        else if (pendingQuery.Length > 0 && answer.Trim().Length > 0)
        {
            // Wait for the user's spoken reply instead of answering.
            yield return new SearchProposed(new PendingSearch(
                question, pendingQuery, Time.GetUtcNow() + PendingSearchTtl, known?.Id, speakerName));
        }
        else if (relay && answer.Trim().Length > 0 && stats.ConfirmReply != ConfirmReply.No)
        {
            stats.OpenerChars = answer.Length;
            stats.OpenerCut = cut;
            if (fixedText is null) RememberOpener(answer); // only what Gemma worded: not a fixed text
            // The opener is final: a trailing space marks its last sentence as complete, so it is spoken now. The
            // voice's chunker waits for what follows a sentence end, and a one-sentence opener (« Le Louvre, je
            // vois ! ») otherwise waited for the relay model's first word, then left merged with it, 4.5-6.5 s
            // after the user stopped (2026-11-28).
            if (!answer.EndsWith(' '))
            {
                answer += " ";
                yield return new TextDelta(" ");
            }
            if (fastRelaySerial) stats.SpeculationSkipped = true;
            NotebookAnswer? notebookAnswer = null;
            var notebookEnded = false; // the notebook did not answer: the answer ends with a short line
            if (notebookAsk is not null)
            {
                // Wait lines from NOTEBOOK_WAIT_AFTER_MS after the start line, then every NOTEBOOK_WAIT_REPEAT_MS.
                var waitText = settings.NotebookWaitText.Trim();
                var due = TimeSpan.FromMilliseconds(settings.NotebookWaitAfterMs);
                using var notebookWaitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (waitText.Length > 0 && !notebookAsk.IsCompleted && !ct.IsCancellationRequested)
                {
                    var left = due - Time.GetElapsedTime(tNotebookAsk);
                    if (left > TimeSpan.Zero)
                        await Task.WhenAny(notebookAsk, Task.Delay(left, Time, notebookWaitCts.Token)).ConfigureAwait(false);
                    if (notebookAsk.IsCompleted || ct.IsCancellationRequested) break;
                    // A trailing space marks the sentence as complete, so it is spoken at once.
                    var add = (answer.EndsWith(' ') ? "" : " ") + waitText + " ";
                    answer += add;
                    yield return new TextDelta(TextNormalizer.OneLine(add));
                    yield return new NotebookWaiting(waitText);
                    if (settings.NotebookWaitRepeatMs <= 0) break;
                    due += TimeSpan.FromMilliseconds(settings.NotebookWaitRepeatMs);
                }
                await notebookWaitCts.CancelAsync().ConfigureAwait(false);
                notebookAnswer = await notebookAsk.ConfigureAwait(false); // a stop cancels the call and ends the answer here
                stats.NotebookMs = Math.Round(notebookAnswer.ElapsedMs, 1);
                string? endLine = null;
                if (notebookAnswer.Status == NotebookStatus.Success)
                {
                    var cited = await SourcesCitedAsync(notebookSourcesTask!, notebookAnswer.CitedSourceIds).ConfigureAwait(false);
                    stats.NotebookSources = cited.Count;
                    if (cited.Count > 0) yield return new NotebookSourcesCited(cited);
                }
                else if (notebookAnswer.Status == NotebookStatus.NotFound)
                {
                    stats.NotebookError = "not_found";
                    endLine = settings.NotebookNotFoundText.Replace("{notebooks}", NotebookReplies.Spoken(notebookAnswer.Notebooks));
                    yield return new NotebookNotFound(notebookAnswer.Notebooks, new PendingNotebook(
                        answerQuestion, Time.GetUtcNow() + PendingSearchTtl, known?.Id ?? pendingNotebook?.SpeakerId, searchSpeakerName));
                }
                else
                {
                    var timedOut = notebookAnswer.Status == NotebookStatus.Timeout;
                    stats.NotebookError = timedOut ? "timeout" : $"error: {notebookAnswer.Error}";
                    endLine = timedOut ? settings.NotebookTimeoutText : settings.NotebookFailedText;
                    yield return new NotebookFailed(timedOut ? "timeout" : "error");
                }
                if (endLine is not null)
                {
                    notebookEnded = true;
                    if (endLine.Trim().Length > 0)
                    {
                        var add = (answer.EndsWith(' ') ? "" : " ") + endLine.Trim() + " ";
                        answer += add;
                        yield return new TextDelta(TextNormalizer.OneLine(add));
                    }
                }
            }
            SearchOutcome? outcome = null;
            var browsed = BrowseResult.None;
            if (searchTask is not null)
            {
                outcome = await searchTask.ConfigureAwait(false);
                if (siteUrl is null)
                {
                    stats.SearchQueries = [searchQuery];
                    stats.SearchResults = [outcome.Kept];
                    stats.SearchMs = Math.Round(outcome.ElapsedMs, 1);
                    if (outcome.Error is not null) stats.WebSearchError = outcome.Error;
                }
                IReadOnlyList<Uri> starts = siteUrl is not null ? [siteUrl] : BrowsePlanner.StartPages(outcome.ResultUrls, settings.BrowseInitialPages);
                if (browse && starts.Count > 0)
                {
                    // Pages are read before the answer; their events, and the wait line after 3 s, go out meanwhile.
                    var channel = Channel.CreateUnbounded<BrowseEvent>();
                    var planner = new BrowsePlanner(pageBrowser!, _chooser, BrowseLimits.From(settings), Time);
                    var browseTask = planner.RunAsync(answerQuestion, starts, channel.Writer, ct, req.WebView);
                    using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    Task? waitTask = settings.BrowseWaitText.Trim().Length > 0 ? Task.Delay(BrowseWaitAfter, Time, waitCts.Token) : null;
                    Task<bool>? readTask = null;
                    while (true)
                    {
                        readTask ??= channel.Reader.WaitToReadAsync(ct).AsTask();
                        var done = waitTask is null ? readTask : await Task.WhenAny(readTask, waitTask).ConfigureAwait(false);
                        if (done == waitTask)
                        {
                            waitTask = null;
                            if (waitCts.IsCancellationRequested) continue;
                            // A trailing space marks the sentence as complete, so it is spoken at once.
                            var add = (answer.EndsWith(' ') ? "" : " ") + settings.BrowseWaitText.Trim() + " ";
                            answer += add;
                            yield return new TextDelta(TextNormalizer.OneLine(add));
                            continue;
                        }
                        if (!await readTask.ConfigureAwait(false)) break;
                        readTask = null;
                        while (channel.Reader.TryRead(out var e))
                        {
                            if (e is PageOpened o) yield return new PageVisited(o.Page.Title.Trim().Length > 0 ? o.Page.Title.Trim() : o.Page.Url.Host, o.Page.Url, o.Page.RequestedUrl);
                            else if (e is PageFailed f) yield return new PageSkipped(f.Url, f.Reason);
                            else if (e is PageStarted ps) yield return new PageLoading(ps.Url);
                            else if (e is FrameCaptured fc) yield return new PageFrameReady(fc.Frame.Url, fc.Frame.Jpeg);
                        }
                    }
                    await waitCts.CancelAsync().ConfigureAwait(false);
                    browsed = await browseTask.ConfigureAwait(false);
                    stats.BrowsePages = browsed.Pages.Count;
                    stats.BrowseMs = browsed.ElapsedMs;
                    stats.BrowseChoices = browsed.Choices;
                    stats.BrowseError = browsed.Error;
                }
            }
            // The speculation was opened from the question alone, so it repeats what the opener said in
            // Gemma's words; deduplicate against the opener as spoken, not against the raw stream.
            // The opener as the person heard it: without its tone marker, which the continuation never sees.
            var openerSaid = EmotionMarker.Remove(answer).TrimStart();
            var filter = new ContinuationFilter(leadingSpace: !answer.EndsWith(' '), alreadySaid: openerSaid);
            if (spec is not null && (outcome is not null || notebookAsk is not null)) await spec.DiscardAsync().ConfigureAwait(false); // search or notebook wins
            // Only the opener greets; the continuation gets the name as context.
            var deltas = notebookEnded
                ? NoDeltas()
                : notebookAnswer is not null
                ? NotebookContinuationAsync(notebookQuestion, openerSaid, notebookAsked!.Title, NotebookText.Clean(notebookAnswer.Answer), new Style(expressive, ContinueTone()), searchSpeakerName, persona, history, stats, memories, ct)
                : outcome is not null
                ? SearchContinuationAsync(answerQuestion, openerSaid, new Style(expressive, ContinueTone()), searchSpeakerName, persona, searchQuery, outcome, browsed, history, stats, memories, ct)
                : spec is not null // opened before the opener existed: read it now (D1)
                    ? SpeculatedAsync(spec, stats, memories, ct)
                    : ContinuationAsync(answerQuestion, openerSaid, new Style(expressive, ContinueTone()), speakerName, persona, history, stats, memories, fastModel, ct);
            // A notebook's answer is full of citation marks and markdown: none of it may reach the voice.
            var citations = notebookAnswer is not null ? new CitationStreamFilter() : null;
            try
            {
                await foreach (var delta in deltas.ConfigureAwait(false))
                {
                    if (memories.Take() is { } used) yield return used;
                    foreach (var created in TakeCreated()) yield return created;
                    var output = filter.Push(citations is null ? delta : citations.Push(delta));
                    if (output.Length > 0) yield return new TextDelta(TextNormalizer.OneLine(output));
                    // A model reasoning in its answer (despite reasoning_effort none) can run for minutes: stop
                    // reading; Flush keeps a final answer it already gave, else the answer ends with the opener.
                    if (filter.Thinking && filter.ThinkingChars > MaxThinkingChars) break;
                }
                if (memories.Take() is { } usedLate) yield return usedLate; // a continuation that wrote nothing
                if (citations?.Flush() is { Length: > 0 } held && filter.Push(held) is { Length: > 0 } heldOut)
                    yield return new TextDelta(TextNormalizer.OneLine(heldOut));
                var tail = filter.Flush();
                if (tail.Length > 0) yield return new TextDelta(TextNormalizer.OneLine(tail));
                stats.Continued ??= filter.Continued;
                if (filter.ForeignDropped.Length > 0) stats.ForeignDropped = filter.ForeignDropped;
                // Only CONTINUE_MODEL's own continuations tell how fast it starts (not a search, not the fast route).
                if (outcome is null && notebookAnswer is null && fastModel is null && stats.ContinueFirstTokenMs is { } startMs) RecordRelayStart(startMs);
            }
            finally
            {
                if (spec is not null)
                {
                    await using (spec.ConfigureAwait(false)) { } // finished with it either way: cancel and drain
                }
                specCts?.Dispose();
            }
        }

        foreach (var created in TakeCreated()) yield return created;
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

#pragma warning disable CS1998 // an empty async stream
    private static async IAsyncEnumerable<SseChunk> EmptyChunks()
    {
        yield break;
    }

    private static async IAsyncEnumerable<string> NoDeltas()
    {
        yield break;
    }
#pragma warning restore CS1998

    public const int NotebookDecideMaxTokens = 120;

    /// <summary>The most words a reply naming a notebook has: a longer message is a new question, not that reply.</summary>
    public const int NotebookReplyMaxWords = 8;

    internal static bool IsShortReply(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length <= NotebookReplyMaxWords;

    /// <summary>The notebook decision's user text: as for the search decision, or, when the assistant just asked which
    /// notebook, the kept question with the user's reply.</summary>
    public static string NotebookDecisionText(string question, IReadOnlyList<ConversationTurn> history, PendingNotebook? pending) =>
        pending is null
            ? SearchDecisionText(question, history)
            : $"L'assistant vient de demander dans quel carnet chercher, pour la question : « {pending.Question} ».\n" +
              $"Réponse de l'utilisateur : {question}";

    /// <summary>Gemma's notebook decision; an error means no notebook.</summary>
    private async Task<(NotebookDecision Decision, string? Error)> DecideNotebookAsync(
        string question, IReadOnlyList<ConversationTurn> history, IReadOnlyList<NotebookInfo> notebooks, PendingNotebook? pending,
        CancellationToken ct)
    {
        var system = settings.NotebookDecidePrompt
            .Replace("{date}", FrenchDates.Date(Today))
            .Replace("{notebooks}", NotebookReplies.Numbered(notebooks));
        try
        {
            var line = await GemmaLineAsync(system, NotebookDecisionText(question, history, pending), NotebookDecideMaxTokens, ct)
                .ConfigureAwait(false);
            return (NotebookReplies.Parse(line, notebooks.Count), null);
        }
        catch (ModelException e)
        {
            return (NotebookDecision.None, $"decision failed: {e.Message}");
        }
    }

    /// <summary>The cited sources' titles, in citation order (at most 8); none when the sources could not be read.</summary>
    private static async Task<IReadOnlyList<NotebookSource>> SourcesCitedAsync(Task<IReadOnlyList<NotebookSource>> sourcesTask, IReadOnlyList<string> cited)
    {
        var sources = await sourcesTask.ConfigureAwait(false);
        var byId = sources.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        return cited.Select(id => byId.GetValueOrDefault(id)).OfType<NotebookSource>()
            .DistinctBy(s => s.Title).Take(MaxNotebookSources).ToList();
    }

    public const int MaxNotebookSources = 8;

    /// <summary>The relay model's user message for a notebook's answer: the question, then the answer as marked data.</summary>
    public static string NotebookUserMessage(string question, string answer) =>
        $"{question}\n\n<<<CARNET>>>\n{answer}\n<<<CARNET>>>";

    /// <summary>One short, deterministic Gemma answer (20 s at most).</summary>
    private async Task<string> GemmaLineAsync(string system, string text, int maxTokens, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(GemmaLineTimeout);
        try
        {
            var payload = ChatPayloads.GemmaLine(settings.LiteLlmModel, system, text, maxTokens);
            var r = await client.CompleteAsync(payload, timeout.Token).ConfigureAwait(false);
            return r.Text.Trim();
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new ModelException("LiteLLM: timeout", e, failure: ModelFailure.Timeout);
        }
    }

    private DateOnly Today => DateOnly.FromDateTime(Time.GetLocalNow().DateTime);

    /// <summary>Gemma's search decision: (query, or "" for no search; error). An error means no search.</summary>
    public const int DecisionContextTurns = 2;
    public const int DecisionContextAnswerChars = 300;

    /// <summary>The search decision's user text: the question alone, or, in a conversation, the
    /// last turns folded in as plain context. Chat turns before a one-line classifier make Gemma
    /// answer the question instead of replying NON or a query.</summary>
    public static string SearchDecisionText(string question, IReadOnlyList<ConversationTurn> history)
    {
        if (history.Count == 0) return question;
        var lines = new List<string> { "Conversation récente :" };
        foreach (var turn in history.Skip(Math.Max(0, history.Count - DecisionContextTurns)))
        {
            var answer = turn.Assistant.Length > DecisionContextAnswerChars ? turn.Assistant[..DecisionContextAnswerChars] + "…" : turn.Assistant;
            lines.Add($"Q : {turn.User}");
            lines.Add($"R : {answer}");
        }
        return string.Join('\n', lines) + $"\n\nNouvelle question : {question}";
    }

    private async Task<(string Query, Uri? Site, string? Error)> DecideSearchAsync(
        string question, IReadOnlyList<ConversationTurn> history, CancellationToken ct)
    {
        var system = settings.SearchDecidePrompt.Replace("{date}", FrenchDates.Date(Today));
        try
        {
            var line = await GemmaLineAsync(system, SearchDecisionText(question, history), ChatPayloads.SearchDecideMaxTokens, ct)
                .ConfigureAwait(false);
            if (SearchReplies.ParseSite(line) is { } site) return ("", site, null);
            return (SearchReplies.ParseDecision(line), null, null);
        }
        catch (ModelException e)
        {
            return ("", null, $"decision failed: {e.Message}");
        }
    }

    /// <summary>The user's reply to a proposed search: "oui", "non" or "autre" (an error counts as "autre").</summary>
    private async Task<string> ClassifyReplyAsync(string reply, CancellationToken ct)
    {
        if (SearchReplies.Quick(reply) is { } quick) return quick;
        try
        {
            var word = await GemmaLineAsync(settings.SearchReplyPrompt, reply, ChatPayloads.SearchReplyMaxTokens, ct)
                .ConfigureAwait(false);
            return SearchReplies.ParseClassification(word);
        }
        catch (ModelException)
        {
            return ConfirmReply.Other;
        }
    }

    /// <summary>A spoken reply during voice registration: the common short words by themselves, the rest by Gemma
    /// (<c>REGISTRATION_REPLY_PROMPT</c>); an error counts as « autre ».</summary>
    public async Task<RegistrationReply> ClassifyRegistrationReplyAsync(string reply, CancellationToken ct)
    {
        if (RegistrationReplies.Quick(reply) is { } quick) return quick;
        try
        {
            var word = await GemmaLineAsync(settings.RegistrationReplyPrompt, reply, ChatPayloads.SearchReplyMaxTokens, ct)
                .ConfigureAwait(false);
            return RegistrationReplies.Parse(word);
        }
        catch (ModelException)
        {
            return RegistrationReply.Other;
        }
    }

    /// <summary>The assistant's character written from what the person described (« quelqu'un de patient qui explique simplement »),
    /// by Gemma (<c>ONBOARDING_CHARACTER_PROMPT</c>); null when the prompt is empty, the model failed or said nothing.</summary>
    public async Task<string?> WriteCharacterAsync(string described, CancellationToken ct)
    {
        if (settings.OnboardingCharacterPrompt.Trim().Length == 0) return null;
        try
        {
            var text = await GemmaLineAsync(settings.OnboardingCharacterPrompt, described, CharacterMaxTokens, ct).ConfigureAwait(false);
            text = text.Trim().Trim('"', '«', '»', ' ');
            return text.Length < 12 ? null : text;
        }
        catch (ModelException)
        {
            return null;
        }
    }

    private const int CharacterMaxTokens = 120;

    /// <summary>The first name in a spoken reply: plain cases by themselves, the rest by Gemma
    /// (<c>REGISTRATION_NAME_PROMPT</c>); null when none was heard or the model failed.</summary>
    public async Task<string?> ExtractFirstNameAsync(string reply, CancellationToken ct)
    {
        if (NameExtraction.Quick(reply) is { } quick) return quick;
        try
        {
            var line = await GemmaLineAsync(settings.RegistrationNamePrompt, reply, ChatPayloads.SearchReplyMaxTokens, ct)
                .ConfigureAwait(false);
            return NameExtraction.Parse(line);
        }
        catch (ModelException)
        {
            return null;
        }
    }

    /// <summary>The identification if it is ready within <see cref="_speakerGrace"/> of <paramref name="graceFrom"/>,
    /// otherwise an unknown speaker with the error "timeout" (the work finishes in the background and is dropped).</summary>
    private async Task<SpeakerResult> AwaitSpeakerAsync(Task<SpeakerResult> task, long graceFrom, long started, CancellationToken ct)
    {
        var remaining = _speakerGrace - Time.GetElapsedTime(graceFrom);
        if (!task.IsCompleted && remaining > TimeSpan.Zero)
            await Task.WhenAny(task, Task.Delay(remaining, ct)).ConfigureAwait(false);
        if (task.IsCompletedSuccessfully) return task.Result;
        if (task.IsFaulted)
            return new SpeakerResult(null, null, null, MsSince(started), Error: task.Exception!.GetBaseException().Message);
        return new SpeakerResult(null, null, null, MsSince(started), Error: "timeout");
    }

    /// <summary>Transcribes a recording of a question the way answers do: Whisper when asked for and configured,
    /// else Gemma from the audio. Started early (a barge-in, a hands-free pause), its task can go in
    /// <see cref="AnswerRequest.Transcript"/>.</summary>
    public Task<CompletionResult> TranscribeQuestionAsync(byte[] wav, bool useWhisper, CancellationToken ct) =>
        useWhisper && whisper is not null
            ? whisper.TranscribeAsync(wav, ct)
            : client.CompleteAsync(
                ChatPayloads.Audio(settings.LiteLlmModel, Convert.ToBase64String(wav), settings.TranscribePrompt, stream: false,
                    settings.TranscribeTemperature), ct);

    /// <summary>Whether Whisper is configured (an early transcript can use it).</summary>
    public bool WhisperAvailable => whisper is not null;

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

    /// <summary>The prompt with what is known of the person speaking (their sex, card and since when they are served), when a
    /// persona with a name is given.</summary>
    private string AppendPerson(string system, Persona? person, DateTimeOffset now) =>
        SpeakerPrompts.About(person, settings, now) is { Length: > 0 } about ? $"{system} {about}" : system;

    /// <summary>The continuation's system prompt: the answer prompt with the relay instructions and the
    /// speaker context (the name as context, never greeted — only the opener greets).</summary>
    private (string System, string Full) ContinuationSystem(Style style, string? speakerName, Persona persona, string question)
    {
        var answerSystem = SpeakerPrompts.WithAssistant(settings.AnswerTextPrompt, settings, PersonalQuestions.IsAboutUser(question), persona.Assistant);
        var system = style.Expressive ? $"{answerSystem} {settings.ExpressivePrompt}" : answerSystem;
        if (style.Tone is { } tone) system = $"{system} {tone}";
        system = AppendPerson(SpeakerPrompts.Apply(system, speakerName, greet: false, settings), persona, Time.GetUtcNow());
        return (system, $"{system} {settings.ContinuePrompt}");
    }

    /// <summary>Reads the speculation opened before the opener existed: ContinuationFilter(alreadySaid:)
    /// drops any overlap with the spoken opener. Its first token is timed from when its request opened,
    /// so the stats show the real wait.</summary>
    private async IAsyncEnumerable<string> SpeculatedAsync(
        Speculation spec, AnswerStats stats, MemorySink memories,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (spec.Stream.Memories is { Count: > 0 } m) memories.Pending = m;
        memories.AddCreated(spec.Stream.CreatedNotebooks);
        var first = true;
        await foreach (var d in spec.DeltasAsync(memories.AddCreated, ct).ConfigureAwait(false))
        {
            if (first)
            {
                stats.ContinueFirstTokenMs = MsSince(spec.OpenedAt);
                first = false;
            }
            yield return d;
        }
        stats.ContinueMs = MsSince(spec.OpenedAt);
    }

    /// <summary>Streams CONTINUE_MODEL's continuation of the spoken opener (raw deltas).
    /// Failures end the continuation quietly: the answer stays with the opener.</summary>
    private async IAsyncEnumerable<string> ContinuationAsync(
        string question, string opener, Style style, string? speakerName, Persona persona, IReadOnlyList<ConversationTurn> history,
        AnswerStats stats, MemorySink memories, string? fastModel, [EnumeratorCancellation] CancellationToken ct)
    {
        var (_, fullSystem) = ContinuationSystem(style, speakerName, persona, question);
        JsonObject Payload(string model) => ChatPayloads.Continuation(
            model, fullSystem, question, opener, settings.ContinueReasoningEffort, history);
        var t0 = Time.GetTimestamp();
        var headers = memories.HeadersFor(question);
        // The fast route first (Rapide); any failure to open it falls back to CONTINUE_MODEL.
        var stream = fastModel is null ? null : await TryOpenAsync(Payload(fastModel), headers, ct).ConfigureAwait(false);
        stream ??= await TryOpenAsync(Payload(settings.ContinueModel), headers, ct).ConfigureAwait(false);
        if (stream is null) yield break;
        await foreach (var delta in StreamContinuationAsync(stream, t0, stats, memories, ct).ConfigureAwait(false))
            yield return delta;
    }

    /// <summary>The continuation after a confirmed search: the search's results go to the model
    /// as an earlier <c>web_search</c> call, with the date and the search hint; no tool offered.</summary>
    private async IAsyncEnumerable<string> SearchContinuationAsync(
        string question, string opener, Style style, string? speakerName, Persona persona, string query, SearchOutcome outcome,
        BrowseResult browsed, IReadOnlyList<ConversationTurn> history, AnswerStats stats, MemorySink memories,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var (_, fullSystem) = ContinuationSystem(style, speakerName, persona, question);
        // The opener goes in the system prompt, not as an earlier assistant turn: in that
        // layout the relay model keeps announcing instead of using the results.
        var system = $"{fullSystem} {settings.WebSearchPrompt} {FrenchDates.Sentence(Today)} " +
                 $"L'introduction déjà dite à voix haute est : « {opener} » Écris seulement la suite.";
        var screenshots = settings.BrowseScreenshots
            ? browsed.Pages.Where(p => p.Screenshot is { Length: > 0 }).TakeLast(BrowseLimits.MaxScreenshots).Select(p => p.Screenshot!).ToList()
            : null;
        var payload = ChatPayloads.SearchContinuation(settings.ContinueModel, system, question + DefaultPrompts.WebSearchHint,
            query, outcome.Text + PageText.ForAnswer(browsed.Pages, settings.BrowseMaxChars), settings.ContinueReasoningEffort,
            history, screenshots);
        await foreach (var delta in StreamContinuationAsync(payload, memories.HeadersFor(question), stats, memories, ct).ConfigureAwait(false))
            yield return delta;
    }

    /// <summary>The relay model says the notebook's (cleaned) answer, continuing the start line already spoken.</summary>
    private async IAsyncEnumerable<string> NotebookContinuationAsync(
        string question, string opener, string notebook, string notebookAnswer, Style style, string? speakerName, Persona persona,
        IReadOnlyList<ConversationTurn> history, AnswerStats stats, MemorySink memories, [EnumeratorCancellation] CancellationToken ct)
    {
        var (system, _) = ContinuationSystem(style, speakerName, persona, question);
        system = $"{system} {settings.NotebookAnswerPrompt.Replace("{notebook}", notebook)} {FrenchDates.Sentence(Today)}";
        var payload = ChatPayloads.Continuation(settings.ContinueModel, system, NotebookUserMessage(question, notebookAnswer), opener,
            settings.ContinueReasoningEffort, history);
        await foreach (var delta in StreamContinuationAsync(payload, memories.HeadersFor(question), stats, memories, ct).ConfigureAwait(false))
            yield return delta;
    }

    /// <summary>Streams one continuation request's raw deltas; failures end it quietly.</summary>
    private async IAsyncEnumerable<string> StreamContinuationAsync(
        JsonObject payload, IReadOnlyDictionary<string, string>? headers, AnswerStats stats, MemorySink memories,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var t0 = Time.GetTimestamp();
        var stream = await TryOpenAsync(payload, headers, ct).ConfigureAwait(false);
        if (stream is null) yield break;
        await foreach (var delta in StreamContinuationAsync(stream, t0, stats, memories, ct).ConfigureAwait(false))
            yield return delta;
    }

    /// <summary>Reads an already-open continuation stream (the speculation), timing its first token from
    /// <paramref name="t0"/> — when its request opened; failures end it quietly.</summary>
    private async IAsyncEnumerable<string> StreamContinuationAsync(
        ChatStream stream, long t0, AnswerStats stats, MemorySink memories,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (stream.Memories.Count > 0) memories.Pending = stream.Memories;
        memories.AddCreated(stream.CreatedNotebooks);
        await using (stream.ConfigureAwait(false))
        {
            var e = stream.ReadAsync(ct).GetAsyncEnumerator(ct);
            try
            {
                while (await TryMoveNextAsync(e, ct).ConfigureAwait(false))
                {
                    if (e.Current.Created is { } created) memories.AddCreated(created);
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

    private async Task<ChatStream?> TryOpenAsync(JsonObject payload, IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        try
        {
            return await client.OpenStreamAsync(payload, ct, headers).ConfigureAwait(false);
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
