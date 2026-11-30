using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Per-person assistant identity, the profile card and the date of entry into service (add-voice-onboarding).</summary>
public sealed class PersonaTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pa-persona-").FullName;
    private string StorePath => Path.Combine(_dir, ProfileSettingsStore.FileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static AppSettings Computer(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string>();
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    // ---- 1.1 the new per-person fields

    [Fact]
    public void The_identity_card_and_sex_round_trip_in_profiles_json()
    {
        var store = new ProfileSettingsStore(StorePath);
        store.Set("m", new PersonalSettings
        {
            AssistantName = "Léa", AssistantSex = "femme", AssistantCharacter = "Tu es {nom}, patiente.", AssistantTutoiement = false,
            Sex = "femme", About = "Infirmière à Lévis.",
        });
        var back = new ProfileSettingsStore(StorePath).Get("m")!;
        Assert.Equal("Léa", back.AssistantName);
        Assert.Equal("femme", back.AssistantSex);
        Assert.Equal("Tu es {nom}, patiente.", back.AssistantCharacter);
        Assert.False(back.AssistantTutoiement);
        Assert.Equal("femme", back.Sex);
        Assert.Equal("Infirmière à Lévis.", back.About);
    }

    [Fact]
    public void An_old_profiles_file_loads_with_nothing_chosen()
    {
        File.WriteAllText(StorePath, "{\"profiles\":{\"a\":{\"voice\":\"Narrateur\",\"relay\":false}}}");
        var s = new ProfileSettingsStore(StorePath).Get("a")!;
        Assert.Null(s.AssistantName);
        Assert.Null(s.AssistantSex);
        Assert.Null(s.AssistantCharacter);
        Assert.Null(s.AssistantTutoiement);
        Assert.Null(s.Sex);
        Assert.Null(s.About);
    }

    [Fact]
    public void Sexes_are_read_from_what_was_said()
    {
        Assert.Equal(Sexes.Woman, Sexes.Parse("Une femme"));
        Assert.Equal(Sexes.Woman, Sexes.Parse("féminin"));
        Assert.Equal(Sexes.Woman, Sexes.Parse("female"));
        Assert.Equal(Sexes.Man, Sexes.Parse("un homme"));
        Assert.Equal(Sexes.Man, Sexes.Parse("Masculin"));
        Assert.Equal(Sexes.Man, Sexes.Parse("homme"));
        Assert.Null(Sexes.Parse("autre"));
        Assert.Null(Sexes.Parse(""));
        Assert.Null(Sexes.Parse(null));
    }

    [Fact]
    public void The_computers_sex_is_a_setting_that_defaults_to_a_man()
    {
        Assert.Equal(Sexes.Man, Computer().AssistantSex);
        Assert.Equal(Sexes.Woman, Computer(v => v["ASSISTANT_SEX"] = "femme").AssistantSex);
        Assert.Equal(Sexes.Man, Computer(v => v["ASSISTANT_SEX"] = "n'importe quoi").AssistantSex);
        foreach (var key in new[] { "ASSISTANT_SEX", "ASSISTANT_SEX_PROMPT", "SPEAKER_SEX_PROMPT", "SPEAKER_ABOUT_PROMPT", "SPEAKER_SINCE_PROMPT" })
        {
            Assert.NotNull(SettingsCatalog.Find(key));
            Assert.True(SettingsCatalog.Find(key)!.Help.Length >= 20, key);
        }
    }

    // ---- 1.2 who the assistant is for a person

    [Fact]
    public void A_person_who_chose_nothing_follows_the_computers_values()
    {
        var s = Computer(v => { v["ASSISTANT_NAME"] = "Albert"; v["ASSISTANT_SEX"] = "femme"; v["ASSISTANT_TUTOIEMENT"] = "false"; });
        var id = AssistantIdentity.For(new PersonalSettings(), s);
        Assert.Equal("Albert", id.Name);
        Assert.Equal(Sexes.Woman, id.Sex);
        Assert.False(id.Tutoiement);
        Assert.Equal(s.AssistantCharacterPrompt, id.Character);
        Assert.Equal(id, AssistantIdentity.For(null, s));
    }

    [Fact]
    public void A_persons_own_choices_win_and_the_rest_follows_the_computer()
    {
        var s = Computer();
        var id = AssistantIdentity.For(new PersonalSettings { AssistantName = "Léa", AssistantSex = "femme" }, s);
        Assert.Equal("Léa", id.Name);
        Assert.Equal(Sexes.Woman, id.Sex);
        Assert.True(id.Tutoiement); // never chosen
        Assert.Equal(DefaultPrompts.AssistantCharacter, id.Character);
        var vous = AssistantIdentity.For(new PersonalSettings { AssistantTutoiement = false, AssistantCharacter = "" }, s);
        Assert.False(vous.Tutoiement);
        Assert.Equal("", vous.Character); // an empty character is a choice: none
    }

    [Fact]
    public void The_guests_choices_are_the_computers_values_over_env_and_people_follow_them()
    {
        var s = Computer(v => v["ASSISTANT_NAME"] = "Albert");
        var guest = new PersonalSettings { AssistantName = "Jules", AssistantSex = "femme" };
        // A person who chose nothing gets what the guest chose, over .env.
        var nobody = AssistantIdentity.For(new PersonalSettings(), s, guest);
        Assert.Equal("Jules", nobody.Name);
        Assert.Equal(Sexes.Woman, nobody.Sex);
        Assert.True(nobody.Tutoiement); // the guest did not choose it either: .env
        // A person's own choice still wins.
        Assert.Equal("Léa", AssistantIdentity.For(new PersonalSettings { AssistantName = "Léa" }, s, guest).Name);
        // The guest alone.
        Assert.Equal("Jules", Persona.Guest(s, guest).Assistant.Name);
        Assert.Equal("Albert", Persona.Guest(s).Assistant.Name);
    }

    [Fact]
    public void The_assistants_prompt_has_the_persons_name_sex_character_and_address()
    {
        var s = Computer();
        var lea = AssistantIdentity.For(new PersonalSettings
        {
            AssistantName = "Léa", AssistantSex = "femme", AssistantCharacter = "Tu es {nom}, enjouée.", AssistantTutoiement = false,
        }, s);
        var system = SpeakerPrompts.WithAssistant("BASE", s, identity: lea);
        Assert.Contains("Your name is Léa", system);
        Assert.DoesNotContain("Georges", system);
        Assert.Contains("Tu es Léa, enjouée.", system);
        Assert.Contains("You are une femme", system);
        Assert.Contains("féminin", system);
        Assert.Contains(DefaultPrompts.AddressVous, system);
        Assert.DoesNotContain(DefaultPrompts.AddressTu, system);

        var georges = SpeakerPrompts.WithAssistant("BASE", s);
        Assert.Contains("Your name is Georges", georges);
        Assert.Contains("You are un homme", georges);
        Assert.Contains("masculin", georges);
        Assert.Contains(DefaultPrompts.AddressTu, georges);
    }

    [Fact]
    public void An_empty_sex_prompt_adds_nothing()
    {
        var system = SpeakerPrompts.WithAssistant("BASE", Computer(v => v["ASSISTANT_SEX_PROMPT"] = " "));
        Assert.DoesNotContain("You are un homme", system);
        Assert.DoesNotContain("masculin", system);
    }

    // ---- 2.1 the card, the speaker's sex and the date of entry into service

    private static readonly DateTimeOffset Enrolled = new(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = new(2027, 1, 20, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_card_sex_and_date_are_given_to_the_models_for_a_named_person()
    {
        var s = Computer();
        var marie = Persona.Of(new PersonalSettings { Sex = "femme", About = "Infirmière à Lévis." }, s, "Marie", Enrolled);
        var text = SpeakerPrompts.About(marie, s, Later);
        Assert.Contains("Marie is une femme", text);
        Assert.Contains("féminin", text);
        Assert.Contains("What Marie said about themselves", text);
        Assert.Contains("Infirmière à Lévis.", text);
        Assert.Contains("at Marie's service since", text);
        Assert.Contains("novembre 2026", text);
        Assert.Contains("environ 2 mois", text);
    }

    [Fact]
    public void Nothing_is_given_for_the_guest_or_for_what_is_not_known()
    {
        var s = Computer();
        Assert.Equal("", SpeakerPrompts.About(Persona.Guest(s), s, Later)); // no name
        Assert.Equal("", SpeakerPrompts.About(null, s, Later));
        var paul = Persona.Of(new PersonalSettings(), s, "Paul", null); // nothing said, no date
        Assert.Equal("", SpeakerPrompts.About(paul, s, Later));
        var onlyDate = SpeakerPrompts.About(Persona.Of(new PersonalSettings(), s, "Paul", Enrolled), s, Later);
        Assert.DoesNotContain("is un homme", onlyDate);
        Assert.DoesNotContain("said about themselves", onlyDate);
        Assert.Contains("Paul's service", onlyDate);
    }

    [Fact]
    public void Apply_adds_what_is_known_after_the_speakers_name_only_when_a_name_is_given()
    {
        var s = Computer();
        var marie = Persona.Of(new PersonalSettings { About = "J'ai deux chats." }, s, "Marie", Enrolled);
        var with = SpeakerPrompts.Apply("BASE", "Marie", greet: false, s, marie, Later);
        Assert.StartsWith("BASE The person speaking is named Marie.", with);
        Assert.Contains("J'ai deux chats.", with);
        Assert.Equal("BASE", SpeakerPrompts.Apply("BASE", null, greet: false, s, marie, Later)); // no name to give: nothing
        Assert.DoesNotContain("deux chats", SpeakerPrompts.Apply("BASE", "François", false, s, Persona.Guest(s), Later));
    }

    [Fact]
    public void The_card_is_one_line_and_cut_at_the_limit()
    {
        Assert.Equal("Ligne un Ligne deux", Persona.CleanAbout("Ligne un\r\nLigne deux\n"));
        var cut = Persona.CleanAbout(new string('a', 900));
        Assert.Equal(Persona.MaxAboutChars + 1, cut.Length); // the cut text and « … »
        Assert.EndsWith("…", cut);
        Assert.Equal("", Persona.CleanAbout(null));
    }

    [Fact]
    public void An_empty_card_prompt_or_since_prompt_adds_nothing()
    {
        var s = Computer(v => { v["SPEAKER_ABOUT_PROMPT"] = ""; v["SPEAKER_SINCE_PROMPT"] = ""; });
        var marie = Persona.Of(new PersonalSettings { About = "Secret." }, s, "Marie", Enrolled);
        var text = SpeakerPrompts.About(marie, s, Later);
        Assert.DoesNotContain("Secret.", text);
        Assert.DoesNotContain("service", text);
    }

    [Theory]
    [InlineData("2026-11-30", "2026-11-30", "aujourd'hui même")]
    [InlineData("2026-11-29", "2026-11-30", "1 jour")]
    [InlineData("2026-11-23", "2026-11-30", "7 jours")]
    [InlineData("2026-11-10", "2026-11-30", "environ 2 semaines")]
    [InlineData("2026-10-05", "2026-11-30", "environ 8 semaines")]
    [InlineData("2026-11-15", "2027-01-20", "environ 2 mois")]
    [InlineData("2026-01-31", "2026-12-15", "environ 10 mois")]
    [InlineData("2026-11-30", "2027-11-30", "environ 1 an")]
    [InlineData("2026-11-30", "2028-02-15", "environ 1 an et 2 mois")]
    [InlineData("2020-01-01", "2026-11-30", "environ 6 ans et 10 mois")]
    public void The_duration_is_rounded_in_french(string since, string today, string expected) =>
        Assert.Equal(expected, Persona.Duration(DateOnly.Parse(since), DateOnly.Parse(today)));

    [Fact]
    public void A_new_person_does_not_inherit_another_persons_identity_or_card()
    {
        var marie = new PersonalSettings
        {
            Voice = "V", Relay = false, AssistantName = "Léa", AssistantSex = "femme", AssistantCharacter = "x", AssistantTutoiement = false,
            Sex = "femme", About = "Infirmière.",
        };
        var fresh = marie.ForNewPerson();
        Assert.Equal("V", fresh.Voice); // the behaviour settings are copied
        Assert.False(fresh.Relay);
        Assert.Null(fresh.AssistantName);
        Assert.Null(fresh.AssistantSex);
        Assert.Null(fresh.AssistantCharacter);
        Assert.Null(fresh.AssistantTutoiement);
        Assert.Null(fresh.Sex);
        Assert.Null(fresh.About);
    }

    [Fact]
    public void A_profile_without_settings_copies_the_guest_without_person_fields()
    {
        var store = new ProfileSettingsStore(StorePath);
        var copy = store.GetOrCopy("a", new PersonalSettings { Voice = "G", About = "pas à copier", Sex = "homme", AssistantName = "X" });
        Assert.Equal("G", copy.Voice);
        Assert.Null(copy.About);
        Assert.Null(copy.Sex);
        Assert.Null(copy.AssistantName);
    }
}
