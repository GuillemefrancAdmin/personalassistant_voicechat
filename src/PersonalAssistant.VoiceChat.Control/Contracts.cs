using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Control;

/// <summary>What the control point can do with the app. Implemented by the desktop app over its
/// view model; every member runs the same code as the matching action in the window.</summary>
public interface IAssistantController
{
    Task<ControlState> GetStateAsync(CancellationToken ct);

    /// <summary>Applies every option given (null = unchanged), all validated first: on a refusal
    /// nothing is applied and a <see cref="ControlException"/> names the option.</summary>
    Task<ControlState> SetOptionsAsync(ControlOptions options, CancellationToken ct);

    /// <summary>Asks a question as text (Répondre mode). Returns once it is submitted.</summary>
    Task<QuestionTicket> AskTextAsync(string question, CancellationToken ct);

    /// <summary>Sends a WAV file, as a recording or as the microphone.</summary>
    Task<QuestionTicket> AskAudioAsync(byte[] wav, AudioInjection injection, CancellationToken ct);

    /// <summary>Same as Arrêter / Escape.</summary>
    Task<ControlState> StopAsync(CancellationToken ct);

    /// <summary>Same as "Nouvelle conversation".</summary>
    Task<ControlState> NewConversationAsync(CancellationToken ct);

    /// <summary>Same as the error card's « Réessayer »: repeats the failed action (opening the microphone, or the last
    /// question). A <see cref="ControlException"/> when no card is shown or the card has no « Réessayer ».</summary>
    Task<ControlState> RetryAsync(CancellationToken ct);

    /// <summary>A button of « Mise en route »: open, next, back, skip, finish, close, play_sample or retry_microphone. A
    /// <see cref="ControlException"/> with the reason when it does not apply (back on the first step…).</summary>
    Task<ControlSetup> SetupAsync(string action, CancellationToken ct);

    /// <summary>The latest crash report, keys and tokens removed, or null when there is none.</summary>
    Task<string?> GetCrashReportAsync(CancellationToken ct);

    /// <summary>The current conversation: its id, title and entries, newest first.</summary>
    Task<HistoryPage> GetHistoryAsync(int limit, CancellationToken ct);

    /// <summary>The saved conversations, the most recently used first.</summary>
    Task<IReadOnlyList<ConversationInfo>> ListConversationsAsync(CancellationToken ct);

    /// <summary>The projects registered under the configured projects root.</summary>
    Task<IReadOnlyList<ProjectInfo>> ListProjectsAsync(CancellationToken ct);

    /// <summary>Creates a project folder and associates the current conversation with it.</summary>
    Task<ProjectOperationResult> CreateProjectAsync(string name, CancellationToken ct);

    /// <summary>Associates the current conversation with an existing project.</summary>
    Task<ProjectOperationResult> AssociateConversationAsync(string projectId, CancellationToken ct);

    /// <summary>Same as clicking a conversation in the list.</summary>
    Task<ControlState> OpenConversationAsync(string id, CancellationToken ct);

    /// <summary>Same as « Supprimer » on a conversation, without the window's confirmation dialog.</summary>
    Task<ControlState> DeleteConversationAsync(string id, CancellationToken ct);

    /// <summary>Same as « Tout supprimer » under the conversation list, without the window's confirmation dialog. Gives how
    /// many conversations were removed.</summary>
    Task<DeleteAllResult> DeleteAllConversationsAsync(CancellationToken ct);

    /// <summary>Replays one entry of the current conversation (its number), all of them (« Tout lire »), or stops the replay.</summary>
    Task<ControlState> ReplayAsync(ReplayRequest request, CancellationToken ct);

    /// <summary>Reloads the voice list from Voice Studio.</summary>
    Task<ControlState> RefreshVoicesAsync(CancellationToken ct);

    /// <summary>The recognised voices (Voix reconnues).</summary>
    Task<IReadOnlyList<SpeakerInfo>> ListSpeakersAsync(CancellationToken ct);

    Task<IReadOnlyList<SpeakerInfo>> RenameSpeakerAsync(string id, string name, CancellationToken ct);

    /// <summary>Changes a voice's card (« À propos ») and / or sex, as Voix reconnues does. A null argument leaves it as it is; an empty
    /// <paramref name="about"/> clears the card and an empty <paramref name="sex"/> means « not said ». Refused for an unknown id or sex.</summary>
    Task<IReadOnlyList<SpeakerInfo>> SetSpeakerDetailsAsync(string id, string? about, string? sex, CancellationToken ct);

    /// <summary>Same as « Supprimer » on a voice, without the window's confirmation dialog.</summary>
    Task<IReadOnlyList<SpeakerInfo>> DeleteSpeakerAsync(string id, CancellationToken ct);

    /// <summary>Makes a recognised voice the active profile (its settings come into force), or the guest when
    /// <paramref name="id"/> is null or empty; refused for an unknown id.</summary>
    Task<ControlState> SetActiveProfileAsync(string? id, CancellationToken ct);

    /// <summary>Starts the onboarding for a voice (it becomes the active profile), as « Faire connaissance » does: at <paramref name="step"/>
    /// ("about", "assistant" or "commands") and the later ones, or at the first step not done. Refused for an unknown id or step.</summary>
    Task<ControlState> StartOnboardingAsync(string id, string? step, CancellationToken ct);

    /// <summary>Adds a recognised voice from a first name and the three WAV recordings the window would record.</summary>
    Task<SpeakerInfo> EnrollSpeakerAsync(string name, IReadOnlyList<byte[]> wavs, CancellationToken ct);

