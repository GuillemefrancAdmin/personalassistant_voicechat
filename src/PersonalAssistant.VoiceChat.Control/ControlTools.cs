using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Control;

/// <summary>The tools an agent calls. Each one logs a line and maps refusals to an MCP error whose
/// message the agent sees.</summary>
[McpServerToolType]
public sealed class ControlTools(IAssistantController app, ControlEventLog events, ControlLog log)
{
    /// <summary>Largest WAV accepted (60 s of 48 kHz stereo float is about 23 MB).</summary>
    public const int MaxWavBytes = 32 * 1024 * 1024;
    public const int DefaultTimeoutS = 120;

    /// <summary>The arguments <c>set_options</c> accepts, in its parameter order.</summary>
    public static readonly IReadOnlyList<string> OptionNames =
    [
        "mode", "speak", "relay", "web_search", "conversation", "recognize_speakers", "expressive",
        "chunking", "voice", "live", "hands_free", "face", "listening",
    ];

    [McpServerTool(Name = "get_state", ReadOnly = true)]
    [Description("Current state of the voice assistant: mode, options, voice and voices offered, hands-free listening state (off / listening / speech), whether an answer is being generated or spoken, the pending web search, conversation turns, last error.")]
    public Task<ControlState> GetState(CancellationToken ct) => Run("get_state", () => app.GetStateAsync(ct));

    [McpServerTool(Name = "set_options")]
    [Description("Change options exactly as in the window (remembered between runs). Give only those to change. All are checked first: on an invalid value nothing changes. Returns the new state.")]
    public Task<ControlState> SetOptions(
        [Description("\"transcribe\" (Transcrire) or \"answer\" (Répondre). Refused while an answer is in progress.")] string? mode = null,
        [Description("Read answers aloud.")] bool? speak = null,
        [Description("Relay: Gemma opens, the stronger model writes the answer.")] bool? relay = null,
        [Description("Offer web searches (relay only).")] bool? web_search = null,
        [Description("Keep earlier turns as context (Conversation).")] bool? conversation = null,
        [Description("Recognise enrolled voices.")] bool? recognize_speakers = null,
        [Description("Sound tags (laughs, sighs).")] bool? expressive = null,
        [Description("How answers are cut for the voice: one of the state's chunking_options.")] string? chunking = null,
        [Description("Voice id or name from the state's voices.")] string? voice = null,
        [Description("Live preview while recording (Transcrire).")] bool? live = null,
        [Description("Hands-free mode (voice detection).")] bool? hands_free = null,
        [Description("Animated face in the record card (off: the level waveform).")] bool? face = null,
        [Description("Start (true) or stop (false) hands-free listening; opens or closes the microphone.")] bool? listening = null,
        RequestContext<CallToolRequestParams>? request = null,
        CancellationToken ct = default)
    {
        // The SDK binds known arguments and drops the rest: refuse an unknown name instead of
        // ignoring it, so a typo (« web-search ») is not taken for a change.
        var unknown = request?.Params?.Arguments?.Keys.FirstOrDefault(k => !OptionNames.Contains(k));
        if (unknown is not null)
            throw new McpException($"option \"{unknown}\" is not known: use {string.Join(", ", OptionNames)}.");
        PipelineMode? parsedMode = mode?.Trim().ToLowerInvariant() switch
        {
            null => null,
            "transcribe" or "transcrire" => PipelineMode.Transcribe,
            "answer" or "répondre" or "repondre" => PipelineMode.Answer,
            _ => throw new McpException($"mode \"{mode}\" is not valid: use \"transcribe\" or \"answer\"."),
        };
        var options = new ControlOptions
        {
            Mode = parsedMode, Speak = speak, Relay = relay, WebSearch = web_search, Conversation = conversation,
            RecognizeSpeakers = recognize_speakers, Expressive = expressive, Chunking = chunking, Voice = voice,
            Live = live, HandsFree = hands_free, Face = face, Listening = listening,
        };
        return Run("set_options", () => app.SetOptionsAsync(options, ct));
    }

