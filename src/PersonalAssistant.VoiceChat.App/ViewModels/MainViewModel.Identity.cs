using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Who the assistant is for the active person: its name, sex, character and « tu » / « vous » (Assistant › Identité),
/// and what is kept about the person (their sex, their card). Each person's own choices are stored with their settings;
/// what they did not choose follows the guest's choices over <c>.env</c> (the computer's values). See the user-profiles
/// and voice-onboarding capabilities.</summary>
public sealed partial class MainViewModel
{
    /// <summary>The active person's own choices and details (identity, sex, card): null fields follow the computer. Always the
    /// whole <see cref="PersonalSettings"/> last applied or edited, so saving writes everything back. Read from other threads.</summary>
    private volatile PersonalSettings _own = new();

    private bool _applyingIdentity;

    /// <summary>The longest card kept (the prompts only get the first <see cref="Persona.MaxAboutChars"/> characters of it).</summary>
    public const int MaxCardChars = 2000;

    /// <summary>The assistant's name for the active person (their choice, else the computer's).</summary>
    [ObservableProperty]
    public partial string AssistantName { get; set; } = "Georges";

    /// <summary>The assistant's sex for the active person: « homme » or « femme ».</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AssistantIsWoman), nameof(AssistantIsMan))]
    public partial string AssistantSex { get; set; } = Sexes.Man;

    /// <summary>The assistant's character for the active person (a prompt; {nom} is its name).</summary>
    [ObservableProperty]
    public partial string AssistantCharacter { get; set; } = "";

    /// <summary>The assistant says « tu » to the active person (false: « vous »).</summary>
    [ObservableProperty]
    public partial bool AssistantTutoiement { get; set; } = true;

    public bool AssistantIsWoman
    {
        get => AssistantSex == Sexes.Woman;
        set { if (value) AssistantSex = Sexes.Woman; }
    }

    public bool AssistantIsMan
    {
        get => AssistantSex != Sexes.Woman;
        set { if (value) AssistantSex = Sexes.Man; }
    }

    partial void OnAssistantNameChanged(string value)
    {
        if (_applyingIdentity) return;
        var name = SpeakerPrompts.Sanitize(value);
        _own = _own with { AssistantName = name.Length > 0 ? name : null }; // empty: back to the computer's
        IdentityEdited();
    }

    partial void OnAssistantSexChanged(string value)
    {
        if (_applyingIdentity) return;
        _own = _own with { AssistantSex = Sexes.Parse(value) };
        IdentityEdited();
    }

    partial void OnAssistantCharacterChanged(string value)
    {
        if (_applyingIdentity) return;
        _own = _own with { AssistantCharacter = value }; // empty is a choice: no character
        IdentityEdited();
    }

    partial void OnAssistantTutoiementChanged(bool value)
    {
        if (_applyingIdentity) return;
        _own = _own with { AssistantTutoiement = value };
        IdentityEdited();
    }

    /// <summary>A choice was made: saved with the person, and the shown values are the ones in force (an emptied name shows the
    /// computer's again).</summary>
    private void IdentityEdited()
    {
        ShowIdentity();
        QueueSave();
        Report("identity_changed", new { name = AssistantName, sex = AssistantSex, tutoiement = AssistantTutoiement, profile = ActiveProfileId });
    }

    /// <summary>The guest's choices, which are the computer's values over <c>.env</c>: the current ones while the guest is
    /// active, the kept ones otherwise.</summary>
    private PersonalSettings ComputerChoices() => ActiveProfileId is null ? _own : _guest;

    /// <summary>The identity in force for the active person.</summary>
    internal AssistantIdentity ActiveIdentity() => AssistantIdentity.For(_own, Settings, ActiveProfileId is null ? null : _guest);

    /// <summary>The computer's own identity (the guest's): what the greeting at launch uses.</summary>
    internal AssistantIdentity ComputerIdentity() => AssistantIdentity.For(ComputerChoices(), Settings);

    /// <summary>Shows the identity in force for the active person, without recording it as a choice.</summary>
    private void ShowIdentity()
    {
        var id = ActiveIdentity();
        _applyingIdentity = true;
        try
        {
            AssistantName = id.Name;
            AssistantSex = id.Sex;
            AssistantCharacter = id.Character;
            AssistantTutoiement = id.Tutoiement;
        }
        finally { _applyingIdentity = false; }
    }

    /// <summary>Puts the person's choices and details in force (a profile switch, the start).</summary>
    private void ApplyOwn(PersonalSettings s)
    {
        _own = s;
        ShowIdentity();
        OnPropertyChanged(nameof(ActiveAbout));
        OnPropertyChanged(nameof(ActiveSex));
    }

