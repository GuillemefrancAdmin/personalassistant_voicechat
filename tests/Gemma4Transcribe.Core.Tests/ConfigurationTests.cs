using Gemma4Transcribe.Core.Configuration;

namespace Gemma4Transcribe.Core.Tests;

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
        Assert.Equal("low", s.ContinueReasoningEffort);
        Assert.Equal(25, s.RelayMaxWords);
        Assert.Equal("http://localaitools:3900", s.VoiceStudioUrl);
        Assert.Equal("omnivoice", s.VoiceStudioModel);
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
            ["VOICE_STUDIO_URL"] = "http://vs:3900/",
        });
        Assert.Equal("http://host:4000/v1", s.LiteLlmBaseUrl);
        Assert.Equal("http://vs:3900", s.VoiceStudioUrl);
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
    public void Custom_prompt_is_used()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["TRANSCRIBE_PROMPT"] = "Transcribe in English." });
        Assert.Equal("Transcribe in English.", s.TranscribePrompt);
    }

    [Theory]
    [InlineData("VOICE_STUDIO_SEED", "abc")]
    [InlineData("VOICE_STUDIO_NUM_STEP", "1.5")]
    [InlineData("RELAY_MAX_WORDS", "many")]
    [InlineData("LITELLM_BASE_URL", "localaitools:4000")]
    [InlineData("VOICE_STUDIO_URL", "ftp://x")]
    [InlineData("TRANSCRIBE_TEMPERATURE", "chaud")]
    [InlineData("TRANSCRIBE_TEMPERATURE", "-1")]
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
    }
}

public class UserPreferencesTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "g4t-tests", Guid.NewGuid() + ".json");

    [Fact]
    public void Round_trip()
    {
        var path = TempPath();
        var p = new UserPreferences { Voice = "Narrateur", Chunking = TtsChunking.Block, Expressive = false, Relay = true, HandsFree = true, LiveEnabled = false };
        p.Save(path);
        Assert.Equal(p, UserPreferences.Load(path));
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var p = UserPreferences.Load(TempPath());
        Assert.Equal(new UserPreferences(), p);
        Assert.True(p.Expressive);
        Assert.False(p.Relay);
        Assert.False(p.HandsFree);
        Assert.Equal(TtsChunking.Sentences, p.Chunking);
    }

    [Fact]
    public void Invalid_json_gives_defaults()
    {
        var path = TempPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");
        Assert.Equal(new UserPreferences(), UserPreferences.Load(path));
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
}

internal static class RepoRoot
{
    public static string Path { get; } = Find();

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Gemma4Transcribe.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found");
    }
}
