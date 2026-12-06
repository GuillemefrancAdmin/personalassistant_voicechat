using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class EnvFileTests
{
    [Fact]
    public void Parses_comments_blank_lines_quotes_and_equals_in_values()
    {
        var v = EnvFile.Parse([
            "# comment",
            "",
            "A=1",
            "  B = two words  ",
            "C=\"quoted # not a comment\"",
            "D='single'",
            "E=x=y=z",
            "export F=exported",
            "not a pair",
        ]);
        Assert.Equal("1", v["A"]);
        Assert.Equal("two words", v["B"]);
        Assert.Equal("quoted # not a comment", v["C"]);
        Assert.Equal("single", v["D"]);
        Assert.Equal("x=y=z", v["E"]);
        Assert.Equal("exported", v["F"]);
        Assert.Equal(6, v.Count);
    }

    [Fact]
    public void Missing_file_gives_empty_dictionary()
    {
        Assert.Empty(EnvFile.Read(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".env")));
    }
}

public class AppSettingsTests
{
    [Theory]
    [InlineData(null, -42.0, 0)]
    [InlineData("-45", -45.0, 0)]
    [InlineData("-95", -42.0, 1)]
    [InlineData("loud", -42.0, 1)]
    public void Minimum_voice_level_is_read_and_checked(string? value, double expected, int errors)
    {
        var values = new Dictionary<string, string>();
        if (value is not null) values["VAD_MIN_VOICE_DB"] = value;
        var s = AppSettings.FromValues(values);
        Assert.Equal(expected, s.VadMinVoiceDb);
        Assert.Equal(errors, s.Errors.Count(e => e.StartsWith("VAD_MIN_VOICE_DB")));
    }