    // ---- What is kept about each person: their sex and card, and since when the assistant serves them -------------------

    /// <summary>The active person's card (« À propos »), empty for the guest.</summary>
    public string ActiveAbout => ActiveProfileId is null ? "" : _own.About ?? "";

    /// <summary>The active person's sex (« homme », « femme » or empty).</summary>
    public string ActiveSex => ActiveProfileId is null ? "" : _own.Sex ?? "";

    /// <summary>The settings kept for a voice: the active profile's current ones, or the stored ones.</summary>
    private PersonalSettings? KeptSettings(string id) =>
        id == ActiveProfileId ? _own : _profileSettings.Get(id);

    internal string AboutOf(string id) => KeptSettings(id)?.About ?? "";

    /// <summary>A voice's onboarding progress, or null when it was never started.</summary>
    internal Core.Onboarding.OnboardingProgress? OnboardingOf(string id) => KeptSettings(id)?.Onboarding;

    /// <summary>« homme », « femme » or "" for a voice.</summary>
    internal string SexOf(string id) => KeptSettings(id)?.Sex ?? "";

    /// <summary>« Au service depuis le 30 novembre 2026 », or "" when the voice has no enrolment date.</summary>
    internal string SinceTextOf(string id) => ServiceSince(id) is { } created
        ? string.Format(Strings.Identity_AuServiceDepuisLe, Core.Search.FrenchDates.Date(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(created, TimeZoneInfo.Local).DateTime)))
        : "";

    /// <summary>The day a voice was enrolled (ISO date, local calendar), or null.</summary>
    internal string? ServiceSinceDate(string id) => ServiceSince(id) is { } created
        ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(created, TimeZoneInfo.Local).DateTime).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        : null;

    /// <summary>The voice profile's enrolment date, the day the assistant entered that person's service.</summary>
    private DateTimeOffset? ServiceSince(string id) => _speakers.Store?.Profiles.FirstOrDefault(p => p.Id == id)?.Created;

    /// <summary>What the models are told about a person: who the assistant is for them and what is known of them. <c>null</c> id
    /// is the guest. Safe to call from the pipeline's thread.</summary>
    internal Persona PersonaOf(string? id)
    {
        // Every unrecognised person shares one memory store, once voices are told apart; before that, the account's as always.
        if (id is null) return Persona.Guest(Settings, ActiveProfileId is null ? _own : _guest)
            with { Id = RecognizeSpeakers && _speakers.HasProfiles ? MemoryHeaders.GuestSpeaker : null };
        var name = _speakers.Store?.Profiles.FirstOrDefault(p => p.Id == id)?.Name;
        return Persona.Of(KeptSettings(id) ?? new PersonalSettings(), Settings, name, ServiceSince(id), _guest) with { Id = id };
    }

    /// <summary>The persona of the active profile (the guest's when nobody is recognised).</summary>
    internal Persona ActivePersona() => PersonaOf(ActiveProfileId);

    /// <summary>Changes a voice's card and / or sex, as Voix reconnues and the control point do. A null argument leaves it as
    /// it is; an empty card clears it; an empty sex is « not said ». Returns why it was refused, or null.</summary>
    internal string? SetSpeakerDetails(string id, string? about, string? sex)
    {
        if (_speakers.Store?.Profiles.All(p => p.Id != id) != false) return $"No voice has the id \"{id}\".";
        string? newSex = null;
        if (sex is not null && sex.Trim().Length > 0)
        {
            newSex = Sexes.Parse(sex);
            if (newSex is null) return $"Unknown sex \"{sex}\": use \"{Sexes.Man}\", \"{Sexes.Woman}\" or an empty text.";
        }
        var current = KeptSettings(id) ?? _guest.ForNewPerson();
        var next = current with
        {
            About = about is null ? current.About : about.Trim() is { Length: > 0 } card ? (card.Length > MaxCardChars ? card[..MaxCardChars] : card) : null,
            Sex = sex is null ? current.Sex : newSex,
        };
        if (id == ActiveProfileId)
        {
            _own = next;
            OnPropertyChanged(nameof(ActiveAbout));
            OnPropertyChanged(nameof(ActiveSex));
            QueueSave();
        }
        else _profileSettings.Set(id, next);
        SpeakerProfiles.FirstOrDefault(p => p.Id == id)?.RefreshDetails();
        AppLog.Write($"profile details changed: {id}");
        Report("speakers_changed");
        return null;
    }
}