    /// <summary>Same as the « Vérifier maintenant » button: runs every check (or joins the run already going) and returns
    /// its result with the same wording as the view.</summary>
    Task<CheckResult> RunChecksAsync(CancellationToken ct);

    /// <summary>Same as the « Journal » view: the end of the app log, newest first, key values hidden.</summary>
    Task<LogResult> GetLogAsync(int lines, bool onlyErrors, CancellationToken ct);

    /// <summary>Starts a push-to-record recording with the real microphone, like Enregistrer.</summary>
    Task<ControlState> StartRecordingAsync(CancellationToken ct);

    /// <summary>Stops the recording: sends it (as a second press of Enregistrer) or discards it (as Escape).</summary>
    Task<QuestionTicket> StopRecordingAsync(bool send, CancellationToken ct);

    /// <summary>Turns the 3D head (degrees; null keeps that angle), or brings it back to face the viewer.</summary>
    Task<ControlState> TurnHeadAsync(double? yaw, double? pitch, bool reset, CancellationToken ct);

    /// <summary>Same as the × of the web view panel: hides it for the current answer.</summary>
    Task<ControlState> HideWebViewAsync(CancellationToken ct);

    /// <summary>Opens a notebook's NotebookLM page (by id or title: the notebooks of the current conversation's answers,
    /// then those the proxy lists) as clicking its « 📓 Carnet » line does: Chrome, else the default browser, NotebookLM
    /// addresses only. Refused for an unknown notebook, naming the known ones.</summary>
    Task<NotebookOpened> OpenNotebookAsync(string notebook, CancellationToken ct);

    /// <summary>Brings the window back in front (from the notification area, or from behind other windows).</summary>
    Task<ControlState> ShowWindowAsync(CancellationToken ct);

    /// <summary>Hides the window to the notification area, as minimizing it does with « Réduire dans la zone de notification »
    /// (whatever that setting says). The assistant keeps running.</summary>
    Task<ControlState> HideWindowAsync(CancellationToken ct);

    /// <summary>Quits the app, as « Quitter » in the notification-area menu. Returns at once; the app ends a moment later.</summary>
    Task QuitAsync(CancellationToken ct);

    /// <summary>The « Serveur » view's settings: every .env setting with its value after the next start (keys hidden).</summary>
    Task<ServerSettingsResult> GetServerSettingsAsync(CancellationToken ct);

    /// <summary>Same as editing the « Serveur » view and pressing « Enregistrer » (a null value is « Rétablir »): checked
    /// with the startup rules, saved to settings.env, applied at the next start. Refused with every problem when invalid,
    /// and then nothing is saved.</summary>
    Task<ServerSettingsResult> SetServerSettingsAsync(IReadOnlyDictionary<string, string?> values, CancellationToken ct);

    /// <summary>Same as « Redémarrer »: a new copy starts and this one quits. Returns at once.</summary>
    /// <param name="greet">Start over as opening the app does (the greeting is said); false as « Redémarrer » in Serveur.</param>
    Task RestartAsync(bool greet, CancellationToken ct);

    /// <summary>Says a relance now, on the path of the timed ones. Throws <see cref="ControlException"/> naming why when one
    /// cannot be said (relances off, an answer in progress, reading aloud off, hands-free listening off…).</summary>
    Task<ControlNudge> NudgeAsync(CancellationToken ct);

    /// <summary>The picture the web view panel shows now (JPEG) with its title and address; <see cref="WebViewImage.Jpeg"/> is
    /// null when no page is shown.</summary>
    Task<WebViewImage> GetWebViewAsync(CancellationToken ct);

    /// <summary>Same as the ⛶ button of the web view: fill the window (true) or go back to its place (false). Refused when no
    /// page is shown.</summary>
    Task<ControlState> SetWebViewExpandedAsync(bool expanded, CancellationToken ct);

    /// <summary>Runs a voice command by name exactly as if it had been said (the window's own action). Refused with the
    /// list of names when the name is unknown.</summary>
    Task<CommandOutcome> RunCommandAsync(string name, CancellationToken ct);

    /// <summary>The voice commands: phrases (model and transcript-only) and thresholds.</summary>
    Task<IReadOnlyList<CommandInfo>> ListCommandsAsync(CancellationToken ct);

    /// <summary>Trains one command from two WAV recordings, as « Entraîner les commandes ».</summary>
    Task<TrainOutcome> TrainCommandAsync(string name, IReadOnlyList<byte[]> wavs, CancellationToken ct);

    /// <summary>« Vérifier maintenant »: looks for a newer version at once (option on or off), downloads and verifies it.</summary>
    Task<UpdateCheckInfo> CheckUpdatesAsync(CancellationToken ct);

    /// <summary>« Mettre à jour »: sends <c>update_installing</c>, then (once nothing is recorded, generated, spoken or replayed)
    /// starts the installer and quits. Returns at once. Throws <see cref="ControlException"/> « aucune mise à jour prête »
    /// when no verified installer is ready.</summary>
    Task<ControlState> InstallUpdateAsync(CancellationToken ct);

    /// <summary>« Se connecter à Google »: runs the NotebookLM sign-in on this PC (Chrome opens on Google's sign-in when
    /// needed), checks it and reads the notebooks again through the proxy, which shares this PC's login. A sign-in already running is joined.</summary>
    Task<GoogleSignInResult> GoogleSignInAsync(CancellationToken ct);

    /// <summary>The scheduled tasks (the « Tâches » view): the memory check first, then the user's, with their next and last runs.</summary>
    Task<IReadOnlyList<TaskInfo>> ListTasksAsync(CancellationToken ct);

    /// <summary>Adds an instruction task, as the form of « Tâches » does. Refused with the reason when the name, instruction or schedule is invalid.</summary>
    Task<TaskInfo> CreateTaskAsync(TaskChanges task, CancellationToken ct);

