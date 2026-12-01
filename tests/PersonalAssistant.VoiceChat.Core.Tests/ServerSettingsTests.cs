using System.Diagnostics.CodeAnalysis;
using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class ServerSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pa-settings-").FullName;
    private string EnvPath => Path.Combine(_dir, ".env");
    private string OverridesPath => Path.Combine(_dir, "data", ServerSettingsEditor.OverridesFileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Records every key <see cref="AppSettings.FromValues"/> asks for.</summary>
    private sealed class RecordingValues : IReadOnlyDictionary<string, string>
    {
        public HashSet<string> Asked { get; } = new(StringComparer.Ordinal);
        public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value)
        {
            Asked.Add(key);
            value = null;
            return false;
        }
        public bool ContainsKey(string key) => TryGetValue(key, out _);
        public string this[string key] => throw new KeyNotFoundException(key);
        public IEnumerable<string> Keys => [];
        public IEnumerable<string> Values => [];
        public int Count => 0;
        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => Enumerable.Empty<KeyValuePair<string, string>>().GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void Catalog_lists_every_setting_the_app_reads()
    {
        var values = new RecordingValues();
        AppSettings.FromValues(values);
        var missing = values.Asked.Except(SettingsCatalog.All.Select(s => s.Key)).Except(SettingsCatalog.EnvOnly).ToList();
        Assert.Empty(missing);
        Assert.All(SettingsCatalog.EnvOnly, k => Assert.Contains(k, values.Asked)); // no stale .env-only key
        Assert.Equal(SettingsCatalog.All.Count, SettingsCatalog.All.Select(s => s.Key).Distinct().Count());
    }

    [Fact]
    public void Every_setting_has_a_description_and_no_stale_one_remains()
    {
        Assert.Empty(SettingsCatalog.All.Where(s => s.Help.Length < 20).Select(s => s.Key));
        Assert.DoesNotContain(SettingsHelp.Texts.Keys, k => SettingsCatalog.Find(k) is null);
    }

    [Fact]
    public void The_addresses_around_the_proxy_are_not_in_the_server_view()
    {
        foreach (var key in new[] { "WHISPER_URL", "WHISPER_API_KEY", "VOICE_STUDIO_VOICES_URL", "VOICE_STUDIO_VOICES_API_KEY" })
        {
            Assert.Null(SettingsCatalog.Find(key));
            Assert.Contains(key, SettingsCatalog.EnvOnly);
        }
    }

    [Fact]
    public void Catalog_reads_the_value_in_force()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_MODEL"] = "m", ["VOICE_STUDIO_SEED"] = "" });
        Assert.Equal("m", SettingsCatalog.Find("litellm_model")!.Read(s));
        Assert.Equal("", SettingsCatalog.Find("VOICE_STUDIO_SEED")!.Read(s)); // empty = not sent
        Assert.Equal("true", SettingsCatalog.Find("ANSWER_FROM_TEXT")!.Read(s));
        Assert.True(SettingsCatalog.Find("LITELLM_API_KEY")!.Secret);
    }

    [Fact]
    public void Update_token_is_a_secret_never_reported_nor_logged()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["GITHUB_UPDATE_TOKEN"] = " github_pat_abc " });
        Assert.Equal("github_pat_abc", s.GitHubUpdateToken);
        Assert.True(s.UpdatesConfigured);
        // get_server_settings sends no value for a secret (AssistantControlAdapter: Info.Secret ? null : value).
        Assert.True(SettingsCatalog.Find("GITHUB_UPDATE_TOKEN")!.Secret);
        Assert.Contains("github_pat_abc", PersonalAssistant.VoiceChat.Core.Diagnostics.LogRedaction.SecretValues(s));
        Assert.Equal(AppSettings.DefaultUpdateRepo, SettingsCatalog.Find("GITHUB_UPDATE_REPO")!.Read(s));
        Assert.Equal("6", SettingsCatalog.Find("UPDATE_CHECK_HOURS")!.Read(s));
        Assert.False(AppSettings.FromValues(new Dictionary<string, string>()).UpdatesConfigured);
    }

    [Fact]
    public void Overrides_win_over_dotenv()
    {
        File.WriteAllLines(EnvPath, ["LITELLM_MODEL=b", "CONTINUE_MODEL=keep"]);
        Directory.CreateDirectory(Path.GetDirectoryName(OverridesPath)!);
        File.WriteAllLines(OverridesPath, ["LITELLM_MODEL=\"c\""]);
        var s = AppSettings.Load(_dir, OverridesPath);
        Assert.Equal("c", s.LiteLlmModel);
        Assert.Equal("keep", s.ContinueModel);
        Assert.Equal("b", AppSettings.Load(_dir).LiteLlmModel); // without overrides, as before
    }

    [Fact]
    public void Written_values_read_back_unchanged()
    {
        var values = new Dictionary<string, string>
        {
            ["A"] = "Dis « bonjour » # pas un commentaire",
            ["B"] = "\"déjà entre guillemets\"",
            ["C"] = "",
            ["D"] = "  espaces  ",
        };
        EnvFile.Write(OverridesPath, values, "commentaire");
        Assert.Equal(values, EnvFile.Read(OverridesPath));
    }

    private ServerSettingsEditor Editor(AppSettings? running = null) =>
        new(EnvPath, OverridesPath, new Dictionary<string, string>(), running ?? AppSettings.Load(_dir, OverridesPath));

    [Fact]
    public void Saving_writes_the_override_and_says_a_restart_is_needed()
    {
        File.WriteAllLines(EnvPath, ["CONTINUE_MODEL=a"]);
        var editor = Editor();
        Assert.False(editor.RestartNeeded);
        Assert.Empty(editor.Save(new Dictionary<string, string?> { ["CONTINUE_MODEL"] = "other\nline" }));
        var setting = editor.List().Single(s => s.Info.Key == "CONTINUE_MODEL");
        Assert.Equal("other line", setting.Value); // a .env value is one line
        Assert.True(setting.Overridden);
        Assert.True(setting.PendingRestart);
        Assert.True(editor.RestartNeeded);
        Assert.Equal("other line", AppSettings.Load(_dir, OverridesPath).ContinueModel);

        // Rétablir: back to .env's value, nothing pending against the running app.
        Assert.Empty(editor.Save(new Dictionary<string, string?> { ["CONTINUE_MODEL"] = null }));
        Assert.False(editor.List().Single(s => s.Info.Key == "CONTINUE_MODEL").Overridden);
        Assert.False(editor.RestartNeeded);
    }

    [Fact]
    public void Invalid_values_are_refused_and_nothing_is_written()
    {
        var editor = Editor();
        var errors = editor.Save(new Dictionary<string, string?>
        {
            ["LITELLM_BASE_URL"] = "localhost:4000",
            ["RELAY_MAX_WORDS"] = "many",
        });
        Assert.Contains(errors, e => e.StartsWith("LITELLM_BASE_URL must be an absolute http(s) URL"));
        Assert.Contains(errors, e => e.StartsWith("RELAY_MAX_WORDS must be an integer"));
        Assert.False(File.Exists(OverridesPath));

        Assert.Equal(["NOPE is not a setting of the app."], editor.Save(new Dictionary<string, string?> { ["NOPE"] = "1" }));
    }
}
