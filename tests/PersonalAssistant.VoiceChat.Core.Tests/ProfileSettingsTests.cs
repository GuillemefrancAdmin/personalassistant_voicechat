using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class ProfileSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pa-profiles-").FullName;
    private string StorePath => Path.Combine(_dir, ProfileSettingsStore.FileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void An_old_preferences_file_loads_with_the_new_defaults()
    {
        var path = Path.Combine(_dir, "preferences.json");
        File.WriteAllText(path, "{\"voice\":\"Narrateur\",\"relayV2\":false,\"reactivity\":\"rapide\"}");
        var p = UserPreferences.Load(path);
        Assert.True(p.OfferProfiles);
        Assert.Equal("ask_name", p.NewVoiceMode);
        Assert.True(p.StartupGreeting);
        Assert.Null(p.LastGreeting);
        var guest = p.ToPersonal();
        Assert.Equal("Narrateur", guest.Voice);
        Assert.False(guest.Relay);
        Assert.Equal(Reactif.Rapide, guest.Reactivity);
    }

    [Fact]
    public void The_new_voice_mode_round_trips_and_is_shared_by_the_computer()
    {
        var path = Path.Combine(_dir, "preferences.json");
        new UserPreferences { NewVoiceMode = "sentences" }.Save(path);
        Assert.Equal("sentences", UserPreferences.Load(path).NewVoiceMode);
        var merged = new PersonalSettings { Voice = "B" }.ApplyTo(new UserPreferences { NewVoiceMode = "sentences" });
        Assert.Equal("sentences", merged.NewVoiceMode);
        Assert.Equal("sentences", NewVoiceModes.Normalize(" Sentences "));
        Assert.Null(NewVoiceModes.Normalize("always"));
    }

    [Fact]
    public void Personal_settings_replace_only_the_personal_part()
    {
        var shared = new UserPreferences { ListPaneWidth = 333, HandsFree = true, Voice = "A", Relay = true };
        var merged = new PersonalSettings { Voice = "B", Relay = false }.ApplyTo(shared);
        Assert.Equal("B", merged.Voice);
        Assert.False(merged.Relay);
        Assert.Equal(333, merged.ListPaneWidth);
        Assert.True(merged.HandsFree);
        Assert.Equal(merged.ToPersonal(), PersonalSettings.From(merged));
    }

    [Fact]
    public void Round_trip_and_rename_keeps_the_settings_because_the_key_is_the_voice_id()
    {
        var store = new ProfileSettingsStore(StorePath);
        store.Set("voice-1", new PersonalSettings { Voice = "Marie", Reactivity = Reactif.Rapide, Relay = false });
        var again = new ProfileSettingsStore(StorePath); // a rename changes the name, never the id
        Assert.Equal(Reactif.Rapide, again.Get("voice-1")!.Reactivity);
        Assert.False(again.Get("voice-1")!.Relay);
        Assert.Null(again.Get("voice-2"));
    }

    [Fact]
    public void A_person_without_settings_gets_a_copy_of_the_guest_settings_once()
    {
        var store = new ProfileSettingsStore(StorePath);
        var guest = new PersonalSettings { Voice = "Guest", WebSearch = false };
        Assert.Equal(guest, store.GetOrCopy("voice-1", guest));
        store.Set("voice-1", guest with { Voice = "Mine" });
        Assert.Equal("Mine", store.GetOrCopy("voice-1", guest with { Voice = "Changed guest" }).Voice);
        Assert.True(File.Exists(StorePath));
    }

    [Fact]
    public void Remove_deletes_the_entry_from_the_file()
    {
        var store = new ProfileSettingsStore(StorePath);
        store.Set("a", new PersonalSettings { Voice = "A" });
        store.Set("b", new PersonalSettings { Voice = "B" });
        store.Remove("a");
        var again = new ProfileSettingsStore(StorePath);
        Assert.False(again.Has("a"));
        Assert.True(again.Has("b"));
    }

    [Fact]
    public void An_unreadable_file_is_set_aside_and_every_profile_starts_from_the_guest()
    {
        File.WriteAllText(StorePath, "{ not json");
        var store = new ProfileSettingsStore(StorePath);
        Assert.NotNull(store.BrokenFileMovedTo);
        Assert.True(File.Exists(store.BrokenFileMovedTo));
        Assert.False(store.Has("a"));
        var guest = new PersonalSettings { Voice = "G" };
        Assert.Equal(guest, store.GetOrCopy("a", guest));
    }

    [Fact]
    public void Unknown_chunking_in_a_profile_falls_back_to_the_default()
    {
        File.WriteAllText(StorePath, "{\"profiles\":{\"a\":{\"chunking\":\"nope\",\"reactivity\":\"nope\"}}}");
        var s = new ProfileSettingsStore(StorePath).Get("a")!;
        Assert.Equal(TtsChunking.Sentences, s.Chunking);
        Assert.Equal(Reactif.Equilibre, s.Reactivity);
    }
}