    /// <summary>Changes a task; a null field stays as it is. The memory check keeps its instruction. Refused for an unknown id or an invalid schedule.</summary>
    Task<TaskInfo> UpdateTaskAsync(string id, TaskChanges changes, CancellationToken ct);

    /// <summary>Same as « Supprimer » on a task, without the window's confirmation. Refused for the memory check and for the task running.</summary>
    Task<IReadOnlyList<TaskInfo>> DeleteTaskAsync(string id, CancellationToken ct);

    /// <summary>Same as « Lancer maintenant »: starts the task at once (the schedule is untouched) and returns; follow it with the events
    /// <c>task_started</c>, <c>task_completed</c> and <c>task_failed</c>. Refused while the app is not quiet or another task runs.</summary>
    Task<TaskInfo> RunTaskAsync(string id, CancellationToken ct);

    /// <summary>The recent results saved in the « Tâches » conversation, newest first.</summary>
    Task<IReadOnlyList<TaskResultInfo>> GetTaskRunsAsync(int limit, CancellationToken ct);

    /// <summary>« Annuler »: stops the running sign-in and returns its outcome ("cancelled"), or "none_running".</summary>
    Task<GoogleSignInResult> CancelGoogleSignInAsync(CancellationToken ct);
}

/// <summary>When a task runs: its kind (<c>once</c>, <c>daily</c>, <c>weekdays</c> or <c>every_hours</c>), the time « HH:mm », the date of a
/// one-time task, the days (<c>mon</c>…<c>sun</c>), the hours of « every N hours », and the same in words (French).</summary>
public sealed record TaskScheduleInfo(string Kind, string Time, string? Date, IReadOnlyList<string> Days, int? Hours, string Text);

/// <summary>A run of a task: when (local time, ISO), how it ended (<c>ok</c> or <c>failed</c>), its one-sentence summary, its result and the
/// number of its exchange in the « Tâches » conversation.</summary>
public sealed record TaskRunInfo(string Start, string? End, string Outcome, string Summary, string Result, int? Entry);

/// <summary>A scheduled task. <c>Kind</c> is <c>memory_check</c> or <c>instruction</c>; <c>Person</c> is a voice id, <c>guest</c> or null (nobody
/// in particular); <c>NextRun</c> is the local time of its next run, or null.</summary>
public sealed record TaskInfo(string Id, string Name, string Kind, string Instruction, TaskScheduleInfo Schedule, string? Person, bool Enabled,
    bool Running, string? NextRun, TaskRunInfo? LastRun);

/// <summary>The fields of a task to create or change; null leaves a field as it is (an empty <c>Person</c> means nobody in particular).</summary>
public sealed record TaskChanges(string? Name = null, string? Instruction = null, string? Schedule = null, string? Time = null, string? Date = null,
    IReadOnlyList<string>? Days = null, int? Hours = null, string? Person = null, bool? Enabled = null);

/// <summary>One result saved in the « Tâches » conversation: its number, the title (task and time), the local time and the result.</summary>
public sealed record TaskResultInfo(int Number, string Title, string Time, string Result);

/// <summary>How a Google sign-in ended: "restored", "tool_missing", "cancelled", "timeout", "invalid", "not_shared" or
/// "failed" ("none_running" for a cancel with nothing to stop),
/// its French message, and the state after it. Never holds a cookie value.</summary>
public sealed record GoogleSignInResult(string Outcome, string Message, ControlState State);

/// <summary>A check's outcome: "up_to_date", "ready", "failed" or "not_configured", its text (as Réglages shows it), the
/// version ready to install (or null) and the state after it.</summary>
public sealed record UpdateCheckInfo(string Outcome, string Status, string? UpdateReady, ControlState State);

/// <summary>A voice command: its name, notice label, the phrases the command model hears, those only heard in Gemma's
/// transcript, and the confidence threshold in use (trained or the default).</summary>
public sealed record CommandInfo(string Name, string Label, IReadOnlyList<string> Phrases, IReadOnlyList<string> TranscriptOnly,
    double Threshold, bool Trained);

/// <summary>What <c>run_command</c> did: the notice (« Commande : … », or why nothing was done) and the new state.</summary>
public sealed record CommandOutcome(string Name, bool Done, string Notice, ControlState State);

/// <summary>One training sample: what the model heard, whether it was the command, its lowest word confidence.</summary>
public sealed record CommandSampleInfo(string Heard, bool Recognized, double Confidence);

/// <summary>What training a command gave: recognized on every sample (then the threshold kept), and synonyms to try otherwise.</summary>
public sealed record TrainOutcome(string Name, bool Recognized, IReadOnlyList<CommandSampleInfo> Samples, double? Threshold,
    IReadOnlyList<string> Suggestions);

/// <summary>What the web view panel shows: a JPEG of the page, its title and address; empty when nothing is shown.</summary>
public sealed record WebViewImage(byte[]? Jpeg, string? Title, string? Url);

/// <summary>The web view panel in the state: whether it is shown and the page it shows.</summary>
public sealed record WebViewState(bool Visible, string? Title, string? Url, bool Expanded = false);

/// <summary>What <c>replay</c> plays: one entry, all of them, or nothing (stop).</summary>
public sealed record ReplayRequest(int? Entry, bool All, bool Stop);

/// <summary>What « Tout supprimer » did: how many conversations were removed, how many were kept because the night's memory check still
/// needs them (an exchange less than 24 h old), and the state after it.</summary>
public sealed record DeleteAllResult(int Deleted, ControlState State)
{
    public int Kept { get; init; }
}

