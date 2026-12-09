using System.Text.Json;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Presentation;
using System.Text.Json.Serialization;

namespace PersonalAssistant.VoiceChat.Core.Configuration;

/// <summary>How an answer is cut into Voice Studio requests.</summary>
public static class TtsChunking
{
    public const string Sentences = "sentences";
    public const string First = "first";
    public const string Block = "block";

    /// <summary>(id, label, help) in display order.</summary>
    public static readonly IReadOnlyList<(string Id, string Label, string Help)> All =
    [
        (Sentences, "Phrase par phrase", "Lecture morceau par morceau pendant que la réponse s'écrit : le son démarre le plus tôt, mais avec une coupure à chaque phrase."),
        (First, "1re phrase + reste", "La première phrase est lue dès qu'elle est écrite, puis tout le reste de la réponse est synthétisé d'un bloc : une seule coupure."),
        (Block, "Tout d'un coup", "Toute la réponse est synthétisée en une fois quand elle est complète : le rendu le plus naturel, mais le son démarre plus tard."),
    ];

    public static bool IsKnown(string? id) => id is Sentences or First or Block;
}

/// <summary>« Réactivité »: how eager the answer pipeline is for speed over depth.</summary>
public static class Reactif
{
    public const string Rapide = "rapide";
    public const string Equilibre = "equilibre";
    public const string Qualite = "qualite";

    /// <summary>The pipeline setting's id ("1"/"2"/"3") for a stored Réactivité; unknown ids read Équilibré.</summary>
    public static string PipelineId(string? id) => id switch
    {
        Rapide => "1",
        Qualite => "3",
        _ => "2",
    };

    /// <summary>(id, label, help) in display order.</summary>
    public static readonly IReadOnlyList<(string Id, string Label, string Help)> All =
    [
        (Rapide, "Rapide", "Réponse la plus rapide : pause plus courte pour envoyer la question, relais commencé d'avance, et modèle de relais plus petit si CONTINUE_MODEL_FAST est fixé."),
        (Equilibre, "Équilibré", "Comme aujourd'hui, mais le relais du modèle avancé est demandé en parallèle de l'introduction : la suite arrive pendant qu'elle est encore lue."),
        (Qualite, "Qualité", "Comportement habituel, pause complète de 900 ms : le relais n'est demandé qu'une fois l'introduction terminée."),
    ];

    public static bool IsKnown(string? id) => id is Rapide or Equilibre or Qualite;
}

