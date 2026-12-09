using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Onboarding;
using PersonalAssistant.VoiceChat.Core.Presentation;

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
        "chunking", "reactivity", "voice", "live", "hands_free", "face", "listening", "face_model", "side_view", "tools_window", "side_bar", "history_pane",
        "cite_memory", "browse_pages", "auto_search", "show_web_view", "notebooks", "voice_commands", "transcription", "voices_url", "acknowledge", "minimize_to_tray",
        "offer_profiles", "new_voice_mode", "startup_greeting", "voice_display", "voice_display_color", "nudges", "scheduled_tasks", "archive_conversations", "voice_emotion", "auto_update",
        "assistant_name", "assistant_sex", "assistant_character", "tutoiement", "theme", "microphone", "settings_window", "settings_page", "projects_root",
    ];

    /// <summary>The pages of Réglages <c>settings_page</c> accepts.</summary>
    public static readonly IReadOnlyList<string> SettingsPages = ["listening", "answer", "web", "appearance", "updates"];

    /// <summary>The side bar views <c>side_view</c> accepts.</summary>
    public static readonly IReadOnlyList<string> SideViews = ["conversations", "assistant", "settings", "voices", "server", "diagnostics", "tasks", "journal", "about"];

    /// <summary>Recordings <c>enroll_speaker</c> needs, as the window's three sentences.</summary>
    public const int EnrollRecordings = 3;

    [McpServerTool(Name = "get_state", ReadOnly = true)]
    [Description("Current state of the voice assistant: mode, options, voice and voices offered, hands-free listening state (off / listening / speech), whether an answer is being generated or spoken, the pending web search, conversation turns, last error, face model, side bar view (side_view, the last chosen; main_side_view is the side bar's and tools_view the Outils window's) with tools_window_open, side bar and history pane shown, head turn, replay and enrolment in progress, number of recognised voices, reactivity (\"rapide\", \"equilibre\" or \"qualite\") with reactivity_options, cite_memory, auto_search, show_web_view, notebooks with notebooks_available (notebooks_status says why not), notebook_titles and pending_notebook (a question waiting for the user to name a notebook), web_view (visible, title, url of the panel showing the page being read, and expanded when it fills the window), and browse_pages with whether the browser is available (browser_status says why not), voice_commands with whether the command model is available (command_model_status says why not), transcription (\"whisper\" or \"gemma\") with whisper_available, paused (the spoken answer is paused), asleep, version (the app version), auto_update, update_ready (the version ready to install, or null), update_last_check, update_status (« À jour », « Version x.y.z prête », the error, or why checks are off), update_installing, notebooks_auth (\"ok\", \"expired\" when a Google sign-in is needed, or \"signing_in\"), setup (« Mise en route »: open, step, steps, done), last_crash (the latest crash in this run: time, summary, fatal, report; read it with get_crash_report), whats_new (the version and its changelog lines while the « Nouveautés » banner shows after an update, else null), suggestions (the sample questions an empty conversation shows in Répondre mode, empty otherwise: ask one with ask_text, as a click does), and project state: projectsRoot, currentProject (id, name, folder or null), projectNamePending and pendingProjectConversationId.")]
    public Task<ControlState> GetState(CancellationToken ct) => Run("get_state", () => app.GetStateAsync(ct));

    [McpServerTool(Name = "set_options")]
    [Description("Change options exactly as in the window (remembered between runs). Give only those to change. All are checked first: on an invalid value nothing changes. Returns the new state. Options that belong to each person (voice, chunking, reactivity, expressive, relay, web_search, browse_pages, auto_search, cite_memory, conversation, acknowledge, transcription, face, face_model, voice_display, voice_display_color) change the active profile's settings only (see get_state's active_profile_id and set_active_profile); the others are shared by the computer.")]
    public Task<ControlState> SetOptions(
        [Description("\"transcribe\" (Transcrire) or \"answer\" (Répondre). Refused while an answer is in progress.")] string? mode = null,
        [Description("Read answers aloud.")] bool? speak = null,
        [Description("Relay: Gemma opens, the stronger model writes the answer.")] bool? relay = null,
        [Description("Offer web searches (relay only).")] bool? web_search = null,
        [Description("Keep earlier turns as context (Conversation).")] bool? conversation = null,
        [Description("Recognise enrolled voices.")] bool? recognize_speakers = null,
        [Description("Sound tags (laughs, sighs).")] bool? expressive = null,
        [Description("How answers are cut for the voice: one of the state's chunking_options.")] string? chunking = null,
        [Description("« Réactivité »: how eager the answer pipeline is for speed — \"rapide\", \"equilibre\" (default) or \"qualite\"; one of the state's reactivity_options.")] string? reactivity = null,
        [Description("Voice id or name from the state's voices.")] string? voice = null,
        [Description("Live preview while recording (Transcrire).")] bool? live = null,
        [Description("Hands-free mode (voice detection).")] bool? hands_free = null,
        [Description("Animated face in the record card: true chooses voice_display \"face\", false chooses \"waveform\". A voice_display given with it wins.")] bool? face = null,
        [Description("Start (true) or stop (false) hands-free listening; opens or closes the microphone.")] bool? listening = null,
        [Description("Face model: \"female\" or \"male\" (built-in heads), or the full path of a .vrm or .glb avatar file on this PC. A file that cannot be used is refused with its reason.")] string? face_model = null,
        [Description("What the side bar shows: \"conversations\", \"assistant\" (its name, character, tu/vous, phrases, voice, face, way of answering), \"settings\", \"voices\", \"server\", \"diagnostics\", \"tasks\", \"journal\" (the app log) or \"about\" (« À propos »: version, licence, components, changelog). \"settings\" opens the « Réglages » window on its last page (like settings_window true) and leaves the side bar as it is. The last four open the « Outils » window on that tool (tools_view in get_state) and leave the side bar as it is; the others show that view in the side bar and open it (main_side_view in get_state; side_view reports the last one chosen).")] string? side_view = null,
        [Description("Open or activate (true) or close (false) the « Outils » window (Serveur, Vérifications, Journal, mises à jour, redémarrage), a separate window over the main one; it needs the main window to be shown. get_state reports tools_window_open and tools_view; events tools_window_opened and tools_window_closed. Repeating the current state changes nothing.")] bool? tools_window = null,
        [Description("Show (true) or hide (false) the side bar.")] bool? side_bar = null,
        [Description("Show (true) or hide (false) the conversation history pane on the right.")] bool? history_pane = null,
        [Description("« Lire les pages web »: after a confirmed search (or when the user names a site), open the result pages in a headless Edge, read and see them, and follow a few links, then answer from them. Needs web search, relay and an installed Edge or Chrome.")] bool? browse_pages = null,
        [Description("« Recherche automatique »: when a search is needed, run it at once (the assistant says it is looking, then answers from the results) instead of asking « oui / non » first. Off: the search is proposed and waits for the reply. Needs web search and relay.")] bool? auto_search = null,
        [Description("« Afficher la page web »: show the web view panel (bottom of the right pane) with the page the headless browser is reading, live. Needs « Lire les pages web ».")] bool? show_web_view = null,
        [Description("« Carnets NotebookLM »: a question that refers to the user's NotebookLM notebooks (« mon carnet sur… », « regarde dans mes carnets ») is answered from the notebook through the proxy (relay only; 25 to 90 s, announced and with wait lines). See get_state's notebooks_available and notebook_titles.")] bool? notebooks = null,
        [Description("« Commandes vocales »: short spoken French commands (« pause », « continue », « stop », « voix suivante »…) recognized on the PC and run at once, without Gemma. Off: every recording goes to Gemma.")] bool? voice_commands = null,
        [Description("« Citer la mémoire »: ask the LiteLLM proxy to tag the long-term memories (Mem0) it gives the model, and the model to end each sentence relying on one with its tag ([M1]). Off: memories are still listed, untagged.")] bool? cite_memory = null,
        [Description("« Réduire dans la zone de notification »: minimizing or closing the window hides it to the notification area (next to the clock) and the assistant keeps listening and answering; the app then ends only with `quit` or the icon's « Quitter ». Off: minimizing leaves a taskbar button and closing quits. Remembered; on by default.")] bool? minimize_to_tray = null,
        [Description("« Accusé de réception »: when a hands-free question is submitted, a short spoken reaction (« Mm. », « Alors… », « Voyons. »…, in the selected voice, never the same twice in a row) plays at once, before the answer's first word. Not played for voice commands, push-to-record or text questions. Needs reading aloud and Répondre mode. Remembered; on by default.")] bool? acknowledge = null,
        [Description("« Transcription »: who turns recordings into text, \"whisper\" (Whisper large-v3-turbo through faster-whisper: the transcript in Transcrire, the question in Répondre; Gemma still writes the answer) or \"gemma\" (Gemma 4 E4B, as before). Whisper needs WHISPER_URL (state's whisper_available); without it Gemma transcribes.")] string? transcription = null,
        [Description("The address the voice list is read from: the LiteLLM proxy's root by default (it serves /v1/audio/voices like the speech), or another one such as Voice Studio's own, e.g. \"http://100.105.126.85:3900\": an absolute http(s) URL. Remembered; takes effect at the next refresh_voices. An empty or malformed value is refused.")] string? voices_url = null,
        [Description("« Proposer un profil aux nouvelles voix »: after answering a question from a voice that is not recognised, the assistant gets to know that person aloud, as new_voice_mode says. Off: never. Shared by the whole computer, remembered; on by default.")] bool? offer_profiles = null,
        [Description("« Accueil d'une nouvelle voix », one of the state's new_voice_mode_options: \"ask_name\" (default: the assistant asks « Comment t'appelles-tu ? » right away, confirms the name and makes the voice print from what the person said, no sentences to read; each new voice is asked once per session) or \"sentences\" (it offers « Veux-tu créer un profil ? », then the person reads three sentences; once per session). Case and spaces ignored. Shared by the computer, remembered.")] string? new_voice_mode = null,
        [Description("« Saluer au démarrage »: when the app has started, the assistant says a short introduction (« Bonsoir, je suis Georges. J'attends tes questions. ») that invites the person to talk, so the first reply identifies them. Not said after a restart. Shared by the whole computer, remembered; on by default.")] bool? startup_greeting = null,
        [Description("« Affichage de la voix »: what the record card shows, one of the state's voice_display_options: \"face\" (the 3D head), \"eye\" (a glowing lens), \"orb\" (a sphere of light), \"ring\" (a ring of bars) or \"waveform\" (the level waveform). Case and spaces ignored; the French names (Visage, Œil, Orbe, Anneau, Onde) work too. Belongs to the active person, applies at once and is remembered.")] string? voice_display = null,
        [Description("The colour of the \"eye\", \"orb\" and \"ring\" displays, one of the state's voice_display_color_options: \"auto\" (each style's own: warm amber eye, blue-violet orb, orange-magenta ring), \"red\", \"amber\", \"blue\", \"violet\" or \"green\". Belongs to the active person, applies at once and is remembered.")] string? voice_display_color = null,
        [Description("« Relances »: the assistant invites the user to talk 60, 120 and 180 s after launch while nobody has spoken, and after 10 minutes of silence (twice at most, then it waits). Shared by the computer, remembered; on by default. get_state reports next_nudge_seconds.")] bool? nudges = null,
        [Description("« Tâches programmées »: the assistant runs its scheduled tasks (the nightly memory check and the user's instructions: see list_tasks) at their time while the app runs, once the app is quiet; a time passed while the app was closed is caught up once at start. Off: nothing runs and the times that pass are skipped. Shared by the computer, remembered; on by default. get_state reports scheduled_tasks, task_count, next_task, next_task_at and running_task.")] bool? scheduled_tasks = null,
        [Description("« Archiver après 24 h » (under the conversation list): a conversation without a new exchange for 24 h is listed in the folded « Archives » group at the bottom of the list instead of under its date; the current conversation and « Tâches » never are. Archived ones still open and delete as usual; nothing is moved on disk. Shared by the computer, remembered; on by default. list_conversations reports archived.")] bool? archive_conversations = null,
        [Description("« Émotion de la voix »: the model chooses each conversation's tone (neutre, calme, joyeux, enthousiaste, compatissant, serieux) at the start of its first answer, before any sound, and keeps it unless the mood clearly changes; the voice follows it: the tone's variant of the voice in Voice Studio (a voice named « <voix> - <émotion> ») when there is one, the speaking speed and the wording in every case. Only for answers read aloud. Belongs to the active person, applies at once and is remembered; on by default. get_state reports voice_emotion and emotion (the current conversation's), the event emotion_changed follows it, and get_history gives each answer's emotion.")] bool? voice_emotion = null,
        [Description("« Vérifier les mises à jour »: look for a newer version published on GitHub 1 minute after start and every UPDATE_CHECK_HOURS, download and verify it (get_state: update_ready, update_status; event update_available). Nothing is installed without install_update or « Mettre à jour ». Shared by the computer, remembered; on by default. Has no effect without GITHUB_UPDATE_TOKEN.")] bool? auto_update = null,
        [Description("The assistant's first name for the active person (Assistant › Identité): what it answers to and says when asked, in every answer prompt. Empty: back to the computer's (the guest's choice, else ASSISTANT_NAME). Belongs to the active person, applies at once and is remembered; with nobody recognised it is the computer's value, which people who chose none follow.")] string? assistant_name = null,
        [Description("The assistant's sex for the active person, \"homme\" or \"femme\" (« un homme », « une femme » work too): it speaks of itself with the matching French agreement (« je suis ravi » / « ravie »). Does not change the voice or the face. Belongs to the active person, applies at once and is remembered.")] string? assistant_sex = null,
        [Description("The assistant's character for the active person: its personality, tone and way of speaking, written as an instruction ({nom} becomes its name). An empty text means no character. Belongs to the active person, applies at once and is remembered.")] string? assistant_character = null,
        [Description("« Tutoyer »: the assistant says « tu » to the active person (true) or « vous » (false). Belongs to the active person, applies at once and is remembered.")] bool? tutoiement = null,
        [Description("« Thème » (Réglages › Apparence): \"system\" (follows the Windows app mode, default), \"dark\" or \"light\"; one of the state's theme_options. Applies at once to every window, shared by the computer and remembered. get_state reports theme and theme_applied (what is shown now).")] string? theme = null,
        [Description("« Micro » (Réglages › Écoute): \"default\" (the Windows default capture device) or the id of a device from the state's microphones (its exact name works too). Recording, hands-free listening, command training and enrolment use it; hands-free listening that is on moves to it at once. Shared by the computer and remembered. An unknown device is refused with the known ones. get_state reports microphone, microphones and microphone_missing (the chosen device is unplugged: the default is used meanwhile).")] string? microphone = null,
        [Description("Open or activate (true) or close (false) the « Réglages » window (the options, a page per group), a separate window over the main one; it needs the main window to be shown. get_state reports settings_window_open and settings_page; events settings_window_opened and settings_window_closed. Repeating the current state changes nothing.")] bool? settings_window = null,
        [Description("Open Réglages on that page: \"listening\" (Écoute), \"answer\" (Réponse), \"web\", \"appearance\" (Apparence) or \"updates\" (Mises à jour). The page is kept while the app runs; event settings_page_changed when it changes. With settings_window false the page is chosen and the window closed.")] string? settings_page = null,
        [Description("Existing absolute directory for new conversation projects, or an empty string to unset it. get_state reports the remembered root as projectsRoot.")] string? projects_root = null,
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
        var reactivityId = reactivity?.Trim().ToLowerInvariant();
        if (reactivityId is not null && !Reactif.IsKnown(reactivityId))
            throw new McpException($"reactivity \"{reactivity}\" is not valid: use one of {string.Join(", ", Reactif.All.Select(c => c.Id))}.");
        var voicesUrl = voices_url is null ? null : AppSettings.NormalizeUrl(voices_url)
            ?? throw new McpException($"voices_url \"{voices_url}\" is not valid: use an absolute http(s) address such as http://localaitools:3900.");
        var view = side_view?.Trim().ToLowerInvariant();
        if (view is not null && !SideViews.Contains(view))
            throw new McpException($"side_view \"{side_view}\" is not valid: use {string.Join(", ", SideViews)}.");
        var displayStyle = voice_display is null ? null : VoiceDisplays.Parse(voice_display)
            ?? throw new McpException($"voice_display \"{voice_display}\" is not valid: use one of {string.Join(", ", VoiceDisplays.Ids)}.");
        var displayColor = voice_display_color is null ? null : VoiceDisplayColors.Parse(voice_display_color)
            ?? throw new McpException($"voice_display_color \"{voice_display_color}\" is not valid: use one of {string.Join(", ", VoiceDisplayColors.Ids)}.");
        var themeChoice = theme is null ? null : ThemeChoices.Parse(theme)
            ?? throw new McpException($"theme \"{theme}\" is not valid: use one of {string.Join(", ", ThemeChoices.Ids)}.");
        var assistantSex = assistant_sex is null ? null : Sexes.Parse(assistant_sex)
            ?? throw new McpException($"assistant_sex \"{assistant_sex}\" is not valid: use \"{Sexes.Man}\" or \"{Sexes.Woman}\".");
        var newVoiceMode = new_voice_mode is null ? null : NewVoiceModes.Normalize(new_voice_mode)
            ?? throw new McpException($"new_voice_mode \"{new_voice_mode}\" is not valid: use one of {string.Join(", ", NewVoiceModes.All.Select(m => m.Id))}.");
        var transcriber = transcription?.Trim().ToLowerInvariant();
        if (transcriber is not null && !Transcribers.IsKnown(transcriber))
            throw new McpException($"transcription \"{transcription}\" is not valid: use \"whisper\" or \"gemma\".");
        var page = settings_page?.Trim().ToLowerInvariant();
        if (page is not null && !SettingsPages.Contains(page))
            throw new McpException($"settings_page \"{settings_page}\" is not valid: use {string.Join(", ", SettingsPages)}.");
        if (microphone is not null && string.IsNullOrWhiteSpace(microphone))
            throw new McpException("microphone is empty: use \"default\" or a device id from get_state's microphones.");
        if (face_model is not null && string.IsNullOrWhiteSpace(face_model))
            throw new McpException("face_model is empty: use \"female\", \"male\" or a file path.");
        var options = new ControlOptions
        {
            Mode = parsedMode, Speak = speak, Relay = relay, WebSearch = web_search, Conversation = conversation,
            RecognizeSpeakers = recognize_speakers, Expressive = expressive, Chunking = chunking, Reactivity = reactivityId, Voice = voice,
            Live = live, HandsFree = hands_free, Face = face, Listening = listening,
            FaceModel = face_model?.Trim(), SideView = view, ToolsWindow = tools_window, SideBar = side_bar, HistoryPane = history_pane,
            CiteMemory = cite_memory, MinimizeToTray = minimize_to_tray, Acknowledge = acknowledge, BrowsePages = browse_pages, AutoSearch = auto_search, ShowWebView = show_web_view, Notebooks = notebooks,
            VoiceCommands = voice_commands, Transcription = transcriber, VoicesUrl = voicesUrl,
            OfferProfiles = offer_profiles, NewVoiceMode = newVoiceMode, StartupGreeting = startup_greeting,
            VoiceDisplay = displayStyle, VoiceDisplayColor = displayColor, Nudges = nudges, ScheduledTasks = scheduled_tasks, ArchiveConversations = archive_conversations, VoiceEmotion = voice_emotion, AutoUpdate = auto_update,
            AssistantName = assistant_name?.Trim(), AssistantSex = assistantSex, AssistantCharacter = assistant_character, AssistantTutoiement = tutoiement, Theme = themeChoice,
            Microphone = microphone?.Trim(), SettingsWindow = settings_window, SettingsPage = page, ProjectsRoot = projects_root,
        };
        return Run("set_options", () => app.SetOptionsAsync(options, ct));
    }

    [McpServerTool(Name = "ask_text")]
    [Description("Ask a question as text (Répondre mode). While a voice registration is open (get_state's registration), the text is the reply to it instead: « oui », « non », « ne plus demander », « annuler », or the first name (the sentences to read need ask_audio). Otherwise it is answered like a spoken question (relay, web search and its « oui » / « non » confirmation, conversation, reading aloud, history), without transcription. Replaces a question in progress. With wait=true, returns once the answer is done, with the answer, its stats, its long-term memories and the web pages read.")]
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

    [McpServerTool(Name = "retry")]
    [Description("Do what the error card's « Réessayer » does: repeat the action that failed (open the microphone again, or ask the last question again). get_state reports the card: error (its French title and hint), error_kind, error_detail and error_actions (\"retry\" when this applies). Refused when no card is shown or the card has no « Réessayer ».")]
    public Task<ControlState> Retry(CancellationToken ct) => Run("retry", () => app.RetryAsync(ct));

    /// <summary>The actions <c>setup</c> takes.</summary>
    public static readonly IReadOnlyList<string> SetupActions = ["open", "next", "back", "skip", "finish", "close", "play_sample", "retry_microphone"];

    [McpServerTool(Name = "setup")]
    [Description("Drive « Mise en route », the guided first start (steps microphone, server, voice, google only when the proxy offers notebooks, done), as its buttons do: \"open\" (on the first step; also what Outils › Mise en route does), \"next\" (« Suivant »), \"back\" (« Précédent »), \"skip\" (« Passer »), \"finish\" (« Terminer », on the last step), \"close\" (ends it on any step), \"play_sample\" (the Voix step's « Écouter un exemple », in the chosen voice) or \"retry_microphone\" (the Micro step's « Réessayer »). Returns the setup: open, step, steps with their status (pending, current, completed, skipped), done, the Micro step's microphone preview (listening, works, silent, denied, missing) and the Serveur step's services. An action that does not apply is refused with the reason. It opens by itself on the first start of the app on a computer, and the greeting waits until it ends. Events setup_step and setup_ended (outcome finished or closed).")]
    public Task<ControlSetup> Setup(
        [Description("open, next, back, skip, finish, close, play_sample or retry_microphone.")] string action,
        CancellationToken ct)
    {
        var a = action?.Trim().ToLowerInvariant() ?? "";
        if (!SetupActions.Contains(a))
            throw new McpException($"action \"{action}\" is not valid: use {string.Join(", ", SetupActions)}.");
        return Run("setup", () => app.SetupAsync(a, ct));
    }

    [McpServerTool(Name = "get_crash_report")]
    [Description("The latest crash report (the file next to app.log written when an unexpected error opened « Un problème est survenu », or when the app ended with an error): version, Windows, where it came from, the exception and the last log lines, with keys and tokens removed. get_state reports last_crash (time, summary, fatal, report); event crash_reported. Says so when there is none.")]
    public async Task<string> GetCrashReport(CancellationToken ct) =>
        await Run("get_crash_report", () => app.GetCrashReportAsync(ct)) ?? "There is no crash report.";

    [McpServerTool(Name = "new_conversation")]
    [Description("Start a new saved conversation, like the « Nouvelle conversation » button: later questions go to it with no earlier context; the earlier conversation stays saved.")]
    public Task<ControlState> NewConversation(CancellationToken ct) => Run("new_conversation", () => app.NewConversationAsync(ct));

    [McpServerTool(Name = "get_history", ReadOnly = true)]
    [Description("The current conversation: its id and title, and its entries newest first: question (or transcript), answer as shown, search lines, turn number, speaker, whether it came from this control point, stats, and whether the question and answer audio were saved.")]
    public Task<HistoryPage> GetHistory(
        [Description("Most entries to return (default 20).")] int limit = 20, CancellationToken ct = default) =>
        Run("get_history", () => app.GetHistoryAsync(Math.Clamp(limit, 1, 500), ct));

    [McpServerTool(Name = "list_conversations", ReadOnly = true)]
    [Description("The saved conversations, most recently used first: id, title, last-used time, number of exchanges, whether it is the current one, and whether it is in the « Archives » group (archived).")]
    public Task<IReadOnlyList<ConversationInfo>> ListConversations(CancellationToken ct = default) =>
        Run("list_conversations", () => app.ListConversationsAsync(ct));

    [McpServerTool(Name = "list_projects", ReadOnly = true)]
    [Description("List the project folders registered under projects_root. Use a project's id with associate_conversation.")]
    public Task<IReadOnlyList<ProjectInfo>> ListProjects(CancellationToken ct = default) =>
        Run("list_projects", () => app.ListProjectsAsync(ct));

    [McpServerTool(Name = "create_project")]
    [Description("Create a project folder under projects_root and associate the current conversation with it. Refused if the folder already exists or this conversation already belongs to a project. Returns project (id, name, folder), conversationId, documentPath and documentSaved.")]
    public Task<ProjectOperationResult> CreateProject(
        [Description("A single folder name for the project, not a path.")] string name,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new McpException("name is empty.");
        return Run("create_project", () => app.CreateProjectAsync(name.Trim(), ct));
    }

    [McpServerTool(Name = "associate_conversation")]
    [Description("Associate the current conversation with an existing project from list_projects. A conversation can belong to only one project; an existing association is not replaced. Returns project (id, name, folder), conversationId, documentPath and documentSaved.")]
    public Task<ProjectOperationResult> AssociateConversation(
        [Description("A project id from list_projects.")] string project_id,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(project_id)) throw new McpException("project_id is empty.");
        return Run("associate_conversation", () => app.AssociateConversationAsync(project_id.Trim(), ct));
    }

    [McpServerTool(Name = "get_events", ReadOnly = true)]
    [Description("Live events after a sequence number: question, answer_text, search_proposed, search_started, speaker, memories (the long-term memories the proxy gave the model: tag and text), page_opened (a web page read for the answer: title and url), page_failed (url and reason), notebook_started (a NotebookLM notebook is asked: notebook, notebook_id, question), notebook_wait (a wait line was said while it answers), notebook_asked_which (the question is about the notebooks but none fits: the assistant asked which, notebooks), notebook_not_found (the notebook named does not exist: notebooks), notebook_failed (reason: timeout, error or stopped), notebook_created (the proxy created a notebook while answering: notebook_id, title, url), voice_command (a command that ran: name, heard, confidence, source model / transcript / control / window, done, notice), asleep, awake, web_view_shown (title and url, when the web view panel appears or moves to another page), web_view_hidden, completed (with stats and memories, each marked cited or not), failed, voice_started, voice_stopped, listening, speech_started, speech_confirmed, speech_ended, speech_dropped (reason: too_short, or too_quiet when it never reached a voice's level), acknowledged (the phrase that played when a hands-free question was submitted), speech_rejected_echo (a recording made over the assistant's voice was its own voice: the heard text), pause_adjusted (the early transcript of a hands-free pause changed how long the app waits: reason finished or continues, pause_ms, text), replay_started, replay_stopped, tools_window_opened and tools_window_closed (view), tools_view_changed (view: the tool selected; never a setting value), settings_window_opened and settings_window_closed (page), settings_page_changed (page), setup_step (step, index, steps: « Mise en route » shows a step), setup_sample (voice), setup_ended (outcome finished or closed, first_start), crash_reported (time, summary, fatal, report: an unexpected error opened the crash window, a background task failed, or the last run ended with an error), whats_new_shown (version, lines: the first start of a newer version shows « Nouveautés »), conversation_opened, conversation_deleted, conversations_deleted (« Tout supprimer »: count), speakers_changed, profile_changed (id, name, cause: voice, window, control or deletion: the active profile switched), nudged (phrase, reason: startup, silence or agent, from_memory), task_started (id, name, scheduled, catch_up: a scheduled task starts; scheduled false is run_task), task_completed (id, name, outcome, summary, entry: its result is saved in the « Tâches » conversation, read it with get_task_runs), task_failed (the same, outcome failed, summary says why), tasks_changed (a task was created, changed or deleted), tasks_told (phrase: the unread results said before an answer), welcomed (id, name, phrase: the welcome said to a recognised person before their answer), greeted (the phrase said when the app started, or skipped with its reason: option_off, restart or speech_unavailable), registration_offered, registration_step (step, name, sentence), update_available (version: a newer version is downloaded, verified and ready to install), update_installing (version: install_update or « Mettre à jour » was asked; the app quits once quiet), update_failed (version, error: the installer did not start), notebooks_auth_expired (the proxy's NotebookLM login expired: google_sign_in), notebooks_sign_in_started, notebooks_sign_in_ended (outcome, message), onboarding_step (profile, name, step, question), onboarding_answer (step, question, saved), onboarding_ended (profile, name, outcome, steps_done), identity_changed (name, sex, tutoiement, profile: the assistant's identity changed), server_settings_saved (keys, restart_needed: never a value), check_failed (id, label, error: a check of « Vérifications » failed), registration_ended (outcome: created, declined, never, cancelled or timeout; id and name when created), error. With none yet, waits up to wait_ms. Pass the returned last_seq next time. missed=true: older events were dropped.")]
    public async Task<EventPage> GetEvents(
        [Description("Return events after this number (0 = the oldest kept).")] long after_seq = 0,
        [Description("Wait this long for a new event when there is none (ms, at most 30000).")] int wait_ms = 0,
        [Description("Most events to return (at most 500).")] int max = 200,
        CancellationToken ct = default) =>
        await events.ReadAsync(after_seq, wait_ms, max, ct).ConfigureAwait(false);

    [McpServerTool(Name = "open_conversation")]
    [Description("Open a saved conversation (an id from list_conversations), like clicking it in the list: it becomes the current one, with its entries and turns. Refused while a recording or an answer is in progress.")]
    public Task<ControlState> OpenConversation(
        [Description("The conversation's id.")] string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        return Run($"open_conversation {id}", () => app.OpenConversationAsync(id.Trim(), ct));
    }

    [McpServerTool(Name = "delete_conversation", Destructive = true)]
    [Description("Delete a saved conversation with its entries and audio, from the list and from disk. Needs confirm=true (the window asks first). Refused while it has a recording, an answer or a replay in progress, and while the night's memory check still needs it: a conversation with an exchange less than 24 h old can be deleted 24 h after that exchange (the refusal gives the time; the « Tâches » conversation and a check turned off are not held back).")]
    public Task<ControlState> DeleteConversation(
        [Description("The conversation's id.")] string id,
        [Description("Must be true: deleting cannot be undone.")] bool confirm = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        if (!confirm) throw new McpException("Deleting a conversation cannot be undone: call again with confirm=true.");
        return Run($"delete_conversation {id}", () => app.DeleteConversationAsync(id.Trim(), ct));
    }

    [McpServerTool(Name = "delete_all_conversations", Destructive = true)]
    [Description("Delete every saved conversation with its entries and audio, from the list and from disk, like « Tout supprimer »; a new empty conversation becomes current. Long-term memories (Mem0) are kept. Needs confirm=true (the window asks first). Refused while a recording, an answer or a replay is in progress. A conversation with an exchange less than 24 h old is kept while the night's memory check is on (it rereads them): returns how many were deleted, how many were kept, and the state.")]
    public Task<DeleteAllResult> DeleteAllConversations(
        [Description("Must be true: deleting cannot be undone.")] bool confirm = false,
        CancellationToken ct = default)
    {
        if (!confirm) throw new McpException("Deleting every conversation cannot be undone: call again with confirm=true.");
        return Run("delete_all_conversations", () => app.DeleteAllConversationsAsync(ct));
    }

    [McpServerTool(Name = "replay")]
    [Description("Replay saved audio of the current conversation: one entry (its number from get_history: the question recording, then the answer's voice), all entries oldest first (all=true, like « Tout lire »), or stop the replay (stop=true). Refused while an answer is made or read aloud or a recording is in progress.")]
    public Task<ControlState> Replay(
        [Description("Number of the entry to replay.")] int? entry = null,
        [Description("Replay every entry with audio.")] bool all = false,
        [Description("Stop the replay.")] bool stop = false,
        CancellationToken ct = default)
    {
        if ((entry is not null ? 1 : 0) + (all ? 1 : 0) + (stop ? 1 : 0) != 1)
            throw new McpException("Give exactly one of entry, all=true or stop=true.");
        return Run($"replay {(stop ? "stop" : all ? "all" : $"entry {entry}")}", () => app.ReplayAsync(new ReplayRequest(entry, all, stop), ct));
    }

    [McpServerTool(Name = "refresh_voices")]
    [Description("Reload the voice list from Voice Studio, as at startup. Returns the state with the voices offered; when they are unavailable, error says why.")]
    public Task<ControlState> RefreshVoices(CancellationToken ct) => Run("refresh_voices", () => app.RefreshVoicesAsync(ct));

    [McpServerTool(Name = "list_speakers", ReadOnly = true)]
    [Description("The recognised voices (Voix reconnues): id, first name, the card (about: what the person said about themselves), their sex (\"homme\", \"femme\" or empty) in_service_since (the day the voice was enrolled, which is the day the assistant entered their service) and onboarding (the steps done, whether all are, and the state: paused, stopped or never).")]
    public Task<IReadOnlyList<SpeakerInfo>> ListSpeakers(CancellationToken ct) => Run("list_speakers", () => app.ListSpeakersAsync(ct));

    [McpServerTool(Name = "nudge")]
    [Description("Say a relance now, as the timed ones: one short spoken sentence inviting the user to talk, written by the fast model from what the assistant knows of them (or a general invitation when it knows nothing). It is shown as a notice, reported by a nudged event, and the user's next question is answered with it as context. Refused, naming the reason, when one cannot be said: relances off, an answer in progress, the assistant speaking, reading aloud off, hands-free listening off, asleep, paused, a registration open… Returns the phrase and from_memory.")]
    public Task<ControlNudge> Nudge(CancellationToken ct = default) => Run("nudge", () => app.NudgeAsync(ct));

    [McpServerTool(Name = "set_active_profile")]
    [Description("Choose whose settings are in force: a recognised voice's id from list_speakers, or nothing for the guest (« Invité », the computer's own settings). The app does this by itself when it recognises a voice; this is the window's active-profile menu. Per-person options set with set_options then change that person's settings. An unknown id is refused, naming it. Returns the new state (active_profile_id, active_profile_name, and the options now in force).")]
    public Task<ControlState> SetActiveProfile(
        [Description("A voice id from list_speakers; empty or omitted for the guest.")] string? id = null,
        CancellationToken ct = default) =>
        Run($"set_active_profile {id ?? "guest"}", () => app.SetActiveProfileAsync(string.IsNullOrWhiteSpace(id) ? null : id.Trim(), ct));

    [McpServerTool(Name = "rename_speaker")]
    [Description("Rename a recognised voice. Refused as in the window when the name is empty, invalid or already used. Returns the voices.")]
    public Task<IReadOnlyList<SpeakerInfo>> RenameSpeaker(
        [Description("The voice's id from list_speakers.")] string id,
        [Description("The new first name.")] string name,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        return Run($"rename_speaker {id}", () => app.RenameSpeakerAsync(id.Trim(), name ?? "", ct));
    }

    [McpServerTool(Name = "set_speaker_details")]
    [Description("Change what is kept about a recognised voice's person, as Voix reconnues does: their card (about: what they say about themselves, given to the assistant whenever they speak) and their sex (\"homme\", \"femme\", or empty for not said, which lets the assistant's French agree with them). An argument left out stays as it is; an empty about clears the card. An unknown id or sex is refused, naming it. Returns the voices.")]
    public Task<IReadOnlyList<SpeakerInfo>> SetSpeakerDetails(
        [Description("The voice's id from list_speakers.")] string id,
        [Description("The card (« À propos »); empty clears it; omit to keep it.")] string? about = null,
        [Description("\"homme\", \"femme\", or empty for not said; omit to keep it.")] string? sex = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        if (about is null && sex is null) throw new McpException("Give about, sex or both.");
        if (!string.IsNullOrWhiteSpace(sex) && Sexes.Parse(sex) is null)
            throw new McpException($"sex \"{sex}\" is not valid: use \"{Sexes.Man}\", \"{Sexes.Woman}\" or an empty text.");
        return Run($"set_speaker_details {id}", () => app.SetSpeakerDetailsAsync(id.Trim(), about, sex, ct));
    }

    [McpServerTool(Name = "start_onboarding")]
    [Description("Start the spoken onboarding for a recognised voice, as « Faire connaissance » in Voix reconnues does: the person becomes the active profile and the assistant meets them in steps: \"about\" (their sex and a few questions about them, kept on their card and in the long-term memory), \"assistant\" (the assistant's name, sex, character, tu or vous, and voice for them) and \"commands\" (the main voice commands, trained on their voice). Starts at the given step and runs the later ones, or at the first step not done. Reply like a person with ask_text, ask_audio or record, including « passer », « plus tard » and « annuler » (get_state's onboarding gives the step and the question, and onboarding_step, onboarding_answer and onboarding_ended events follow it). Refused for an unknown id or step, in Transcrire mode, or while a registration or enrolment is open.")]
    public Task<ControlState> StartOnboarding(
        [Description("The voice's id from list_speakers.")] string id,
        [Description("\"about\", \"assistant\" or \"commands\": where to start; omit for the first step not done.")] string? step = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        var first = string.IsNullOrWhiteSpace(step) ? null : step.Trim().ToLowerInvariant();
        if (first is not null && !OnboardingSteps.IsKnown(first))
            throw new McpException($"step \"{step}\" is not valid: use {string.Join(", ", OnboardingSteps.All)}.");
        return Run($"start_onboarding {id}", () => app.StartOnboardingAsync(id.Trim(), first, ct));
    }

    [McpServerTool(Name = "list_tasks", ReadOnly = true)]
    [Description("The scheduled tasks (the « Tâches » view): the built-in memory check (« memory-check », every night at 23:30: it rereads the day's conversations and fixes each person's long-term memory) first, then the instruction tasks. Each has its schedule (kind, time, date, days, hours and a French text), person, enabled, running, next_run and last_run (outcome, summary, result, entry).")]
    public Task<IReadOnlyList<TaskInfo>> ListTasks(CancellationToken ct = default) => Run("list_tasks", () => app.ListTasksAsync(ct));

    [McpServerTool(Name = "create_task")]
    [Description("Add an instruction task: a sentence the assistant answers like a typed question (with its memory, web search, page reading and notebooks as the person has them on, no conversation history, nothing stored in the memory) at the scheduled time. The result goes to the « Tâches » conversation, a Windows notification, and is said aloud when someone is there or at the person's next question. Refused with the reason when the name, instruction or schedule is invalid.")]
    public Task<TaskInfo> CreateTask(
        [Description("The task's name, as the list shows it.")] string name,
        [Description("The sentence to answer, e.g. « Donne-moi la météo de Québec pour aujourd'hui ».")] string instruction,
        [Description("\"daily\", \"weekdays\" (give days), \"every_hours\" (give hours) or \"once\" (give date).")] string schedule,
        [Description("The time of day, « HH:mm » local (for every_hours: the first run of the day grid).")] string time,
        [Description("« yyyy-MM-dd »: the day of a once task (every_hours: the day the grid starts from).")] string? date = null,
        [Description("For weekdays: any of mon, tue, wed, thu, fri, sat, sun.")] string[]? days = null,
        [Description("For every_hours: 1 to 24.")] int? hours = null,
        [Description("Who the task is for: a voice id from list_speakers (its assistant identity and settings), \"guest\", or empty for nobody in particular (results are told to whoever speaks next).")] string? person = null,
        [Description("False creates it turned off.")] bool enabled = true,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new McpException("name is empty.");
        if (string.IsNullOrWhiteSpace(instruction)) throw new McpException("instruction is empty.");
        if (string.IsNullOrWhiteSpace(schedule)) throw new McpException("schedule is empty: use daily, weekdays, every_hours or once.");
        return Run($"create_task {name}", () => app.CreateTaskAsync(
            new TaskChanges(name.Trim(), instruction.Trim(), schedule.Trim().ToLowerInvariant(), time?.Trim(), date?.Trim(), days, hours, person?.Trim() ?? "", enabled), ct));
    }

    [McpServerTool(Name = "update_task")]
    [Description("Change a task: any field left out stays as it is. A schedule field changes the schedule from the current one (a new schedule starts from now and never catches up on earlier times). The memory check can be renamed, moved, given to a person or turned off, but keeps its instruction. person: a voice id, \"guest\", or an empty string for nobody in particular.")]
    public Task<TaskInfo> UpdateTask(
        [Description("The task's id from list_tasks.")] string id,
        [Description("New name.")] string? name = null,
        [Description("New instruction (instruction tasks only).")] string? instruction = null,
        [Description("\"daily\", \"weekdays\", \"every_hours\" or \"once\".")] string? schedule = null,
        [Description("« HH:mm » local.")] string? time = null,
        [Description("« yyyy-MM-dd ».")] string? date = null,
        [Description("mon…sun, for weekdays.")] string[]? days = null,
        [Description("1 to 24, for every_hours.")] int? hours = null,
        [Description("A voice id, \"guest\", or empty for nobody in particular.")] string? person = null,
        [Description("Turn the task on or off.")] bool? enabled = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        if (name is not null && string.IsNullOrWhiteSpace(name)) throw new McpException("name is empty.");
        return Run($"update_task {id}", () => app.UpdateTaskAsync(id.Trim(),
            new TaskChanges(name?.Trim(), instruction?.Trim(), schedule?.Trim().ToLowerInvariant(), time?.Trim(), date?.Trim(), days, hours, person?.Trim(), enabled), ct));
    }

    [McpServerTool(Name = "delete_task", Destructive = true)]
    [Description("Delete an instruction task. Needs confirm=true (the window asks first). Refused for the memory check and for the task running now; its past results stay in the « Tâches » conversation. Returns the tasks.")]
    public Task<IReadOnlyList<TaskInfo>> DeleteTask(
        [Description("The task's id from list_tasks.")] string id,
        [Description("Must be true: deleting cannot be undone.")] bool confirm = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        if (!confirm) throw new McpException("Deleting a task cannot be undone: call again with confirm=true.");
        return Run($"delete_task {id}", () => app.DeleteTaskAsync(id.Trim(), ct));
    }

    [McpServerTool(Name = "run_task")]
    [Description("Run a task now (« Lancer maintenant »), without changing its schedule. Returns at once with the task running; follow it with get_events: task_started, then task_completed (with its result) or task_failed (with its reason). The memory check reviews today. Refused while the app is not quiet (recording, answering, speaking…) or another task runs.")]
    public Task<TaskInfo> RunTask(
        [Description("The task's id from list_tasks.")] string id,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        return Run($"run_task {id}", () => app.RunTaskAsync(id.Trim(), ct));
    }

    [McpServerTool(Name = "get_task_runs", ReadOnly = true)]
    [Description("The recent results of the tasks, as saved in the « Tâches » conversation, newest first: number, title (task and time), time and the whole result (for the memory check: per person the notes added and removed).")]
    public Task<IReadOnlyList<TaskResultInfo>> GetTaskRuns(
        [Description("How many results, 1 to 50 (default 10).")] int limit = 10,
        CancellationToken ct = default) => Run("get_task_runs", () => app.GetTaskRunsAsync(Math.Clamp(limit, 1, 50), ct));

    [McpServerTool(Name = "delete_speaker", Destructive = true)]
    [Description("Delete a recognised voice and its voiceprint. Needs confirm=true (the window asks first). Returns the voices.")]
    public Task<IReadOnlyList<SpeakerInfo>> DeleteSpeaker(
        [Description("The voice's id from list_speakers.")] string id,
        [Description("Must be true: deleting cannot be undone.")] bool confirm = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new McpException("id is empty.");
        if (!confirm) throw new McpException("Deleting a voice cannot be undone: call again with confirm=true.");
        return Run($"delete_speaker {id}", () => app.DeleteSpeakerAsync(id.Trim(), ct));
    }

    [McpServerTool(Name = "enroll_speaker")]
    [Description("Add a recognised voice from a first name and three WAV recordings of that person speaking (each with at least 2 s of speech), as the window's three sentences. Give them as paths or as base64 (three of one or the other). Refused when a recording is too short, the name is taken, or speaker recognition is unavailable; nothing is added then.")]
    public async Task<SpeakerInfo> EnrollSpeaker(
        [Description("The person's first name.")] string name,
        [Description("Paths of the three WAV files on this PC.")] string[]? paths = null,
        [Description("The three WAV files, base64-encoded (instead of paths).")] string[]? wavs_base64 = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new McpException("name is empty.");
        var given = (paths is { Length: > 0 } ? 1 : 0) + (wavs_base64 is { Length: > 0 } ? 1 : 0);
        if (given != 1) throw new McpException("Give exactly one of paths or wavs_base64.");
        var items = paths is { Length: > 0 } ? paths : wavs_base64!;
        if (items.Length != EnrollRecordings) throw new McpException($"Give {EnrollRecordings} recordings, not {items.Length}.");
        var wavs = new List<byte[]>();
        foreach (var item in items)
            wavs.Add(await ReadWav(items == paths ? item : null, items == paths ? null : item, ct).ConfigureAwait(false));
        return await Run($"enroll_speaker \"{Shorten(name)}\"", () => app.EnrollSpeakerAsync(name.Trim(), wavs, ct)).ConfigureAwait(false);
    }

    [McpServerTool(Name = "record")]
    [Description("Push-to-record with the real microphone, like Enregistrer: action=\"start\" starts recording; \"stop\" sends it (transcribed or answered in the current mode, as a second press); \"cancel\" discards it (as Escape). Start is refused while hands-free is on or a recording is in progress. With hands-free on, \"stop\" while speech is detected sends that speech at once, like the window's « Envoyer » (no wait for the pause; listening goes on; status \"dropped\" when it was too short or too quiet). With wait=true, stop returns once the answer (or transcript) is done.")]
    public async Task<object> Record(
        [Description("\"start\", \"stop\" or \"cancel\".")] string action,
        [Description("With stop: wait for the answer to finish.")] bool wait = false,
        [Description("Longest wait in seconds (default 120).")] int timeout_s = DefaultTimeoutS,
        CancellationToken ct = default)
    {
        switch (action?.Trim().ToLowerInvariant())
        {
            case "start":
                return await Run("record start", () => app.StartRecordingAsync(ct)).ConfigureAwait(false);
            case "stop":
                var ticket = await Run("record stop", () => app.StopRecordingAsync(true, ct)).ConfigureAwait(false);
                return await Outcome(ticket, wait, timeout_s, ct).ConfigureAwait(false);
            case "cancel":
                var cancelled = await Run("record cancel", () => app.StopRecordingAsync(false, ct)).ConfigureAwait(false);
                return new { id = cancelled.Id, status = "cancelled" };
            default:
                throw new McpException($"action \"{action}\" is not valid: use \"start\", \"stop\" or \"cancel\".");
        }
    }

    [McpServerTool(Name = "turn_head")]
    [Description("Turn the 3D head, as dragging it with the mouse: yaw in degrees (positive: the face turns to the viewer's right; any value, all the way round), pitch in degrees (positive: looks down; limited to ±35). An angle left out stays as it is. reset=true brings it back to face the viewer. The head eases to the new turn; the eyes keep looking at the viewer.")]
    public Task<ControlState> TurnHead(
        [Description("Yaw in degrees.")] double? yaw = null,
        [Description("Pitch in degrees (±35).")] double? pitch = null,
        [Description("Face the viewer again.")] bool reset = false,
        CancellationToken ct = default)
    {
        if (reset && (yaw is not null || pitch is not null)) throw new McpException("Give reset=true alone, or yaw and/or pitch.");
        if (!reset && yaw is null && pitch is null) throw new McpException("Give yaw and/or pitch, or reset=true.");
        if ((yaw is { } y && !double.IsFinite(y)) || (pitch is { } p && !double.IsFinite(p))) throw new McpException("yaw and pitch must be numbers.");
        return Run(reset ? "turn_head reset" : $"turn_head {yaw} {pitch}", () => app.TurnHeadAsync(yaw, pitch, reset, ct));
    }

    [McpServerTool(Name = "hide_web_view")]
    [Description("Close the web view panel (bottom of the right pane) exactly as its × button: it stays hidden for the current answer and shows again the next time pages are read. Returns the new state.")]
    public Task<ControlState> HideWebView(CancellationToken ct = default) =>
        Run("hide_web_view", () => app.HideWebViewAsync(ct));

    [McpServerTool(Name = "open_notebook")]
    [Description("Open a NotebookLM notebook in Chrome (or the default browser when Chrome is not installed), exactly as clicking its « 📓 Carnet » or « 📓 Carnet créé » line on an answer. notebook is its id or title: the notebooks of the current conversation's answers (asked or created), then those the proxy lists (get_state's notebook_titles). Only notebooklm.google.com addresses are opened. An unknown notebook is refused, naming the known ones. Returns the notebook's id, title, the address opened and whether Chrome opened it.")]
    public Task<NotebookOpened> OpenNotebook(
        [Description("The notebook's id or title.")] string notebook, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(notebook)
            ? throw new McpException("notebook is empty: give a notebook's id or title.")
            : Run("open_notebook", () => app.OpenNotebookAsync(notebook.Trim(), ct));

    [McpServerTool(Name = "show_window")]
    [Description("Bring the window back in front, from the notification area (where it hides when minimized or closed) or from behind other windows, as a click on the notification-area icon. Returns the new state (windowVisible).")]
    public Task<ControlState> ShowWindow(CancellationToken ct = default) =>
        Run("show_window", () => app.ShowWindowAsync(ct));

    [McpServerTool(Name = "hide_window")]
    [Description("Hide the window to the notification area (next to the clock), whatever « Réduire dans la zone de notification » says. The assistant keeps listening and answering; show_window or a click on its icon brings the window back. Returns the new state (windowVisible).")]
    public Task<ControlState> HideWindow(CancellationToken ct = default) =>
        Run("hide_window", () => app.HideWindowAsync(ct));

    [McpServerTool(Name = "quit")]
    [Description("Quit the app, as « Quitter » in the notification-area menu: the voice, an answer in progress, listening and this control point stop, and the window and its icon go. Needs confirm=true. It answers first, then the app ends a moment later, so nothing can be asked afterwards until it is started again.")]
    public async Task<object> Quit(
        [Description("Must be true: the control point goes away with the app.")] bool confirm = false,
        CancellationToken ct = default)
    {
        if (!confirm) throw new McpException("Quitting ends the app and this control point: call again with confirm=true.");
        await Run("quit", async () => { await app.QuitAsync(ct); return true; });
        return new { status = "quitting" };
    }

    [McpServerTool(Name = "get_server_settings")]
    [Description("The « Serveur » view: every .env setting with its key, group, French label, kind (text, secret, number, bool, prompt), the value it will have at the next start, whether the user overrode it (settings.env, which wins over .env and survives a reinstall) and whether it waits for a restart. Keys and tokens are never returned: value is null and is_set says whether one is set. group filters on a group name (e.g. \"Connexions\", \"Modèles\", \"Prompts et phrases\").")]
    public async Task<ServerSettingsResult> GetServerSettings(
        [Description("Only this group (optional).")] string? group = null,
        CancellationToken ct = default)
    {
        var all = await Run("get_server_settings", () => app.GetServerSettingsAsync(ct)).ConfigureAwait(false);
        return group is { Length: > 0 }
            ? all with { Settings = [.. all.Settings.Where(s => string.Equals(s.Group, group.Trim(), StringComparison.OrdinalIgnoreCase))] }
            : all;
    }

    [McpServerTool(Name = "set_server_settings")]
    [Description("Change server settings as in the « Serveur » view and « Enregistrer »: values is an object of KEY → new value (a string), or null to reset that key to .env's value or the default (« Rétablir »). Checked with the startup rules: when any value is invalid, nothing is saved and every problem is named. Saved to settings.env; settings apply at the next start (restart_needed, then call restart with confirm=true). Returns the settings after the save.")]
    public Task<ServerSettingsResult> SetServerSettings(
        [Description("KEY → value (string) or null to reset, e.g. {\"CONTINUE_MODEL\": \"other\"}.")] Dictionary<string, string?> values,
        CancellationToken ct = default) =>
        Run($"set_server_settings {string.Join(",", values?.Keys.AsEnumerable() ?? [])}", () => app.SetServerSettingsAsync(values ?? [], ct));

    [McpServerTool(Name = "restart")]
    [Description("Restart the app, as « Redémarrer » in the « Serveur » view, so saved server settings apply; with greet=true, as « Redémarrer l'application » in Outils: a fresh start, with « Invité » active and the greeting said (`greeted` event). Needs confirm=true. It answers first; the control point goes away and comes back with the new copy after a few seconds (with the new port or token if those changed).")]
    public async Task<object> Restart(
        [Description("Must be true: the control point goes away while the app restarts.")] bool confirm = false,
        [Description("Start over as opening the app does, with the greeting (default false: no greeting, as after saving server settings).")] bool greet = false,
        CancellationToken ct = default)
    {
        if (!confirm) throw new McpException("Restarting ends this copy of the app and its control point for a few seconds: call again with confirm=true.");
        await Run(greet ? "restart greet" : "restart", async () => { await app.RestartAsync(greet, ct); return true; });
        return new { status = "restarting" };
    }

    [McpServerTool(Name = "check_updates")]
    [Description("Look for a newer version at once, as « Vérifier maintenant » in Réglages (whether auto_update is on or off): the latest GitHub release of GITHUB_UPDATE_REPO is compared with the running version, and a newer one is downloaded and its SHA-256 checked. Returns outcome (\"up_to_date\", \"ready\", \"failed\" or \"not_configured\" when GITHUB_UPDATE_TOKEN is empty), status (the text Réglages shows), update_ready (the version ready to install, or null) and the state. A newer version also sends update_available. Can take a few minutes while the installer downloads.")]
    public Task<UpdateCheckInfo> CheckUpdates(CancellationToken ct = default) => Run("check_updates", () => app.CheckUpdatesAsync(ct));

    [McpServerTool(Name = "google_sign_in")]
    [Description("Sign in to Google again for the NotebookLM notebooks, as « Se connecter à Google » in the window's banner (shown when get_state's notebooks_auth is \"expired\"). Needs confirm=true. It runs `nlm login` on this PC, which opens Google's sign-in in Chrome for the user when needed, waits up to 5 minutes, checks the login with `nlm login --check`, then reads the notebooks again through the proxy, whose notebooklm server shares this PC's ~/.notebooklm-mcp-cli. Nothing is sent to the proxy. cancel=true stops a running sign-in, as « Annuler » (no confirm needed). Returns outcome (\"restored\", \"tool_missing\" when nlm is not installed, \"cancelled\", \"timeout\", \"invalid\" when the login on this PC failed its check, \"not_shared\" when the login here is valid but the proxy still says it expired, \"failed\", or \"none_running\" for a cancel with nothing to stop), message (the French text the banner shows) and the state. A sign-in already running is joined. Events notebooks_sign_in_started and notebooks_sign_in_ended. No cookie value is ever returned.")]
    public async Task<GoogleSignInResult> GoogleSignIn(
        [Description("Must be true: a browser window opens on the user's desktop for the Google sign-in.")] bool confirm = false,
        [Description("True: stop the running sign-in instead (« Annuler »); confirm is not needed.")] bool cancel = false,
        CancellationToken ct = default)
    {
        if (cancel) return await Run("google_sign_in", () => app.CancelGoogleSignInAsync(ct));
        if (!confirm) throw new McpException("The Google sign-in opens a browser window on the user's desktop: call again with confirm=true.");
        return await Run("google_sign_in", () => app.GoogleSignInAsync(ct));
    }

    [McpServerTool(Name = "install_update")]
    [Description("Install the version ready to install (get_state's update_ready), as « Mettre à jour » in the window's banner. Needs confirm=true. It answers first and sends update_installing; once nothing is recorded, generated, spoken or replayed, the app starts the installer silently and quits, and the installer starts the new version (without the greeting). The control point goes away during the install and comes back with the new version. Refused with « aucune mise à jour prête » when no verified installer is ready.")]
    public async Task<ControlState> InstallUpdate(
        [Description("Must be true: the app closes to install the update.")] bool confirm = false,
        CancellationToken ct = default)
    {
        if (!confirm) throw new McpException("Installing the update closes the app and its control point while the installer runs: call again with confirm=true.");
        return await Run("install_update", () => app.InstallUpdateAsync(ct));
    }

    [McpServerTool(Name = "expand_web_view")]
    [Description("Enlarge the web view to fill the window (expanded=true) or put it back under the chat messages of the right pane (expanded=false), exactly as its ⛶ button. Refused when no page is shown. Returns the new state.")]
    public Task<ControlState> ExpandWebView(
        [Description("true: fill the window; false: back to its place.")] bool expanded,
        CancellationToken ct = default) =>
        Run($"expand_web_view {expanded}", () => app.SetWebViewExpandedAsync(expanded, ct));

    [McpServerTool(Name = "run_command")]
    [Description("Run a voice command by name, exactly as if the user had said it: pause, continue, stop (the answer; hands-free stays on), repeat, new_conversation, next_voice, previous_voice, change_avatar, male_head, female_head, sleep, wake, expand_web_view, shrink_web_view, close_web_view, help. Returns the notice (« Commande : … », or why nothing was done, e.g. « Rien en pause ») and the new state.")]
    public Task<CommandOutcome> RunCommand(
        [Description("The command's name.")] string name,
        CancellationToken ct = default)
    {
        if (Core.Commands.VoiceCommands.ByName(name ?? "") is null)
            throw new McpException($"Unknown command \"{name}\". Commands: {string.Join(", ", Core.Commands.VoiceCommands.All.Select(c => c.Name))}.");
        return Run($"run_command {name}", () => app.RunCommandAsync(name!.Trim(), ct));
    }

    [McpServerTool(Name = "list_commands", ReadOnly = true)]
    [Description("The voice commands: name, notice label, the phrases the command model hears (fast), the phrases only heard in Gemma's transcript (slower), and the confidence threshold in use (trained on the user's voice, or the default 0.85).")]
    public Task<IReadOnlyList<CommandInfo>> ListCommands(CancellationToken ct = default) =>
        Run("list_commands", () => app.ListCommandsAsync(ct));

    [McpServerTool(Name = "run_checks")]
    [Description("Run the app's checks (« Vérifications »): every dependency it needs answers or not — the models, Whisper, Voice Studio, web search, the model files, the settings, the control port. Same wording as the window; a check whose setting is off reads « non configuré », not failed. A run already going is joined, not started again. The reply gives each line with its duration and reason, and the summary saying whether the app can transcribe and answer.")]
    public Task<CheckResult> RunChecks(CancellationToken ct = default) =>
        Run("run_checks", () => app.RunChecksAsync(ct));

    [McpServerTool(Name = "get_log", ReadOnly = true)]
    [Description("Read the app log file (the « Journal » view): by default its most recent lines, newest first. only_errors=true gives just the lines the window draws in red. API keys and tokens never appear.")]
    public Task<LogResult> GetLog(
        [Description("How many lines, at most 2000 (default 200).")] int lines = 200,
        [Description("Only the failure lines.")] bool only_errors = false,
        CancellationToken ct = default) =>
        Run($"get_log lines={lines} only_errors={only_errors}", () => app.GetLogAsync(Math.Clamp(lines, 1, 2000), only_errors, ct));

    [McpServerTool(Name = "train_command")]
    [Description("Train one voice command on the user's voice from two WAV recordings of its first phrase, as « Entraîner les commandes »: both recognized keeps a threshold from their confidences; otherwise nothing changes and synonyms are suggested. Give the recordings as paths or base64 (two of one or the other).")]
    public async Task<TrainOutcome> TrainCommand(
        [Description("The command's name (see list_commands).")] string name,
        [Description("Paths of the two WAV files on this PC.")] string[]? paths = null,
        [Description("The two WAV files, base64-encoded (instead of paths).")] string[]? wavs_base64 = null,
        CancellationToken ct = default)
    {
        if (Core.Commands.VoiceCommands.ByName(name ?? "") is null)
            throw new McpException($"Unknown command \"{name}\". Commands: {string.Join(", ", Core.Commands.VoiceCommands.All.Select(c => c.Name))}.");
        var given = (paths is { Length: > 0 } ? 1 : 0) + (wavs_base64 is { Length: > 0 } ? 1 : 0);
        if (given != 1) throw new McpException("Give exactly one of paths or wavs_base64.");
        var items = paths is { Length: > 0 } ? paths : wavs_base64!;
        if (items.Length != TrainRecordings) throw new McpException($"Give {TrainRecordings} recordings, not {items.Length}.");
        var wavs = new List<byte[]>();
        foreach (var item in items)
            wavs.Add(await ReadWav(items == paths ? item : null, items == paths ? null : item, ct).ConfigureAwait(false));
        return await Run($"train_command {name}", () => app.TrainCommandAsync(name!.Trim(), wavs, ct)).ConfigureAwait(false);
    }

    /// <summary>Recordings per command in training.</summary>
    public const int TrainRecordings = 2;

    [McpServerTool(Name = "get_web_view", ReadOnly = true)]
    [Description("The page the web view panel shows now: its picture (JPEG, as the panel last drew it), title and address. Says that no page is shown when the panel is hidden or no page was read yet.")]
    public async Task<CallToolResult> GetWebView(CancellationToken ct = default)
    {
        var view = await Run("get_web_view", () => app.GetWebViewAsync(ct)).ConfigureAwait(false);
        if (view.Jpeg is not { Length: > 0 } jpeg)
            return new CallToolResult { Content = [new TextContentBlock { Text = "No page is shown." }] };
        return new CallToolResult
        {
            Content =
            [
                ImageContentBlock.FromBytes(jpeg, "image/jpeg"),
                new TextContentBlock { Text = $"{view.Title} — {view.Url}" },
            ],
        };
    }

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