/// <summary>A recognised voice, with what is kept about the person: their card, their sex (« homme », « femme » or empty) and the day the
/// voice was enrolled, which is the day the assistant entered their service (ISO date).</summary>
public sealed record SpeakerInfo(string Id, string Name)
{
    public string About { get; init; } = "";
    public string Sex { get; init; } = "";
    public string? InServiceSince { get; init; }
    /// <summary>Where the person is in the onboarding; null when it was never started.</summary>
    public ControlOnboardingProgress? Onboarding { get; init; }
}

/// <summary>A person's onboarding progress: the steps done (about, assistant, commands), whether all are, and whether it was put off
/// (<c>paused</c>, offered again), stopped (<c>stopped</c>) or refused for good (<c>never</c>); null while it has not been left.</summary>
public sealed record ControlOnboardingProgress(IReadOnlyList<string> Done, bool Finished, string? State);

/// <summary>A refusal to show to the agent (the same refusals as in the window).</summary>
public sealed class ControlException(string message) : Exception(message);

public enum AudioInjection { Recording, Microphone }

public sealed record ControlVoice(string Id, string Name);

/// <summary>A capture device offered by « Micro »: its id (what <c>microphone</c> takes) and its name.</summary>
public sealed record ControlMicrophone(string Id, string Name);

/// <summary>A step of « Mise en route » and how it is: "pending", "current", "completed" or "skipped".</summary>
public sealed record ControlSetupStep(string Id, string Status);

/// <summary>The latest crash known in this run: when, its one-line summary, whether the app ended with it (found at start)
/// or went on (the crash window), and the report's file name.</summary>
public sealed record ControlCrash(DateTimeOffset Time, string Summary, bool Fatal, string Report);

/// <summary>The « Nouveautés » banner: the version started for the first time and its changelog lines.</summary>
public sealed record ControlWhatsNew(string Version, IReadOnlyList<string> Lines);

/// <summary>A service line of the Serveur step: "answer", "transcription", "voice" or "web_search", its status ("ok",
/// "failed", "not_configured", "checking") and the French text shown.</summary>
public sealed record ControlSetupService(string Id, string Status, string Text);

/// <summary>« Mise en route »: whether it is open, the step shown, every step with its status, and whether it was done
/// on this computer (finished or closed once). The Micro step's preview and the Serveur step's lines too.</summary>
public sealed record ControlSetup
{
    public bool Open { get; init; }
    public string Step { get; init; } = "microphone";
    public IReadOnlyList<ControlSetupStep> Steps { get; init; } = [];
    public bool Done { get; init; }
    /// <summary>The Micro step's preview: "listening", "works", "silent", "denied" or "missing".</summary>
    public string? Microphone { get; init; }
    public IReadOnlyList<ControlSetupService> Services { get; init; } = [];
}

/// <summary>The registration open now: <see cref="Step"/> is "offer", "name", "confirm_name" or "sentence"; the name once
/// heard, and the sentence to read at the "sentence" step (with its number out of three).</summary>
public sealed record ControlRegistration(string Step, string? Name, string? Sentence, int? SentenceNumber);

/// <summary>The onboarding open now: who it is for, <see cref="Step"/> ("about", "assistant", "commands", or "offer" while the person is
/// asked whether to finish it) and what is asked.</summary>
public sealed record ControlOnboarding(string? ProfileId, string? Name, string Step, string? Question);

/// <summary>A relance said: its words, and whether they came from what the assistant knows of the user.</summary>
public sealed record ControlNudge(string Phrase, bool FromMemory);