    [Fact]
    public void Browsing_settings_have_defaults()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal("msedge", s.BrowserChannel);
        Assert.Equal((2, 4, 8000, 20000, 6000, true), (s.BrowseInitialPages, s.BrowseMaxPages, s.BrowsePageTimeoutMs, s.BrowseTotalTimeoutMs, s.BrowseMaxChars, s.BrowseScreenshots));
        Assert.Equal("Je consulte la page…", s.BrowseWaitText);
        Assert.Equal("Je vais voir sur ce site.", s.BrowseOpenText);
        Assert.Empty(s.Errors);
    }

    [Fact]
    public void Browsing_settings_are_read_and_invalid_values_named()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["BROWSER_CHANNEL"] = " Chrome ", ["BROWSE_MAX_PAGES"] = "beaucoup", ["BROWSE_SCREENSHOTS"] = "off", ["BROWSE_INITIAL_PAGES"] = "1",
        });
        Assert.Equal("chrome", s.BrowserChannel);
        Assert.Equal(4, s.BrowseMaxPages);
        Assert.Equal(1, s.BrowseInitialPages);
        Assert.False(s.BrowseScreenshots);
        Assert.Contains(s.Errors, e => e.Contains("BROWSE_MAX_PAGES"));
        var bad = AppSettings.FromValues(new Dictionary<string, string> { ["BROWSER_CHANNEL"] = "firefox", ["BROWSE_PAGE_TIMEOUT_MS"] = "-5" });
        Assert.Equal("msedge", bad.BrowserChannel);
        Assert.Equal(8000, bad.BrowsePageTimeoutMs);
        Assert.Contains(bad.Errors, e => e.Contains("BROWSER_CHANNEL"));
        Assert.Contains(bad.Errors, e => e.Contains("BROWSE_PAGE_TIMEOUT_MS"));
    }

    private static readonly Dictionary<string, string> None = new();

    [Fact]
    public void DotEnv_wins_over_environment()
    {
        var s = AppSettings.FromSources(
            new Dictionary<string, string> { ["LITELLM_MODEL"] = "a" },
            new Dictionary<string, string> { ["LITELLM_MODEL"] = "b" });
        Assert.Equal("b", s.LiteLlmModel);
    }

    [Fact]
    public void Defaults_without_configuration()
    {
        var s = AppSettings.FromSources(None, None);
        Assert.Equal("http://localaitools:4000/v1", s.LiteLlmBaseUrl);
        Assert.Equal("fast-local", s.LiteLlmModel);
        Assert.Equal("", s.LiteLlmApiKey);
        Assert.True(s.AnswerFromText);
        Assert.Equal(0, s.TranscribeTemperature);
        Assert.Equal("reasoning-local", s.ContinueModel);
        Assert.Equal("", s.ContinueModelFast);
        Assert.Equal("low", s.ContinueReasoningEffort);
        Assert.Equal(25, s.RelayMaxWords);
        Assert.Equal(1500, s.RelayFastMs);
        // Équilibré (the default Réactivité) keeps today's 900 ms; the shorter pauses are Rapide's.
        Assert.Equal((int)VoiceActivityDetector.EndSilenceMs, s.VadPauseEquilibreMs);
        Assert.Equal(500, s.VadPauseRapideMs);
        Assert.Equal(700, s.VadPauseNormalMs);
        Assert.Equal("", s.VoicesUrl);
        Assert.Equal("http://localaitools:4000", s.VoicesEndpoint); // the voice list comes through the proxy
        Assert.Equal("voicestudio-tts", s.VoiceStudioModel);
        Assert.True(s.VoiceStudioConfigured);
        Assert.Equal("default", s.VoiceStudioVoice);
        Assert.Equal("fr", s.VoiceStudioLanguage);
        Assert.Null(s.VoiceStudioNumStep);
        Assert.Equal(42, s.VoiceStudioSeed);
        Assert.Empty(s.Validate());
        Assert.Contains("Transcribe the audio in French", s.TranscribePrompt);
        Assert.Contains("[laughter]", s.ExpressivePrompt);
    }

    [Fact]
    public void Trailing_slash_removed()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_BASE_URL"] = "http://host:4000/v1/",
            ["VOICE_STUDIO_VOICES_URL"] = "http://vs:3900/",
        });
        Assert.Equal("http://host:4000/v1", s.LiteLlmBaseUrl);
        Assert.Equal("http://vs:3900", s.VoicesUrl);
    }

    [Fact]
    public void Old_voice_studio_settings_change_nothing()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["VOICE_STUDIO_URL"] = "http://elsewhere:1",
            ["VOICE_STUDIO_API_KEY"] = "old-key",
        });
        Assert.Equal("http://localaitools:4000", s.VoicesEndpoint);
        Assert.Empty(s.Validate());
    }

    [Fact]
    public void Empty_voice_studio_model_falls_back_to_the_proxy_name()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["VOICE_STUDIO_MODEL"] = "  " });
        Assert.Equal("voicestudio-tts", s.VoiceStudioModel);
        Assert.Equal("other", AppSettings.FromValues(new Dictionary<string, string> { ["VOICE_STUDIO_MODEL"] = "other" }).VoiceStudioModel);
    }

    [Fact]
    public void Unset_litellm_endpoint_means_speech_is_not_configured()
    {
        Assert.False(new AppSettings { LiteLlmBaseUrl = "" }.VoiceStudioConfigured);
        Assert.True(new AppSettings().VoiceStudioConfigured);
    }

    [Theory]
    [InlineData("False", false)]
    [InlineData("0", false)]
    [InlineData("no", false)]
    [InlineData("", false)]
    [InlineData(" NO ", false)]
    [InlineData("1", true)]
    [InlineData("yes", true)]
    public void AnswerFromText_parsing(string value, bool expected)
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["ANSWER_FROM_TEXT"] = value });
        Assert.Equal(expected, s.AnswerFromText);
    }

    [Fact]
    public void Empty_optional_values_are_omitted()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["VOICE_STUDIO_SEED"] = "",
            ["VOICE_STUDIO_NUM_STEP"] = "",
            ["VOICE_STUDIO_LANGUAGE"] = "",
            ["CONTINUE_REASONING_EFFORT"] = "",
            ["CONTINUE_MODEL"] = "",
            ["TRANSCRIBE_TEMPERATURE"] = "",
        });
        Assert.Null(s.TranscribeTemperature);
        Assert.Null(s.VoiceStudioSeed);
        Assert.Null(s.VoiceStudioNumStep);
        Assert.Equal("", s.VoiceStudioLanguage);
        Assert.Equal("", s.ContinueReasoningEffort);
        Assert.False(s.RelayAvailable);
        Assert.Empty(s.Validate());
    }

    [Fact]
    public void Transcribe_temperature_accepts_decimals()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["TRANSCRIBE_TEMPERATURE"] = "0.2" });
        Assert.Equal(0.2, s.TranscribeTemperature);
        Assert.Empty(s.Validate());
    }

    [Fact]
    public void Answer_prompts_ask_for_a_spoken_turn_and_never_for_what_to_develop()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>());
        // The direct answer, the relay continuation and the speculative continuation all say it.
        foreach (var prompt in new[] { s.AnswerTextPrompt, s.ContinuePrompt, s.ContinueSpeculativePrompt })
        {
            Assert.Contains("two to four short sentences", prompt);
            Assert.Contains("just stop once the question is answered", prompt);
            Assert.Contains("Do not end your answers with an offer", prompt);
            Assert.Contains("never ask the user what to develop", prompt);
            Assert.Contains("write it in full", prompt); // long content asked for is still written in full
            Assert.Contains("Ask for a detail only when the question names a specific", prompt);
        }
        // The opener is not an answer: it keeps its own rules.
        Assert.DoesNotContain("two to four short sentences", s.OpenerPrompt);
    }

    [Fact]
    public void Env_overrides_of_the_answer_prompts_still_win()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["ANSWER_TEXT_PROMPT"] = "Réponds en une phrase.",
            ["CONTINUE_PROMPT"] = "Continue.",
            ["CONTINUE_SPECULATIVE_PROMPT"] = "Réponds.",
        });
        Assert.Equal("Réponds en une phrase.", s.AnswerTextPrompt);
        Assert.Equal("Continue.", s.ContinuePrompt);
        Assert.Equal("Réponds.", s.ContinueSpeculativePrompt);
    }

    [Fact]
    public void Custom_prompt_is_used()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["TRANSCRIBE_PROMPT"] = "Transcribe in English." });
        Assert.Equal("Transcribe in English.", s.TranscribePrompt);
    }

    [Theory]
    [InlineData("VOICE_STUDIO_SEED", "abc")]
    [InlineData("VOICE_STUDIO_NUM_STEP", "1.5")]
    [InlineData("RELAY_MAX_WORDS", "many")]
    [InlineData("RELAY_FAST_MS", "-5")]
    [InlineData("ECHO_MARGIN_DB", "-3")]
    [InlineData("ECHO_MARGIN_DB", "loud")]
    [InlineData("LITELLM_BASE_URL", "localaitools:4000")]
    [InlineData("VOICE_STUDIO_VOICES_URL", "ftp://x")]
    [InlineData("TRANSCRIBE_TEMPERATURE", "chaud")]
    [InlineData("TRANSCRIBE_TEMPERATURE", "-1")]
    [InlineData("WEB_SEARCH_MAX_RESULTS", "abc")]
    [InlineData("WEB_SEARCH_MAX_RESULTS", "")]
    [InlineData("WEB_SEARCH_MAX_CALLS", "deux")]
    [InlineData("UPDATE_CHECK_HOURS", "souvent")]
    [InlineData("UPDATE_CHECK_HOURS", "-1")]
    public void Invalid_values_are_reported_by_name(string key, string value)
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { [key] = value });
        Assert.Contains(s.Validate(), e => e.Contains(key));
    }

    [Fact]
    public void Env_example_loads_and_validates()
    {
        var s = AppSettings.FromSources(None, EnvFile.Read(Path.Combine(RepoRoot.Path, ".env.example")));
        Assert.Empty(s.Validate());
        Assert.Equal("gemma-audio", s.LiteLlmModel);
        Assert.Equal(["female-standard", "Male-standard"], s.VoiceStudioVoices);
        Assert.Equal(8000, s.ConversationMaxChars);
    }

    [Fact]
    public void Notebook_settings_defaults_and_invalid_timeout()
    {
        var d = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.True(d.NotebooksConfigured);
        Assert.Equal("notebooklm", d.NotebookServer);
        Assert.Equal(90000, d.NotebookTimeoutMs);
        Assert.Equal(300, d.NotebookListCacheS);
        Assert.Equal(15000, d.NotebookWaitAfterMs);
        Assert.Equal(30000, d.NotebookWaitRepeatMs);

        var bad = AppSettings.FromValues(new Dictionary<string, string> { ["NOTEBOOK_TIMEOUT_MS"] = "long" });
        Assert.Contains(bad.Validate(), e => e.Contains("NOTEBOOK_TIMEOUT_MS"));
        Assert.Equal(90000, bad.NotebookTimeoutMs);

        Assert.False(AppSettings.FromValues(new Dictionary<string, string> { ["NOTEBOOK_LIST_TOOL"] = "" }).NotebooksConfigured);
    }

    [Fact]
    public void Control_mcp_defaults_off()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.False(s.ControlMcpEnabled);
        Assert.Equal(8765, s.ControlMcpPort);
        Assert.Equal("", s.ControlMcpToken);
        Assert.Empty(s.Validate());
        var example = AppSettings.FromSources(None, EnvFile.Read(Path.Combine(RepoRoot.Path, ".env.example")));
        Assert.False(example.ControlMcpEnabled);
    }

    [Fact]
    public void Control_mcp_enabled_with_token_and_port()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["CONTROL_MCP_ENABLED"] = "1", ["CONTROL_MCP_PORT"] = "9001", ["CONTROL_MCP_TOKEN"] = " secret ",
        });
        Assert.True(s.ControlMcpEnabled);
        Assert.Equal(9001, s.ControlMcpPort);
        Assert.Equal("secret", s.ControlMcpToken);
        Assert.Empty(s.Validate());
    }

    [Fact]
    public void Control_mcp_enabled_without_token_is_reported()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["CONTROL_MCP_ENABLED"] = "true" });
        Assert.Contains(s.Validate(), e => e.Contains("CONTROL_MCP_TOKEN"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("70000")]
    [InlineData("0")]
    public void Control_mcp_port_invalid_is_reported(string value)
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["CONTROL_MCP_PORT"] = value });
        Assert.Contains(s.Validate(), e => e.Contains("CONTROL_MCP_PORT"));
        Assert.Equal(8765, s.ControlMcpPort);
    }

    [Fact]
    public void Conversation_max_chars_default_and_custom()
    {
        Assert.Equal(8000, AppSettings.FromValues(new Dictionary<string, string>()).ConversationMaxChars);
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["CONVERSATION_MAX_CHARS"] = "0" });
        Assert.Equal(0, s.ConversationMaxChars);
        Assert.Empty(s.Validate());
    }

    [Theory]
    [InlineData("beaucoup")]
    [InlineData("-1")]
    [InlineData("")]
    public void Conversation_max_chars_invalid_is_reported(string value)
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["CONVERSATION_MAX_CHARS"] = value });
        Assert.Contains(s.Validate(), e => e.Contains("CONVERSATION_MAX_CHARS"));
        Assert.Equal(8000, s.ConversationMaxChars);
    }

    [Fact]
    public void Speaker_settings_defaults()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal(@"models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx", s.SpeakerModel);
        Assert.Equal("", s.SpeakerProfilesPath);
        Assert.Equal(0.5, s.SpeakerThreshold);
        Assert.Equal(1000, s.SpeakerMinAudioMs);
        Assert.Contains("{name}", s.SpeakerGreetPrompt);
        Assert.Contains("{name}", s.SpeakerContextPrompt);
        Assert.Empty(s.Validate());
    }

    [Fact]
    public void Speaker_settings_custom_values()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["SPEAKER_MODEL"] = @"D:\models\x.onnx", ["SPEAKER_PROFILES_PATH"] = @" D:\voices\s.json ",
            ["SPEAKER_THRESHOLD"] = "0.65", ["SPEAKER_MIN_AUDIO_MS"] = "0", ["SPEAKER_GREET_PROMPT"] = "Dis {name}",
        });
        Assert.Equal(@"D:\models\x.onnx", s.SpeakerModel);
        Assert.Equal(@"D:\voices\s.json", s.SpeakerProfilesPath);
        Assert.Equal(0.65, s.SpeakerThreshold);
        Assert.Equal(0, s.SpeakerMinAudioMs);
        Assert.Equal("Dis {name}", s.SpeakerGreetPrompt);
        Assert.Empty(s.Validate());
    }

    [Theory]
    [InlineData("SPEAKER_THRESHOLD", "1.5")]
    [InlineData("SPEAKER_THRESHOLD", "-0.1")]
    [InlineData("SPEAKER_THRESHOLD", "haut")]
    [InlineData("SPEAKER_THRESHOLD", "")]
    [InlineData("SPEAKER_MIN_AUDIO_MS", "-1")]
    [InlineData("SPEAKER_MIN_AUDIO_MS", "une seconde")]
    public void Speaker_settings_invalid_are_reported_by_name(string key, string value)
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { [key] = value });
        Assert.Contains(s.Validate(), e => e.Contains(key));
        Assert.Equal(0.5, s.SpeakerThreshold);
        Assert.Equal(1000, s.SpeakerMinAudioMs);
    }

    [Fact]
    public void Empty_speaker_model_falls_back_to_the_default()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["SPEAKER_MODEL"] = "  " });
        Assert.Equal(AppSettings.DefaultSpeakerModel, s.SpeakerModel);
    }

    [Fact]
    public void Web_search_defaults()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal("", s.WebSearchTool);
        Assert.False(s.WebSearchConfigured);
        Assert.Equal(5, s.WebSearchMaxResults);
        Assert.Equal(2, s.WebSearchMaxCalls);
        Assert.Equal("D'accord, je lance la recherche.", s.SearchAcceptedText);
        Assert.Equal("D'accord.", s.SearchDeclinedText);
        Assert.Contains("{date}", s.SearchDecidePrompt);
        Assert.Contains("Voulez-vous que je fasse une recherche sur le web ?", s.OpenerSearchPrompt);
        Assert.Contains("web_search", s.WebSearchPrompt);
        Assert.Contains("AUTRE", s.SearchReplyPrompt);
        Assert.Empty(s.VoiceStudioVoices);
    }

    [Fact]
    public void Web_search_settings_are_read()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["WEB_SEARCH_TOOL"] = " web-search ",
            ["WEB_SEARCH_MAX_RESULTS"] = "3",
            ["SEARCH_DECLINED_TEXT"] = "Très bien.",
            ["VOICE_STUDIO_VOICES"] = " female-standard , ,Male-standard,",
        });
        Assert.Equal("web-search", s.WebSearchTool);
        Assert.True(s.WebSearchConfigured);
        Assert.Equal(3, s.WebSearchMaxResults);
        Assert.Equal("Très bien.", s.SearchDeclinedText);
        Assert.Equal(["female-standard", "Male-standard"], s.VoiceStudioVoices);
        Assert.Empty(s.Validate());
    }
}