    [McpServerTool(Name = "ask_text")]
    [Description("Ask a question as text (Répondre mode). It is answered like a spoken question (relay, web search and its « oui » / « non » confirmation, conversation, reading aloud, history), without transcription. Replaces a question in progress. With wait=true, returns once the answer is done, with the answer and its stats.")]
    public async Task<object> AskText(
        [Description("The question, or a reply such as « oui » to a proposed search.")] string question,
        [Description("Wait for the answer to finish.")] bool wait = false,
        [Description("Longest wait in seconds (default 120).")] int timeout_s = DefaultTimeoutS,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(question)) throw new McpException("question is empty.");
        var ticket = await Run($"ask_text \"{Shorten(question)}\"", () => app.AskTextAsync(question.Trim(), ct)).ConfigureAwait(false);
        return await Outcome(ticket, wait, timeout_s, ct).ConfigureAwait(false);
    }

    [McpServerTool(Name = "ask_audio")]
    [Description("Send a WAV file (PCM 16-bit or float 32-bit, mono or stereo, 16 kHz or more, at most 60 s). as=\"recording\": processed like a push-to-record recording in the current mode. as=\"microphone\": played in real time into the voice detection in place of the microphone (hands-free listening must be on), so speech start, pause, barge-in and dropped bursts behave as with a person; the real microphone is ignored meanwhile.")]
    public async Task<object> AskAudio(
        [Description("Path of a WAV file on this PC.")] string? path = null,
        [Description("The WAV file, base64-encoded (instead of path).")] string? wav_base64 = null,
        [Description("\"recording\" (default) or \"microphone\".")] string @as = "recording",
        [Description("Wait for the answer (or transcript) to finish.")] bool wait = false,
        [Description("Longest wait in seconds (default 120).")] int timeout_s = DefaultTimeoutS,
        CancellationToken ct = default)
    {
        var injection = @as.Trim().ToLowerInvariant() switch
        {
            "recording" => AudioInjection.Recording,
            "microphone" or "mic" => AudioInjection.Microphone,
            _ => throw new McpException($"as \"{@as}\" is not valid: use \"recording\" or \"microphone\"."),
        };
        var wav = await ReadWav(path, wav_base64, ct).ConfigureAwait(false);
        var ticket = await Run($"ask_audio {injection} {wav.Length} bytes", () => app.AskAudioAsync(wav, injection, ct)).ConfigureAwait(false);
        return await Outcome(ticket, wait, timeout_s, ct).ConfigureAwait(false);
    }

    [McpServerTool(Name = "stop")]
    [Description("Stop everything, like Arrêter / Escape: the voice, the answer being generated, a recording in progress and hands-free listening.")]
    public Task<ControlState> Stop(CancellationToken ct) => Run("stop", () => app.StopAsync(ct));

    [McpServerTool(Name = "new_conversation")]
    [Description("Start a new saved conversation, like the « Nouvelle conversation » button: later questions go to it with no earlier context; the earlier conversation stays saved.")]
    public Task<ControlState> NewConversation(CancellationToken ct) => Run("new_conversation", () => app.NewConversationAsync(ct));

    [McpServerTool(Name = "get_history", ReadOnly = true)]
    [Description("The current conversation: its id and title, and its entries newest first: question (or transcript), answer as shown, search lines, turn number, speaker, whether it came from this control point, stats, and whether the question and answer audio were saved.")]
    public Task<HistoryPage> GetHistory(
        [Description("Most entries to return (default 20).")] int limit = 20, CancellationToken ct = default) =>
        Run("get_history", () => app.GetHistoryAsync(Math.Clamp(limit, 1, 500), ct));

    [McpServerTool(Name = "list_conversations", ReadOnly = true)]
    [Description("The saved conversations, most recently used first: id, title, last-used time, number of exchanges, and whether it is the current one.")]
    public Task<IReadOnlyList<ConversationInfo>> ListConversations(CancellationToken ct = default) =>
        Run("list_conversations", () => app.ListConversationsAsync(ct));

    [McpServerTool(Name = "get_events", ReadOnly = true)]
    [Description("Live events after a sequence number: question, answer_text, search_proposed, search_started, speaker, completed (with stats), failed, voice_started, voice_stopped, listening, speech_started, speech_confirmed, speech_ended, speech_dropped, error. With none yet, waits up to wait_ms. Pass the returned last_seq next time. missed=true: older events were dropped.")]
    public async Task<EventPage> GetEvents(
        [Description("Return events after this number (0 = the oldest kept).")] long after_seq = 0,
        [Description("Wait this long for a new event when there is none (ms, at most 30000).")] int wait_ms = 0,
        [Description("Most events to return (at most 500).")] int max = 200,
        CancellationToken ct = default) =>
        await events.ReadAsync(after_seq, wait_ms, max, ct).ConfigureAwait(false);

    private async Task<T> Run<T>(string call, Func<Task<T>> action)
    {
        log.Write($"[control] {call}");
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (ControlException e)
        {
            log.Write($"[control] {call} refused: {e.Message}");
            throw new McpException(e.Message);
        }
    }

    private static async Task<object> Outcome(QuestionTicket ticket, bool wait, int timeoutS, CancellationToken ct)
    {
        if (!wait) return new { id = ticket.Id, status = "submitted" };
        var timeout = Task.Delay(TimeSpan.FromSeconds(Math.Clamp(timeoutS, 1, 600)), ct);
        if (await Task.WhenAny(ticket.Completion, timeout).ConfigureAwait(false) != ticket.Completion)
        {
            ct.ThrowIfCancellationRequested();
            return new { id = ticket.Id, status = "running" };
        }
        return await ticket.Completion.ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadWav(string? path, string? base64, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path) == string.IsNullOrWhiteSpace(base64))
            throw new McpException("Give exactly one of path or wav_base64.");
        if (base64 is { Length: > 0 })
        {
            try
            {
                var bytes = Convert.FromBase64String(base64);
                return bytes.Length <= MaxWavBytes ? bytes : throw new McpException("The WAV file is too large (at most 60 s).");
            }
            catch (FormatException)
            {
                throw new McpException("wav_base64 is not valid base64.");
            }
        }
        var file = new FileInfo(path!);
        if (!file.Exists) throw new McpException($"No file at {path}.");
        if (file.Length > MaxWavBytes) throw new McpException("The WAV file is too large (at most 60 s).");
        return await File.ReadAllBytesAsync(file.FullName, ct).ConfigureAwait(false);
    }

    private static string Shorten(string s) => s.Length <= 60 ? s : s[..57] + "...";
}