public sealed record ControlState
{
    /// <summary>"transcribe" or "answer".</summary>
    public required string Mode { get; init; }
    public bool Speak { get; init; }
    public bool Relay { get; init; }
    public bool WebSearch { get; init; }
    public bool Conversation { get; init; }
    public bool RecognizeSpeakers { get; init; }
    public bool Expressive { get; init; }
    /// <summary>« Citer la mémoire »: answers tag the long-term memories they rely on.</summary>
    public bool CiteMemory { get; init; }
    /// <summary>« Réduire dans la zone de notification »: minimizing or closing the window hides it there and the assistant keeps
    /// running; off, minimizing leaves a taskbar button and closing quits.</summary>
    public bool MinimizeToTray { get; init; }
    /// <summary>The window is shown (false while it is hidden in the notification area).</summary>
    public bool WindowVisible { get; init; }
    /// <summary>« Accusé de réception »: a short spoken reaction plays when a hands-free question is submitted.</summary>
    public bool Acknowledge { get; init; }
    /// <summary>« Lire les pages web »: a confirmed search reads the result pages.</summary>
    public bool BrowsePages { get; init; }
    /// <summary>« Recherche automatique »: a decided search runs at once, without « oui / non ».</summary>
    public bool AutoSearch { get; init; }
    /// <summary>« Afficher la page web »: the panel showing the page being read.</summary>
    public bool ShowWebView { get; init; }
    /// <summary>« Carnets NotebookLM »: questions about the user's notebooks are answered from NotebookLM (relay only).</summary>
    public bool Notebooks { get; init; }
    /// <summary>Whether the proxy gives the notebooks; when not, <see cref="NotebooksStatus"/> says why.</summary>
    public bool NotebooksAvailable { get; init; }
    public string? NotebooksStatus { get; init; }
    /// <summary>The notebook titles known now (read from the proxy, kept a few minutes).</summary>
    public IReadOnlyList<string> NotebookTitles { get; init; } = [];
    /// <summary>A question about the notebooks waiting for the user to say which notebook, or null.</summary>
    public string? PendingNotebook { get; init; }
    /// <summary>« Transcription »: "whisper" or "gemma", as chosen; Gemma transcribes whenever Whisper is unavailable.</summary>
    public string Transcription { get; init; } = "gemma";
    /// <summary>WHISPER_URL is set, so choosing "whisper" takes effect.</summary>
    public bool WhisperAvailable { get; init; }
    /// <summary>The web view panel now.</summary>
    public WebViewState WebView { get; init; } = new(false, null, null);
    /// <summary>« Commandes vocales », and whether the command model is available (else <see cref="CommandModelStatus"/> says why).</summary>
    public bool VoiceCommands { get; init; }
    public bool CommandModelAvailable { get; init; }
    public string? CommandModelStatus { get; init; }
    /// <summary>The spoken answer is paused (⏸, « pause »).</summary>
    public bool Paused { get; init; }
    /// <summary>Asleep (« mets-toi en veille »): hands-free ignores everything but « reviens ».</summary>
    public bool Asleep { get; init; }
    /// <summary>Whether the headless browser (Edge or Chrome) can be used; when not, <see cref="BrowserStatus"/> says why.</summary>
    public bool BrowserAvailable { get; init; }
    public string? BrowserStatus { get; init; }
    public required string Chunking { get; init; }
    public IReadOnlyList<string> ChunkingOptions { get; init; } = [];
    /// <summary>« Réactivité »: "rapide", "equilibre" or "qualite".</summary>
    public required string Reactivity { get; init; }
    public IReadOnlyList<string> ReactivityOptions { get; init; } = [];
    /// <summary>How loud the assistant's own voice reaches the microphone (dB, microphone minus output level), once learned
    /// while it spoke; absent while unknown.</summary>
    public double? EchoGainDb { get; init; }
    /// <summary>The relay model's recent time to first token (ms, median of the last answers it continued); null before
    /// the first. Under <c>RELAY_FAST_MS</c>, Équilibré keeps the serial order.</summary>
    public double? RelayStartMs { get; init; }
    /// <summary>Whether the next relay answer opens its continuation early (speculative relay).</summary>
    public bool Speculating { get; init; }
    /// <summary>Where the voice list is read from (<c>VOICE_STUDIO_VOICES_URL</c>, or the address set with <c>voices_url</c>).</summary>
    public string VoicesUrl { get; init; } = "";
    public string? Voice { get; init; }
    public IReadOnlyList<ControlVoice> Voices { get; init; } = [];
    public bool Live { get; init; }
    public bool HandsFree { get; init; }
    /// <summary>The animated face is shown in the record card: true exactly when <see cref="VoiceDisplay"/> is "face".</summary>
    public bool Face { get; init; }
    /// <summary>« Affichage de la voix »: "face", "eye", "orb", "ring" or "waveform" (the active person's).</summary>
    public string VoiceDisplay { get; init; } = "face";
    public IReadOnlyList<string> VoiceDisplayOptions { get; init; } = [];
    /// <summary>The colour of "eye", "orb" and "ring": "auto", "red", "amber", "blue", "violet" or "green".</summary>
    public string VoiceDisplayColor { get; init; } = "auto";
    public IReadOnlyList<string> VoiceDisplayColorOptions { get; init; } = [];
    /// <summary>« Thème »: "system", "dark" or "light" (the choice, shared by the computer).</summary>
    public string Theme { get; init; } = "system";
    public IReadOnlyList<string> ThemeOptions { get; init; } = [];
    /// <summary>The theme shown now: "dark" or "light" (what "system" resolves to).</summary>
    public string ThemeApplied { get; init; } = "dark";
    /// <summary>« Micro »: "default" (the Windows default device) or the chosen capture device's id.</summary>
    public string Microphone { get; init; } = "default";
    /// <summary>The capture devices Windows offers now (id and name).</summary>
    public IReadOnlyList<ControlMicrophone> Microphones { get; init; } = [];
    /// <summary>The chosen device is not there (unplugged or disabled): the Windows default is used meanwhile.</summary>
    public bool MicrophoneMissing { get; init; }
    /// <summary>"off", "listening" (no speech) or "speech".</summary>
    public required string Listening { get; init; }
    public bool Recording { get; init; }
    public bool Generating { get; init; }
    public bool Speaking { get; init; }
    /// <summary>The search Gemma proposed, waiting for « oui » or « non ».</summary>
    public string? PendingSearch { get; init; }
    public int ConversationTurns { get; init; }
    /// <summary>Id of the current conversation.</summary>
    public string? ConversationId { get; init; }
    /// <summary>The project that owns the current conversation, or null when it is unassociated.</summary>
    public ProjectInfo? CurrentProject { get; init; }
    /// <summary>A spoken or text reply is pending for a project-name prompt.</summary>
    public bool ProjectNamePending { get; init; }
    /// <summary>The conversation whose project-name prompt is pending, or null.</summary>
    public string? PendingProjectConversationId { get; init; }
    /// <summary>The error card shown: its French title and what to do (null when none).</summary>
    public string? Error { get; init; }
    /// <summary>The card's stable kind: "microphone_denied", "microphone_missing", "server_unreachable", "server_timeout",
    /// "key_refused", "model_error", "voice_failed", "transcription_failed", "conversation_busy" or "generic".</summary>
    public string? ErrorKind { get; init; }
    /// <summary>The technical text under « Détails », keys removed.</summary>
    public string? ErrorDetail { get; init; }
    /// <summary>The ids of the card's buttons: "retry", "open_mic_settings", "checks", "open_server", "open_log".</summary>
    public IReadOnlyList<string>? ErrorActions { get; init; }
    /// <summary>"female", "male" (built-in heads) or the path of the avatar file in use.</summary>
    public string? FaceModel { get; init; }
    /// <summary>What the side bar shows: "conversations", "assistant", "settings", "voices", "server", "diagnostics", "tasks", "journal" or "about".</summary>
    public string? SideView { get; init; }
    /// <summary>What the main side bar shows: "conversations", "assistant" or "voices" ("settings" opens the Réglages window).</summary>
    public string? MainSideView { get; init; }
    /// <summary>The tool Outils shows (also while closed): "server", "diagnostics", "tasks", "journal" or "about".</summary>
    public string? ToolsView { get; init; }
    /// <summary>The Outils window is open.</summary>
    public bool ToolsWindowOpen { get; init; }
    /// <summary>The Réglages window is open.</summary>
    public bool SettingsWindowOpen { get; init; }
    /// <summary>The latest crash in this run (the crash window, or a report found at start), or null.</summary>
    public ControlCrash? LastCrash { get; init; }
    /// <summary>The « Nouveautés » banner while it shows (the version and its changelog lines), or null.</summary>
    public ControlWhatsNew? WhatsNew { get; init; }
    /// <summary>« Mise en route »: open, step, steps with their status, done.</summary>
    public ControlSetup Setup { get; init; } = new();
    /// <summary>The sample questions the empty conversation shows (empty when it shows none): ask one with ask_text.</summary>
    public IReadOnlyList<string> Suggestions { get; init; } = [];
    /// <summary>The page Réglages shows (also while closed): "listening", "answer", "web", "appearance" or "updates".</summary>
    public string SettingsPage { get; init; } = "listening";
    public bool SideBar { get; init; }
    public bool HistoryPane { get; init; }
    /// <summary>The turn the head is moving toward, in degrees (yaw in -180..180, pitch in -35..35).</summary>
    public double HeadYaw { get; init; }
    public double HeadPitch { get; init; }
    /// <summary>"off", "entry" or "all".</summary>
    public string Replaying { get; init; } = "off";
    /// <summary>The app version, as shown under its name in the side bar (e.g. "0.1.2").</summary>
    public string Version { get; init; } = "";
    /// <summary>Server settings were saved (Serveur view or set_server_settings) and apply only after a restart.</summary>
    public bool RestartNeeded { get; init; }
    /// <summary>The entry being replayed, when one is.</summary>
    public int? ReplayingEntry { get; init; }
    /// <summary>The window's step-by-step voice enrolment is open.</summary>
    public bool Enrolling { get; init; }
    /// <summary>Number of recognised voices.</summary>
    public int Speakers { get; init; }
    /// <summary>The recognised voice whose settings are in force (its id and first name); both null for the guest.</summary>
    public string? ActiveProfileId { get; init; }
    public string? ActiveProfileName { get; init; }
    /// <summary>The assistant's name, sex (« homme » or « femme »), character and « tu » (false: « vous ») for the active person: their
    /// own choices, else the computer's values.</summary>
    public string AssistantName { get; init; } = "";
    public string AssistantSex { get; init; } = "homme";
    public string AssistantCharacter { get; init; } = "";
    public bool AssistantTutoiement { get; init; } = true;
    /// <summary>« Proposer un profil aux nouvelles voix »: an unrecognised voice is offered a profile once per session.</summary>
    public bool OfferProfiles { get; init; }
    /// <summary>« Accueil d'une nouvelle voix »: "ask_name" (the name is asked right away) or "sentences" (a profile is offered, then
    /// three sentences are read).</summary>
    public string NewVoiceMode { get; init; } = "ask_name";
    public IReadOnlyList<string> NewVoiceModeOptions { get; init; } = [];
    /// <summary>« Saluer au démarrage »: the assistant says a short introduction when the app has started.</summary>
    public bool StartupGreeting { get; init; }
    /// <summary>« Relances »: the assistant invites the user to talk at launch and after a long silence.</summary>
    public bool Nudges { get; init; }
    /// <summary>« Tâches programmées »: scheduled tasks run at their time.</summary>
    public bool ScheduledTasks { get; init; }
    /// <summary>« Émotion de la voix »: the model chooses each conversation's tone and the voice follows it (belongs to the active person).</summary>
    public bool VoiceEmotion { get; init; }
    /// <summary>The current conversation's emotion (neutre, calme, joyeux, enthousiaste, compatissant or serieux), or null when the model chose none yet.</summary>
    public string? Emotion { get; init; }
    /// <summary>« Archiver après 24 h »: conversations without an exchange for a day are listed in the folded « Archives » group.</summary>
    public bool ArchiveConversations { get; init; }
    public string ProjectsRoot { get; init; } = "";
    /// <summary>How many scheduled tasks there are (the memory check included).</summary>
    public int TaskCount { get; init; }
    /// <summary>The name and local time (ISO) of the next task due, or null when none is.</summary>
    public string? NextTask { get; init; }
    public string? NextTaskAt { get; init; }
    /// <summary>The name of the task running now, or null.</summary>
    public string? RunningTask { get; init; }
    /// <summary>Seconds until the next relance (0 when it waits for a free moment); absent when none is planned.</summary>
    public double? NextNudgeSeconds { get; init; }
    /// <summary>The registration offer or spoken enrolment that is open now; null when none is.</summary>
    public ControlRegistration? Registration { get; init; }
    /// <summary>The onboarding that is open now (who, step, question); null when none is.</summary>
    public ControlOnboarding? Onboarding { get; init; }
    /// <summary>A « Vérifications » run is going (started by the window or by an agent).</summary>
    public bool ChecksRunning { get; init; }
    /// <summary>When the last check run finished, when there was one.</summary>
    public DateTimeOffset? ChecksAt { get; init; }
    /// <summary>How many checks of the last run failed (a not-configured check is not one).</summary>
    public int ChecksFailed { get; init; }
    /// <summary>The French labels of those failed checks.</summary>
    public IReadOnlyList<string> ChecksFailedNames { get; init; } = [];
    /// <summary>« Vérifier les mises à jour »: new versions are looked for on their own.</summary>
    public bool AutoUpdate { get; init; }
    /// <summary>The version downloaded, verified and ready to install (install_update), or null.</summary>
    public string? UpdateReady { get; init; }
    /// <summary>When the last update check ended, when there was one.</summary>
    public DateTimeOffset? UpdateLastCheck { get; init; }
    /// <summary>The last check's outcome (« À jour », « Version x.y.z prête », the error), or why checks are off.</summary>
    public string? UpdateStatus { get; init; }
    /// <summary>An update was asked for and waits for a quiet moment to install.</summary>
    public bool UpdateInstalling { get; init; }
    /// <summary>The proxy's NotebookLM login: "ok", "expired" (a Google sign-in is needed: google_sign_in) or "signing_in".</summary>
    public string NotebooksAuth { get; init; } = "ok";
}

