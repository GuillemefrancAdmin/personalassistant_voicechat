using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Per-person settings: who is the active profile, and which remembered settings follow them (see the
/// user-profiles capability). The behaviour settings are plain properties of this view model; switching the profile
/// saves them under the outgoing profile and sets them from the incoming one, so every binding and every control
/// tool keeps working on "the settings in force".</summary>
public sealed partial class MainViewModel
{
    /// <summary>Each recognised voice's settings, next to the preferences.</summary>
    private ProfileSettingsStore _profileSettings = null!;
    /// <summary>The guest's settings: the ones in preferences.json. Kept here while a person is active, so that file
    /// never receives a person's choices.</summary>
    private PersonalSettings _guest = new();

    /// <summary>The id of the recognised voice whose settings are in force, or null for the guest.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ActiveProfileName), nameof(ActiveProfileLabel), nameof(IsGuest), nameof(SettingsOwnerLabel))]
    public partial string? ActiveProfileId { get; set; }

    /// <summary>The first name of the active profile (read from the voice list, so a rename shows at once), or null.</summary>
    public string? ActiveProfileName => ActiveProfileId is null
        ? null
        : _speakers.Store?.Profiles.FirstOrDefault(p => p.Id == ActiveProfileId)?.Name;

    /// <summary>What the window shows for the active profile.</summary>
    public string ActiveProfileLabel => ActiveProfileName ?? Strings.Main_Invite_Name;

    public bool IsGuest => ActiveProfileId is null;

    /// <summary>The subtitle of Réglages: whose settings these are.</summary>
    public string SettingsOwnerLabel => ActiveProfileName is { } name ? string.Format(Strings.Profiles_ParametresDe, name) : Strings.Profiles_ParametresDeLInvite;

    /// <summary>The menu under the active profile in the side bar is unfolded.</summary>
    [ObservableProperty]
    public partial bool ProfileMenuOpen { get; set; }

    /// <summary>Unfolds or folds the active-profile menu.</summary>
    [RelayCommand]
    private void ToggleProfileMenu() => ProfileMenuOpen = !ProfileMenuOpen;

    /// <summary>The choices above the active profile at the bottom of the side bar are unfolded.</summary>
    [ObservableProperty]
    public partial bool BottomProfileMenuOpen { get; set; }

    /// <summary>Unfolds or folds the active-profile choices at the bottom of the side bar.</summary>
    [RelayCommand]
    private void ToggleBottomProfileMenu() => BottomProfileMenuOpen = !BottomProfileMenuOpen;

    /// <summary>The voices the active-profile menu offers (« Invité » comes first, in the window).</summary>
    public ObservableCollection<SpeakerProfileViewModel> ProfileChoices => SpeakerProfiles;

    /// <summary>« Proposer un profil aux nouvelles voix » (shared by the computer, on by default).</summary>
    [ObservableProperty]
    public partial bool OfferProfiles { get; set; } = true;

    partial void OnOfferProfilesChanged(bool value) => QueueSave();

    /// <summary>« Accueil d'une nouvelle voix »: <c>ask_name</c> or <c>sentences</c> (shared by the computer).</summary>
    [ObservableProperty]
    public partial string NewVoiceMode { get; set; } = NewVoiceModes.Default;

    partial void OnNewVoiceModeChanged(string value)
    {
        var id = NewVoiceModes.Normalize(value) ?? NewVoiceModes.Default;
        if (id != value)
        {
            NewVoiceMode = id;
            return;
        }
        QueueSave();
    }

    /// <summary>The choices of « Accueil d'une nouvelle voix ».</summary>
    public IReadOnlyList<ChunkingOption> NewVoiceModeOptions { get; } =
        [.. NewVoiceModes.All.Select(m => new ChunkingOption(m.Id, m.Label, ""))];

    /// <summary>« Saluer au démarrage » (shared by the computer, on by default).</summary>
    [ObservableProperty]
    public partial bool StartupGreeting { get; set; } = true;

    partial void OnStartupGreetingChanged(bool value) => QueueSave();

    /// <summary>The last phrase said at launch (an internal value kept so two launches in a row differ).</summary>
    private string? _lastGreeting;

    private void InitProfiles(UserPreferences prefs, string preferencesPath)
    {
        OfferProfiles = prefs.OfferProfiles;
        NewVoiceMode = NewVoiceModes.Normalize(prefs.NewVoiceMode) ?? NewVoiceModes.Default;
        StartupGreeting = prefs.StartupGreeting;
        NudgesEnabled = prefs.Nudges;
        ScheduledTasksEnabled = prefs.ScheduledTasks;
        ArchiveConversations = prefs.ArchiveConversations;
        _lastGreeting = prefs.LastGreeting;
        _profileSettings = new ProfileSettingsStore(ProfileSettingsStore.PathNextTo(Path.GetFullPath(preferencesPath)));
        if (_profileSettings.BrokenFileMovedTo is { } moved)
            AppLog.Write($"profile settings unreadable, set aside as {moved}");
        _guest = prefs.ToPersonal();
        ApplyOwn(_guest); // the guest's identity choices, until a voice is recognised
        InitRegistration();
        InitOnboarding();
    }

    /// <summary>The per-person settings as they are now.</summary>
    private PersonalSettings CurrentPersonal() => _own with
    {
        Voice = string.IsNullOrEmpty(Voice) ? null : Voice,
        Chunking = TtsChunkingId,
        Reactivity = ReactivityId,
        Expressive = Expressive,
        VoiceEmotion = VoiceEmotion,
        Relay = Relay,
        WebSearch = WebSearch,
        BrowsePages = BrowsePages,
        AutoSearch = AutoSearch,
        CiteMemory = CiteMemory,
        Conversation = ConversationEnabled,
        Acknowledge = AcknowledgeEnabled,
        Transcriber = UseWhisper ? Transcribers.Whisper : Transcribers.Gemma,
        Face = FaceEnabled,
        VoiceDisplay = VoiceDisplay,
        VoiceDisplayColor = VoiceDisplayColor,
        FaceModelPath = _faceModelPath,
        FaceBuiltIn = _builtInHead,
    };

    /// <summary>Puts these settings in force. The properties' own handlers do the rest (warm-up, pauses, saving).</summary>
    private void ApplyPersonal(PersonalSettings s)
    {
        s = s.Sanitized();
        ApplyOwn(s);
        Voice = s.Voice ?? "";
        TtsChunkingId = s.Chunking;
        ReactivityId = s.Reactivity;
        Expressive = s.Expressive;
        VoiceEmotion = s.VoiceEmotion;
        Relay = s.Relay;
        WebSearch = s.WebSearch;
        BrowsePages = s.BrowsePages;
        AutoSearch = s.AutoSearch;
        CiteMemory = s.CiteMemory;
        ConversationEnabled = s.Conversation;
        AcknowledgeEnabled = s.Acknowledge;
        UseWhisper = s.Transcriber != Transcribers.Gemma;
        VoiceDisplay = s.VoiceDisplay ?? VoiceDisplays.Resolve(null, s.Face);
        VoiceDisplayColor = s.VoiceDisplayColor;
        var path = string.IsNullOrWhiteSpace(s.FaceModelPath) ? null : s.FaceModelPath;
        var head = s.FaceBuiltIn == FemaleHead ? FemaleHead : MaleHead;
        if (path != _faceModelPath || head != _builtInHead)
        {
            _builtInHead = head;
            _ = LoadFaceModelAsync(path);
        }
    }

    /// <summary>Makes <paramref name="id"/> (a voice id, or null for the guest) the active profile. Returns false when
    /// nothing changed: already active, or no such voice. <paramref name="flush"/> saves the outgoing settings first
    /// (false when their owner was just deleted).</summary>
    internal bool ApplyProfile(string? id, string cause, bool flush = true)
    {
        if (id == ActiveProfileId) return false;
        string? name = null;
        if (id is not null)
        {
            name = _speakers.Store?.Profiles.FirstOrDefault(p => p.Id == id)?.Name;
            if (name is null) return false;
        }
        if (flush) SavePreferences(); // the outgoing profile keeps what was chosen
        var next = id is null ? _guest : _profileSettings.GetOrCopy(id, _guest);
        ActiveProfileId = id;
        ApplyPersonal(next);
        AppLog.Write($"profile: {name ?? "invité"} ({cause})");
        Report("profile_changed", new { id, name, cause });
        return true;
    }

    /// <summary>The settings a recognised person's answer uses, called by the pipeline once their voice is known (on a
    /// background thread). Null for the active profile: the request already carries its values.</summary>
    private PersonalSettings? ProfileSettingsFor(string id) =>
        id == ActiveProfileId ? null : _profileSettings.GetOrCopy(id, _guest);

    /// <summary>The control point's set_active_profile and the window's menu: null, or why nothing changed.</summary>
    internal string? SetActiveProfileById(string? id, string cause)
    {
        if (!string.IsNullOrEmpty(id) && _speakers.Store?.Profiles.All(p => p.Id != id) != false)
            return $"No voice has the id \"{id}\".";
        ApplyProfile(string.IsNullOrEmpty(id) ? null : id, cause);
        return null;
    }

    /// <summary>Choosing « Invité » or a voice in the menu of the side bar.</summary>
    [RelayCommand]
    private void SetActiveProfile(string? id)
    {
        ProfileMenuOpen = false;
        BottomProfileMenuOpen = false;
        if (SetActiveProfileById(id, "window") is { } problem) ShowError(problem);
    }

    /// <summary>A voice was deleted: its settings go with it, and the guest takes over if it was active.</summary>
    private void ForgetProfileSettings(string id)
    {
        if (ActiveProfileId == id) ApplyProfile(null, "deletion", flush: false);
        _profileSettings.Remove(id);
    }

    /// <summary>A voice was just enrolled: it starts with a copy of the settings in force.</summary>
    private void StartProfileSettings(string id) => _profileSettings.GetOrCopy(id, CurrentPersonal());

    /// <summary>Saves the per-person settings with their owner, and returns the guest's for preferences.json.</summary>
    private PersonalSettings StorePersonal()
    {
        var current = CurrentPersonal();
        if (ActiveProfileId is { } id) _profileSettings.Set(id, current);
        else _guest = current;
        return _guest;
    }
}