/// <summary>UI choices remembered between runs.</summary>
public sealed record UserPreferences
{
    public string? Voice { get; init; }
    public string Chunking { get; init; } = TtsChunking.Sentences;
    /// <summary>« Réactivité »: "rapide", "equilibre" (default) or "qualite" (<see cref="Reactif"/>).</summary>
    public string Reactivity { get; init; } = Reactif.Equilibre;
    /// <summary>Where the voice list is read from, when the user changed it (null: <c>VOICE_STUDIO_VOICES_URL</c>).</summary>
    public string? VoicesUrl { get; init; }
    public bool Expressive { get; init; } = true;
    /// <summary>« Émotion de la voix »: the model chooses the conversation's tone and the voice follows it (the guest's copy; default on).</summary>
    public bool VoiceEmotion { get; init; } = true;
    // Relay became on by default: stored under a new key so files saved with the old
    // default (false) start on, like the web UI's ".v2" storage key.
    [JsonPropertyName("relayV2")]
    public bool Relay { get; init; } = true;
    /// <summary>"Recherche web", used with relay only.</summary>
    public bool WebSearch { get; init; } = true;
    /// <summary>"Conversation": Répondre answers keep the previous turns (off = one question at a time).</summary>
    public bool Conversation { get; init; }
    /// <summary>"Reconnaître les voix": Répondre answers call a recognised speaker by name.</summary>
    public bool RecognizeSpeakers { get; init; } = true;
    /// <summary>« Mains libres »: on by default, so a first start listens at once (listening resumes at launch while it is on).</summary>
    public bool HandsFree { get; init; } = true;
    public bool LiveEnabled { get; init; } = true;
    /// <summary>The talking face in the record card (off: the level waveform). Kept equal to
    /// <c>VoiceDisplay == "face"</c> so an older build reading this file sees a sensible value; the style is
    /// <see cref="VoiceDisplay"/>.</summary>
    public bool Face { get; init; } = true;
    /// <summary>« Affichage de la voix »: "face", "eye", "orb", "ring" or "waveform". Null in a file saved before styles
    /// existed: <see cref="Load"/> then takes it from <see cref="Face"/>.</summary>
    public string? VoiceDisplay { get; init; }
    /// <summary>The colour of Œil, Orbe and Anneau: "auto", "red", "amber", "blue", "violet" or "green".</summary>
    public string VoiceDisplayColor { get; init; } = VoiceDisplayColors.Auto;
    /// <summary>« Thème »: "system" (default, follows the Windows app mode), "dark" or "light". Shared by the computer.</summary>
    public string Theme { get; init; } = ThemeChoices.System;
    /// <summary>« Micro »: the capture device's id, or "" for « Par défaut (Windows) ». Shared by the computer.</summary>
    public string Microphone { get; init; } = "";
    /// <summary>The VRM avatar file used for the face; null for the built-in head.</summary>
    public string? FaceModelPath { get; init; }
    /// <summary>« Recherche automatique »: a decided search runs at once, without asking « oui / non » (default on).</summary>
    public bool AutoSearch { get; init; } = true;
    /// <summary>« Commandes vocales »: short spoken commands recognized on the PC and run at once (default on).</summary>
    public bool VoiceCommands { get; init; } = true;
    /// <summary>« Afficher la page web »: the panel showing the page being read (default on).</summary>
    public bool ShowWebView { get; init; } = true;
    /// <summary>« Carnets NotebookLM »: questions about the user's notebooks are answered from NotebookLM (relay only).</summary>
    public bool Notebooks { get; init; } = true;
    /// <summary>« Lire les pages web »: a confirmed search opens and reads the result pages (default on).</summary>
    public bool BrowsePages { get; init; } = true;
    /// <summary>« Citer la mémoire »: ask the proxy for memory citation tags in answers (default on).</summary>
    public bool CiteMemory { get; init; } = true;
    /// <summary>« Accusé de réception »: a short spoken reaction plays when a hands-free question is submitted (default on).</summary>
    public bool Acknowledge { get; init; } = true;
    /// <summary>« Réduire dans la zone de notification »: minimizing or closing the window hides it to the notification area
    /// and the assistant keeps running (default on); off, minimizing leaves a taskbar button and closing quits.</summary>
    public bool MinimizeToTray { get; init; } = true;
    /// <summary>The notice « l'assistant reste actif dans la zone de notification » was shown once: an internal flag, not a
    /// setting the user chooses.</summary>
    public bool TrayNoticeShown { get; init; }
    /// <summary>« Mise en route » was finished or closed: an internal flag. Missing in a file written before it existed,
    /// it reads as true (that computer is already set up); with no file at all, false (the first start).</summary>
    public bool? SetupDone { get; init; }
    /// <summary>The file name of the last crash report offered at start (each is offered once): an internal flag.</summary>
    public string? LastCrashOffered { get; init; }
    /// <summary>The version started last on this computer, so « Nouveautés » shows once per newer version: an internal flag.
    /// Missing (null) in a file written before it existed.</summary>
    public string? LastSeenVersion { get; init; }
    /// <summary>« Transcription »: who turns a recording into text, "whisper" (default; Whisper, when
    /// WHISPER_URL is set) or "gemma".</summary>
    public string Transcriber { get; init; } = "whisper";
    /// <summary>The built-in head used when there is no avatar: "male" (default) or "female".</summary>
    public string FaceBuiltIn { get; init; } = "male";
    /// <summary>What the guest chose for the assistant (Assistant › Identité with nobody recognised): the computer's values over
    /// <c>.env</c>, which a person who chose nothing follows. Null: the <c>.env</c> value.</summary>
    public string? AssistantName { get; init; }
    public string? AssistantSex { get; init; }
    public string? AssistantCharacter { get; init; }
    public bool? AssistantTutoiement { get; init; }
    /// <summary>« Proposer un profil aux nouvelles voix »: an unrecognised voice is offered a profile once per session
    /// (default on, shared by the computer).</summary>
    public bool OfferProfiles { get; init; } = true;
    /// <summary>« Accueil d'une nouvelle voix »: <c>ask_name</c> (default: the name is asked right away and the voice print
    /// made from the conversation) or <c>sentences</c> (a profile is offered, then three sentences are read). Shared by the
    /// computer.</summary>
    public string NewVoiceMode { get; init; } = Speakers.NewVoiceModes.Default;
    /// <summary>« Saluer au démarrage »: the assistant says a short introduction when the app has started (default on).</summary>
    public bool StartupGreeting { get; init; } = true;
    /// <summary>« Relances »: the assistant invites the user to talk at launch and after a long silence (default on, shared by
    /// the computer).</summary>
    public bool Nudges { get; init; } = true;
    /// <summary>« Tâches programmées »: the assistant runs its scheduled tasks (the memory check and the user's instructions) at their
    /// time while the app runs (default on, shared by the computer).</summary>
    public bool ScheduledTasks { get; init; } = true;
    /// <summary>« Archiver les conversations après 24 h »: a conversation whose newest exchange is more than a day old is listed in the
    /// folded « Archives » group (default on, shared by the computer).</summary>
    public bool ArchiveConversations { get; init; } = true;
    public string ProjectsRoot { get; init; } = "";
    /// <summary>« Vérifier les mises à jour »: versions published on GitHub are looked for, downloaded and offered (default on,
    /// shared by the computer). Nothing is installed without « Mettre à jour ».</summary>
    public bool AutoUpdate { get; init; } = true;
    /// <summary>The last phrase said at launch, so two launches in a row differ: an internal value, not a setting.</summary>
    public string? LastGreeting { get; init; }
    /// <summary>Width of the side bar in pixels (the divider's position).</summary>
    public double ListPaneWidth { get; init; } = 300;
    /// <summary>Height of the web view docked under the chat messages (right pane), in pixels (the divider's position).</summary>
    public double WebViewHeight { get; init; } = 260;
    /// <summary>What the side bar shows: "conversations", "assistant", "settings", "voices", "server", "diagnostics" or "journal".</summary>
    public string SideView { get; init; } = "conversations";
    /// <summary>The side bar is shown (the activity bar always is).</summary>
    public bool SideBarOpen { get; init; } = true;
    /// <summary>Width of the conversation history pane on the right, in pixels.</summary>
    public double HistoryPaneWidth { get; init; } = 420;
    /// <summary>The conversation history pane on the right is shown.</summary>
    public bool HistoryOpen { get; init; } = true;