/// <summary>What <c>run_checks</c> answers: the same lines and wording as the « Vérifications » view, plus the summary.</summary>
public sealed record CheckResult(
    bool Running, DateTimeOffset? At, int OkCount, int FailedCount, int SkippedCount, string Summary, bool CanTranscribe, bool CanAnswer,
    IReadOnlyList<CheckLineInfo> Steps);

/// <summary>One check line as the window shows it.</summary>
/// <summary>One server setting as an agent reads it. <see cref="Value"/> is null for a key or token (only
/// <see cref="IsSet"/> says whether it has one); the value is the one after the next start.</summary>
public sealed record ServerSettingInfo(string Key, string Group, string Label, string Kind, string? Value, bool IsSet,
    bool Overridden, bool PendingRestart)
{
    /// <summary>What the setting does, the value it takes and its default (the window's tooltip).</summary>
    public string Help { get; init; } = "";
}

/// <summary>The server settings, whether a restart is needed to apply what was saved, and where the user's overrides are.</summary>
public sealed record ServerSettingsResult(IReadOnlyList<ServerSettingInfo> Settings, bool RestartNeeded, string OverridesPath);

public sealed record CheckLineInfo(string Id, string Label, string Status, bool Ok, bool Failed, bool Skipped, string? Detail, double ElapsedMs)
{
    /// <summary>What the check tests and what to do when it fails (the window's tooltip).</summary>
    public string Help { get; init; } = "";
}