public class UserPreferencesTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "g4t-tests", Guid.NewGuid() + ".json");

    [Fact]
    public void Round_trip()
    {
        var path = TempPath();
        var p = new UserPreferences { Voice = "Narrateur", Chunking = TtsChunking.Block, Expressive = false, Relay = true, HandsFree = true, LiveEnabled = false, Conversation = true, RecognizeSpeakers = false, ListPaneWidth = 320, SideView = "server", SideBarOpen = false, HistoryPaneWidth = 512, HistoryOpen = false, Face = false, VoiceDisplay = "waveform", FaceModelPath = @"D:\Avatars\Aiko.vrm", FaceBuiltIn = "female", CiteMemory = false, Acknowledge = false, MinimizeToTray = false, TrayNoticeShown = true, AutoUpdate = false };
        p.Save(path);
        Assert.Equal(p with { SetupDone = true }, UserPreferences.Load(path)); // a file written before the flag: already set up
    }

    [Fact]
    public void Hands_free_turned_off_stays_off_after_a_save()
    {
        var path = TempPath();
        new UserPreferences { HandsFree = false }.Save(path);
        Assert.False(UserPreferences.Load(path).HandsFree);
        Assert.True(UserPreferences.Load(TempPath()).HandsFree); // nothing saved: on
    }

    [Fact]
    public void Auto_update_is_on_by_default_and_stays_off_once_turned_off()
    {
        Assert.True(UserPreferences.Load(TempPath()).AutoUpdate);
        var path = TempPath();
        new UserPreferences { AutoUpdate = false }.Save(path);
        Assert.False(UserPreferences.Load(path).AutoUpdate);
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var p = UserPreferences.Load(TempPath());
        Assert.Equal(new UserPreferences { VoiceDisplay = "face", SetupDone = false }, p); // no file: the first start // a loaded style is always resolved
        Assert.Equal("auto", p.VoiceDisplayColor);
        Assert.True(p.Expressive);
        Assert.True(p.Relay);
        Assert.True(p.WebSearch);
        Assert.False(p.Conversation);
        Assert.True(p.RecognizeSpeakers);
        Assert.True(p.HandsFree); // a first start listens at once
        Assert.Equal(TtsChunking.Sentences, p.Chunking);
        Assert.Equal(300, p.ListPaneWidth);
        Assert.Equal("conversations", p.SideView);
        Assert.True(p.SideBarOpen);
        Assert.Equal(420, p.HistoryPaneWidth);
        Assert.True(p.HistoryOpen);
        Assert.True(p.Face);
        Assert.Null(p.FaceModelPath);
        Assert.Equal("male", p.FaceBuiltIn);
        Assert.True(p.CiteMemory);
        Assert.True(p.Acknowledge);
        Assert.True(p.MinimizeToTray); // the window goes to the notification area unless told otherwise
        Assert.False(p.TrayNoticeShown); // and says so the first time
    }

    [Fact]
    public void Relay_saved_with_the_old_default_starts_on()
    {
        // Files written before relay became on by default stored "relay": false.
        var path = TempPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"relay\":false,\"expressive\":false}");
        var p = UserPreferences.Load(path);
        Assert.True(p.Relay);
        Assert.False(p.Expressive);
        // A choice made with the new key is kept.
        (p with { Relay = false, WebSearch = false }).Save(path);
        var again = UserPreferences.Load(path);
        Assert.False(again.Relay);
        Assert.False(again.WebSearch);
    }

    [Fact]
    public void Invalid_json_gives_defaults()
    {
        var path = TempPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");
        Assert.Equal(new UserPreferences { VoiceDisplay = "face", SetupDone = true }, UserPreferences.Load(path)); // a file was there: not a first start
    }

    [Fact]
    public void Unknown_chunking_falls_back_to_sentences()
    {
        var path = TempPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"voice\":\"x\",\"chunking\":\"paragraphs\"}");
        var p = UserPreferences.Load(path);
        Assert.Equal(TtsChunking.Sentences, p.Chunking);
        Assert.Equal("x", p.Voice);
    }

    [Fact]
    public void Reactivity_defaults_to_equilibre_and_round_trips()
    {
        Assert.Equal(Reactif.Equilibre, new UserPreferences().Reactivity);
        var path = TempPath();
        (new UserPreferences { Reactivity = Reactif.Rapide }).Save(path);
        Assert.Equal(Reactif.Rapide, UserPreferences.Load(path).Reactivity);
        (new UserPreferences { Reactivity = Reactif.Qualite }).Save(path);
        Assert.Equal(Reactif.Qualite, UserPreferences.Load(path).Reactivity);
    }

    [Fact]
    public void Unknown_reactivity_falls_back_to_equilibre()
    {
        var path = TempPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"reactivity\":\"turbo\",\"chunking\":\"first\"}");
        var p = UserPreferences.Load(path);
        Assert.Equal(Reactif.Equilibre, p.Reactivity);
        Assert.Equal(TtsChunking.First, p.Chunking);
    }
}

internal static class RepoRoot
{
    public static string Path { get; } = Find();

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "PersonalAssistantVoiceChat.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found");
    }
}