    /// <summary>The per-person part of these preferences (what the guest uses).</summary>
    public PersonalSettings ToPersonal() => PersonalSettings.From(this);

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PersonalAssistantVoiceChat", "preferences.json");

    /// <summary>Where the app kept its preferences before it was renamed.</summary>
    internal static string LegacyDefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Gemma4Transcribe", "preferences.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Loads the file; a missing or unreadable file gives the defaults, and an unknown
    /// chunking or reactivity value falls back to its default ("sentences", "equilibre").</summary>
    public static UserPreferences Load(string path)
    {
        // The app was renamed from Gemma4Transcribe: read the old file until the first save.
        if (path == DefaultPath && !File.Exists(path) && File.Exists(LegacyDefaultPath))
            path = LegacyDefaultPath;
        UserPreferences prefs;
        var existed = File.Exists(path);
        try
        {
            prefs = File.Exists(path)
                ? JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(path), Json) ?? new()
                : new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            prefs = new();
        }
        if (!TtsChunking.IsKnown(prefs.Chunking)) prefs = prefs with { Chunking = TtsChunking.Sentences };
        if (!Reactif.IsKnown(prefs.Reactivity)) prefs = prefs with { Reactivity = Reactif.Equilibre };
        var display = VoiceDisplays.Resolve(prefs.VoiceDisplay, prefs.Face);
        prefs = prefs with { VoiceDisplay = display, Face = display == VoiceDisplays.Face, VoiceDisplayColor = VoiceDisplayColors.Resolve(prefs.VoiceDisplayColor) };
        prefs = prefs with { Theme = ThemeChoices.Resolve(prefs.Theme) };
        if (prefs.VoicesUrl is not null && AppSettings.NormalizeUrl(prefs.VoicesUrl) is null) prefs = prefs with { VoicesUrl = null };
        if (prefs.SetupDone is null) prefs = prefs with { SetupDone = existed };
        return prefs;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