/// <summary>What <c>get_log</c> answers: the log lines, newest first, with key values hidden.</summary>
public sealed record LogResult(string Path, int TotalLines, IReadOnlyList<LogLineInfo> Lines);

/// <summary>One log line; <see cref="Failed"/> is what the window draws in red.</summary>
public sealed record LogLineInfo(string Text, bool Failed);

/// <summary>Options to change; null leaves one unchanged.</summary>
public sealed record ControlOptions
{
    public PipelineMode? Mode { get; init; }
    public bool? Speak { get; init; }
    public bool? Relay { get; init; }
    public bool? WebSearch { get; init; }
    public bool? Conversation { get; init; }
    public bool? RecognizeSpeakers { get; init; }
    public bool? OfferProfiles { get; init; }
    /// <summary>"ask_name" or "sentences" (checked by the tool).</summary>
    public string? NewVoiceMode { get; init; }
    public bool? StartupGreeting { get; init; }
    /// <summary>The active person's assistant name (empty: back to the computer's), sex (« homme » or « femme », checked by the tool),
    /// character (a prompt; empty: none) and « tu » (false: « vous »).</summary>
    public string? AssistantName { get; init; }
    public string? AssistantSex { get; init; }
    public string? AssistantCharacter { get; init; }
    public bool? AssistantTutoiement { get; init; }
    /// <summary>« Relances » on (true) or off (false).</summary>
    public bool? Nudges { get; init; }
    /// <summary>« Tâches programmées » on (true) or off (false).</summary>
    public bool? ScheduledTasks { get; init; }
    /// <summary>« Émotion de la voix » on (true) or off (false).</summary>
    public bool? VoiceEmotion { get; init; }
    /// <summary>« Archiver après 24 h » on (true) or off (false).</summary>
    public bool? ArchiveConversations { get; init; }
    public string? ProjectsRoot { get; init; }
    /// <summary>« Vérifier les mises à jour » on (true) or off (false).</summary>
    public bool? AutoUpdate { get; init; }
    public bool? Expressive { get; init; }
    public bool? CiteMemory { get; init; }
    public bool? MinimizeToTray { get; init; }
    public bool? Acknowledge { get; init; }
    public bool? BrowsePages { get; init; }
    public bool? AutoSearch { get; init; }
    public bool? ShowWebView { get; init; }
    public bool? Notebooks { get; init; }
    public bool? VoiceCommands { get; init; }
    /// <summary>« Transcription »: "whisper" or "gemma" (checked by the tool).</summary>
    public string? Transcription { get; init; }
    public string? Chunking { get; init; }
    /// <summary>« Réactivité »: "rapide", "equilibre" or "qualite" (checked by the adapter).</summary>
    public string? Reactivity { get; init; }
    /// <summary>The address the voice list is read from: an absolute http(s) URL (checked by the tool and the adapter).</summary>
    public string? VoicesUrl { get; init; }
    /// <summary>A voice id or name from <see cref="ControlState.Voices"/>.</summary>
    public string? Voice { get; init; }
    public bool? Live { get; init; }
    public bool? HandsFree { get; init; }
    /// <summary>Show (true) or hide (false) the animated face: true chooses the "face" style, false the "waveform". A
    /// <see cref="VoiceDisplay"/> given with it wins.</summary>
    public bool? Face { get; init; }
    /// <summary>« Affichage de la voix »: "face", "eye", "orb", "ring" or "waveform" (checked by the tool and the adapter).</summary>
    public string? VoiceDisplay { get; init; }
    /// <summary>The colour of "eye", "orb" and "ring": "auto", "red", "amber", "blue", "violet" or "green".</summary>
    public string? VoiceDisplayColor { get; init; }
    /// <summary>« Thème »: "system", "dark" or "light" (checked by the tool and the adapter).</summary>
    public string? Theme { get; init; }
    /// <summary>« Micro »: "default" or a capture device's id (or exact name) from the state's microphones.</summary>
    public string? Microphone { get; init; }
    /// <summary>Start (true) or stop (false) hands-free listening.</summary>
    public bool? Listening { get; init; }
    /// <summary>"female", "male", or the path of a .vrm / .glb file.</summary>
    public string? FaceModel { get; init; }
    /// <summary>"conversations", "assistant", "settings", "voices", "server", "diagnostics", "tasks", "journal" or "about"; also opens the side bar.</summary>
    public string? SideView { get; init; }
    /// <summary>Open or activate (true) or close (false) the Outils window.</summary>
    public bool? ToolsWindow { get; init; }
    /// <summary>Open or activate (true) or close (false) the Réglages window.</summary>
    public bool? SettingsWindow { get; init; }
    /// <summary>"listening", "answer", "web", "appearance" or "updates": opens Réglages on that page.</summary>
    public string? SettingsPage { get; init; }
    public bool? SideBar { get; init; }
    public bool? HistoryPane { get; init; }
}

