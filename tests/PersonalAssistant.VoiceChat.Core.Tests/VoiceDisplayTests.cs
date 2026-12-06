using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Face;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class VoiceDisplayTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pa-display-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // ---- catalog ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("face", "face")]
    [InlineData(" Eye ", "eye")]
    [InlineData("ŒIL", "eye")]
    [InlineData("oeil", "eye")]
    [InlineData("Orbe", "orb")]
    [InlineData("anneau", "ring")]
    [InlineData("Onde", "waveform")]
    [InlineData("WAVEFORM", "waveform")]
    [InlineData("visage", "face")]
    public void Styles_are_parsed_by_id_or_french_label(string typed, string id) => Assert.Equal(id, VoiceDisplays.Parse(typed));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("hologram")]
    public void Unknown_styles_are_not_styles(string? typed)
    {
        Assert.Null(VoiceDisplays.Parse(typed));
        Assert.False(VoiceDisplays.IsKnown(typed));
    }

    [Fact]
    public void There_are_five_styles_and_only_three_take_a_colour()
    {
        Assert.Equal(["face", "eye", "orb", "ring", "waveform"], VoiceDisplays.Ids);
        Assert.Equal(["eye", "orb", "ring"], VoiceDisplays.Ids.Where(VoiceDisplays.UsesColor));
        Assert.False(VoiceDisplays.UsesMouthAnalysis(VoiceDisplays.Waveform));
        Assert.All(VoiceDisplays.Ids.Where(i => i != VoiceDisplays.Waveform), i => Assert.True(VoiceDisplays.UsesMouthAnalysis(i)));
        Assert.Equal("Œil", VoiceDisplays.LabelOf("eye"));
    }

    [Theory]
    [InlineData("eye", true, "eye")]
    [InlineData("eye", false, "eye")]
    [InlineData(null, true, "face")] // saved before styles: face on
    [InlineData(null, false, "waveform")] // saved before styles: face off
    [InlineData("hologram", true, "face")]
    [InlineData("hologram", false, "waveform")]
    public void The_style_in_force_comes_from_the_old_face_option_when_it_is_missing(string? style, bool face, string expected) =>
        Assert.Equal(expected, VoiceDisplays.Resolve(style, face));

    [Fact]
    public void Colours_are_parsed_and_unknown_ones_are_auto()
    {
        Assert.Equal(["auto", "red", "amber", "blue", "violet", "green"], VoiceDisplayColors.Ids);
        Assert.Equal("violet", VoiceDisplayColors.Parse(" VIOLET "));
        Assert.Equal("red", VoiceDisplayColors.Parse("rouge"));
        Assert.Equal("green", VoiceDisplayColors.Parse("Vert"));
        Assert.Null(VoiceDisplayColors.Parse("pink"));
        Assert.Equal("auto", VoiceDisplayColors.Resolve("pink"));
        Assert.Equal("auto", VoiceDisplayColors.Resolve(null));
    }

    [Fact]
    public void Auto_gives_each_style_its_own_colour_and_a_choice_gives_one_colour_to_all()
    {
        var eye = VoiceDisplayColors.Palette(VoiceDisplays.Eye, "auto").Primary;
        var orb = VoiceDisplayColors.Palette(VoiceDisplays.Orb, "auto").Primary;
        var ring = VoiceDisplayColors.Palette(VoiceDisplays.Ring, "auto");
        Assert.True(eye.R > 230 && eye.G is > 110 and < 170 && eye.B < 60, "a warm amber eye");
        Assert.NotEqual(VoiceDisplayColors.Palette(VoiceDisplays.Eye, "amber").Primary, eye); // Auto and Ambre stay apart
        var red = VoiceDisplayColors.Palette(VoiceDisplays.Eye, "red").Primary;
        Assert.True(red.R > 200 && red.G < 100 && red.B < 100, "Rouge still gives a red eye");
        Assert.True(orb.B > orb.R && orb.B > orb.G, "a blue-violet orb");
        Assert.True(ring.Primary.R > 200 && ring.Accent.B > 200, "orange to magenta");

        foreach (var style in new[] { VoiceDisplays.Eye, VoiceDisplays.Orb, VoiceDisplays.Ring })
            Assert.Equal(VoiceDisplayColors.Palette(VoiceDisplays.Eye, "blue").Primary, VoiceDisplayColors.Palette(style, "blue").Primary);
        var distinct = VoiceDisplayColors.Ids.Where(c => c != "auto").Select(c => VoiceDisplayColors.Palette(VoiceDisplays.Eye, c).Primary).Distinct();
        Assert.Equal(5, distinct.Count());
        Assert.DoesNotContain(VoiceDisplayColors.Listening, distinct); // the listening colour is no one's choice
    }

    [Fact]
    public void An_accent_is_a_lighter_version_of_the_chosen_colour()
    {
        var p = VoiceDisplayColors.Palette(VoiceDisplays.Orb, "green");
        Assert.True(p.Accent.R >= p.Primary.R && p.Accent.G >= p.Primary.G && p.Accent.B >= p.Primary.B);
        Assert.Equal(new Rgb(255, 255, 255), new Rgb(10, 20, 30).Lighter(1));
        Assert.Equal(new Rgb(10, 20, 30), new Rgb(10, 20, 30).Lighter(0));
    }

    // ---- migration from the face option -----------------------------------------------------------------------

    [Theory]
    [InlineData("{\"face\":true}", "face", true)]
    [InlineData("{\"face\":false}", "waveform", false)]
    [InlineData("{}", "face", true)]
    [InlineData("{\"face\":false,\"voiceDisplay\":\"orb\"}", "orb", false)] // the style wins; face is rewritten to match
    [InlineData("{\"face\":true,\"voiceDisplay\":\"eye\"}", "eye", false)]
    [InlineData("{\"face\":false,\"voiceDisplay\":\"hologram\"}", "waveform", false)]
    public void An_old_preferences_file_keeps_its_look(string json, string display, bool face)
    {
        var path = Path.Combine(_dir, "preferences.json");
        File.WriteAllText(path, json);
        var p = UserPreferences.Load(path);
        Assert.Equal(display, p.VoiceDisplay);
        Assert.Equal(face, p.Face);
        Assert.Equal("auto", p.VoiceDisplayColor);
    }

    [Fact]
    public void A_style_and_colour_survive_a_save_and_a_load()
    {
        var path = Path.Combine(_dir, "preferences.json");
        new UserPreferences { VoiceDisplay = "ring", Face = false, VoiceDisplayColor = "amber" }.Save(path);
        var p = UserPreferences.Load(path);
        Assert.Equal("ring", p.VoiceDisplay);
        Assert.Equal("amber", p.VoiceDisplayColor);
        Assert.False(p.Face);
        Assert.Contains("\"face\": false", File.ReadAllText(path)); // an older build still reads a sensible bool
    }

    [Fact]
    public void An_unknown_colour_in_the_file_is_auto()
    {
        var path = Path.Combine(_dir, "preferences.json");
        File.WriteAllText(path, "{\"voiceDisplayColor\":\"pink\"}");
        Assert.Equal("auto", UserPreferences.Load(path).VoiceDisplayColor);
    }

    [Fact]
    public void Personal_settings_carry_the_style_and_the_colour_both_ways()
    {
        var prefs = new UserPreferences { VoiceDisplay = "eye", Face = false, VoiceDisplayColor = "blue" };
        var mine = prefs.ToPersonal();
        Assert.Equal("eye", mine.VoiceDisplay);
        Assert.Equal("blue", mine.VoiceDisplayColor);
        var merged = new PersonalSettings { VoiceDisplay = "orb", VoiceDisplayColor = "violet" }.ApplyTo(new UserPreferences());
        Assert.Equal("orb", merged.VoiceDisplay);
        Assert.Equal("violet", merged.VoiceDisplayColor);
        Assert.False(merged.Face);
        Assert.True(new PersonalSettings { VoiceDisplay = "face" }.ApplyTo(new UserPreferences { Face = false }).Face);
    }

    [Fact]
    public void Profiles_saved_before_styles_keep_their_look_and_each_person_has_their_own()
    {
        var path = Path.Combine(_dir, ProfileSettingsStore.FileName);
        File.WriteAllText(path, """
            {"version":1,"profiles":{
              "off":{"face":false,"voice":"A"},
              "on":{"face":true},
              "marie":{"face":false,"voiceDisplay":"orb","voiceDisplayColor":"violet"},
              "odd":{"voiceDisplay":"hologram","voiceDisplayColor":"pink"}}}
            """);
        var store = new ProfileSettingsStore(path);
        Assert.Equal("waveform", store.Get("off")!.VoiceDisplay);
        Assert.Equal("face", store.Get("on")!.VoiceDisplay);
        Assert.Equal("orb", store.Get("marie")!.VoiceDisplay);
        Assert.Equal("violet", store.Get("marie")!.VoiceDisplayColor);
        Assert.False(store.Get("marie")!.Face);
        Assert.Equal("face", store.Get("odd")!.VoiceDisplay);
        Assert.Equal("auto", store.Get("odd")!.VoiceDisplayColor);
    }

    // ---- motion -----------------------------------------------------------------------------------------------

    private static DisplayFrame Run(VoiceDisplayMotion m, FaceState state, double level, double from, double seconds, bool animations = true, double step = 0.01)
    {
        DisplayFrame f = default;
        for (var t = from; t <= from + seconds + 1e-9; t += step) f = m.Update(state, level, t, animations);
        return f;
    }

    [Fact]
    public void The_light_rises_fast_when_the_voice_is_loud_and_falls_slower_when_it_stops()
    {
        var m = new VoiceDisplayMotion();
        Run(m, FaceState.Idle, 0, 0, 1);
        var start = m.Update(FaceState.Speaking, 1, 1.0, true).Light;
        var afterRise = Run(m, FaceState.Speaking, 1, 1.0, VoiceDisplayMotion.RiseSeconds).Light;
        var riseShare = (afterRise - start) / (1.0 - start);
        Assert.InRange(riseShare, 0.55, 0.7); // one time constant: about 63 % of the way

        Run(m, FaceState.Speaking, 1, 1.05, 1);
        var top = m.Update(FaceState.Speaking, 1, 2.1, true).Light;
        Assert.InRange(top, 0.98, 1.0);
        var afterFall = Run(m, FaceState.Speaking, 0, 2.1, VoiceDisplayMotion.RiseSeconds).Light;
        Assert.True(afterFall > top - 0.25, "after the rise time the light has barely fallen: it falls slower than it rises");
        var floor = Run(m, FaceState.Speaking, 0, 2.15, 1.5).Light;
        Assert.InRange(floor, 0.19, 0.22); // the speaking floor
    }

    [Fact]
    public void Loudness_is_clamped_and_never_gives_nan()
    {
        var m = new VoiceDisplayMotion();
        Assert.InRange(Run(m, FaceState.Speaking, 7, 0, 1).Light, 0.99, 1.0);
        Assert.True(double.IsFinite(m.Update(FaceState.Speaking, double.NaN, 1.2, true).Light));
        Assert.InRange(Run(new VoiceDisplayMotion(), FaceState.Listening, -3, 0, 1).Light, 0.19, 0.21);
    }

    [Fact]
    public void Idle_breathes_slowly_and_stays_still_with_animations_off()
    {
        var m = new VoiceDisplayMotion();
        var lights = new List<double>();
        for (var t = 0.0; t <= 8; t += 0.1) lights.Add(m.Update(FaceState.Idle, 0, t, true).Light);
        Assert.True(lights.Max() - lights.Min() > 0.05, "the light rises and falls");
        Assert.InRange(lights.Max(), 0.2, 0.26);

        var still = new VoiceDisplayMotion();
        var a = Run(still, FaceState.Idle, 0, 0, 1, animations: false);
        var b = Run(still, FaceState.Idle, 0, 1.01, 5, animations: false);
        Assert.Equal(a.Light, b.Light, 6);
        Assert.Equal(a.Ripple, b.Ripple);
        Assert.Equal(a.Spin, b.Spin);
    }

    [Fact]
    public void Thinking_spins_and_ignores_the_sound_and_fades_in_and_out()
    {
        var m = new VoiceDisplayMotion();
        var quiet = Run(m, FaceState.Thinking, 0, 0, 1);
        var loud = Run(new VoiceDisplayMotion(), FaceState.Thinking, 1, 0, 1);
        Assert.Equal(quiet.Light, loud.Light, 1); // loudness does not move it
        Assert.True(quiet.Spin > 2, "the arc has turned");
        Assert.InRange(quiet.Think, 0.9, 1.0);
        var after = Run(m, FaceState.Speaking, 0.5, 1.01, 2);
        Assert.InRange(after.Think, 0.0, 0.02);
        Assert.Equal(quiet.Spin, after.Spin, 6); // it only turns while thinking
    }

    [Fact]
    public void With_animations_off_nothing_turns_but_the_light_still_follows_the_voice_and_the_state_shows()
    {
        var m = new VoiceDisplayMotion();
        var thinking = Run(m, FaceState.Thinking, 0, 0, 2, animations: false);
        Assert.Equal(0, thinking.Spin);
        Assert.Equal(0, thinking.Ripple);
        Assert.InRange(thinking.Think, 0.9, 1.0); // the colour change still shows the state
        var speaking = Run(m, FaceState.Speaking, 1, 2.01, 1, animations: false);
        Assert.InRange(speaking.Light, 0.95, 1.0);
        Assert.Equal(0, speaking.Ripple);
    }

    [Fact]
    public void The_scale_swells_with_the_light_and_the_state_is_passed_on()
    {
        var m = new VoiceDisplayMotion();
        var dim = Run(m, FaceState.Idle, 0, 0, 1);
        var bright = Run(m, FaceState.Speaking, 1, 1.01, 1);
        Assert.True(bright.Scale > dim.Scale);
        Assert.InRange(bright.Scale, 1.1, 1.13);
        Assert.Equal(FaceState.Speaking, bright.State);
    }

    [Fact]
    public void The_state_order_is_the_faces_so_speaking_wins_over_listening()
    {
        var speaking = new MouthSnapshot(Viseme.A, 0.5f, AssistantRecent: true, UserAudio: false);
        Assert.Equal(FaceState.Speaking, FaceStates.Choose(speaking, isRecording: true, speechDetected: true, isProcessing: true));
        Assert.Equal(FaceState.Listening, FaceStates.Choose(MouthSnapshot.Silent, true, false, true));
        Assert.Equal(FaceState.Thinking, FaceStates.Choose(MouthSnapshot.Silent, false, false, true));
        Assert.Equal(FaceState.Idle, FaceStates.Choose(MouthSnapshot.Silent, false, false, false));
    }
}