/// <summary>A notebook opened by <c>open_notebook</c>: which one, the address opened, and whether Chrome opened it.</summary>
public sealed record NotebookOpened(string Id, string Title, string Address, bool Chrome);

/// <summary>A submitted question: its id, and the task that ends with its outcome.</summary>
public sealed record QuestionTicket(string Id, Task<QuestionResult> Completion);

public sealed record QuestionResult
{
    public required string Id { get; init; }
    /// <summary>"completed", "failed", "replaced" (by a newer question), "stopped", "empty" (nothing
    /// came back), "dropped" (microphone audio too short to be a question), "echo" (the assistant's own voice,
    /// heard over its answer) or "registration" (it was the reply to a voice registration that is open: <c>Answer</c> is what
    /// the assistant said next, <c>Error</c> why a text reply was refused where the voice is needed).</summary>
    public required string Status { get; init; }
    public string? Question { get; init; }
    public string? Answer { get; init; }
    public IReadOnlyList<string> Searches { get; init; } = [];
    public string? ProposedSearch { get; init; }
    public string? Error { get; init; }
    public AnswerStats? Stats { get; init; }
    /// <summary>The long-term memories the proxy gave the model for this answer, with whether the answer cites each.</summary>
    public IReadOnlyList<CitedMemory> Memories { get; init; } = [];
    /// <summary>The web pages read for this answer (« Lire les pages web »): title and address.</summary>
    public IReadOnlyList<Core.Browsing.PageVisit> Pages { get; init; } = [];
    /// <summary>The notebook asked for this answer (« Carnets NotebookLM »), or null.</summary>
    public string? Notebook { get; init; }
    /// <summary>The notebook lines of the answer: the notebook asked, the sources cited, the notebooks created.</summary>
    public IReadOnlyList<Core.Notebooks.NotebookLine> Notebooks { get; init; } = [];
}

/// <summary>The current conversation as <c>get_history</c> returns it.</summary>
public sealed record HistoryPage
{
    public required string ConversationId { get; init; }
    public required string Title { get; init; }
    /// <summary>Newest first.</summary>
    public IReadOnlyList<HistoryItem> Entries { get; init; } = [];
}

/// <summary>A saved conversation as <c>list_conversations</c> returns it.</summary>
public sealed record ConversationInfo
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public DateTimeOffset LastUsed { get; init; }
    public int Exchanges { get; init; }
    public bool Current { get; init; }
    /// <summary>Listed in the « Archives » group (no exchange for 24 h, with « Archiver après 24 h » on).</summary>
    public bool Archived { get; init; }
}

/// <summary>A project folder known to the app.</summary>
public sealed record ProjectInfo(string Id, string Name, string Folder);

/// <summary>The result of creating a project or associating the current conversation with one.</summary>
public sealed record ProjectOperationResult(ProjectInfo Project, string ConversationId, string DocumentPath, bool DocumentSaved);

public sealed record HistoryItem
{
    /// <summary>"exchange" or "transcript".</summary>
    public required string Kind { get; init; }
    public int? Number { get; init; }
    public string? Question { get; init; }
    public string? Answer { get; init; }
    public string? Text { get; init; }
    public IReadOnlyList<string> Searches { get; init; } = [];
    public int? Turn { get; init; }
    public string? Speaker { get; init; }
    public bool FromControl { get; init; }
    public AnswerStats? Stats { get; init; }
    /// <summary>The question recording was saved (spoken questions).</summary>
    public bool HasQuestionAudio { get; init; }
    /// <summary>The answer's voice was saved (answers read aloud, once the voice has ended).</summary>
    public bool HasAnswerAudio { get; init; }
    /// <summary>The emotion this answer was spoken with (neutre, calme, joyeux, enthousiaste, compatissant or serieux), or null.</summary>
    public string? Emotion { get; init; }
}
