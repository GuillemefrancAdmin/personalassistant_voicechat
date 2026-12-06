using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Setup;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class SetupServerLinesTests
{
    private static DiagnosticsRun Run(params CheckStep[] steps) => new(DateTimeOffset.Now, steps);

    [Fact]
    public void Four_plain_lines_with_a_refused_key_saying_what_to_do()
    {
        var lines = SetupServerLines.From(Run(
            new CheckStep(CheckIds.Relay, "relay", false, 10, "LiteLLM 401: Authentication Error, sk-abc is invalid"),
            new CheckStep(CheckIds.GemmaText, "gemma", false, 10, "LiteLLM 401: Authentication Error"),
            new CheckStep(CheckIds.Whisper, "whisper", true, 10),
            new CheckStep(CheckIds.Voice + " Anna", "voice Anna", false, 10, "Voice Studio 500: engine crashed"),
            new CheckStep(CheckIds.Voice + " Bruno", "voice Bruno", true, 10),
            new CheckStep(CheckIds.WebSearch, "web", false, 0, SkippedBecause: "SEARXNG_URL")), ["sk-abc"]);
        Assert.Equal(["Modèle de réponse", "Transcription", "Voix", "Recherche web"], lines.Select(l => l.Name));
        Assert.Equal(SetupServiceLine.Failed, lines[0].Status);
        Assert.Equal("✗", lines[0].Glyph);
        Assert.Equal("Clé d'accès refusée : vérifie LITELLM_API_KEY dans Outils › Serveur.", lines[0].Text);
        Assert.DoesNotContain("sk-abc", lines[0].Text);
        Assert.Equal(SetupServiceLine.Ok, lines[1].Status);
        Assert.Equal(SetupServiceLine.Ok, lines[2].Status);
        Assert.Equal(SetupServiceLine.NotConfigured, lines[3].Status);
    }

    [Fact]
    public void Gemma_answers_when_the_relay_is_off()
    {
        var lines = SetupServerLines.From(Run(
            new CheckStep(CheckIds.Relay, "relay", false, 0, SkippedBecause: "relay off"),
            new CheckStep(CheckIds.GemmaText, "gemma", true, 10)));
        Assert.Equal(SetupServiceLine.Ok, lines[0].Status);
        Assert.Equal(SetupServiceLine.NotConfigured, lines[2].Status); // no voice check in this run
    }

    [Fact]
    public void Setup_done_is_false_on_a_first_start_and_true_for_an_existing_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pa-setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "preferences.json");
            Assert.False(UserPreferences.Load(path).SetupDone);
            File.WriteAllText(path, "{ \"handsFree\": true }");
            Assert.True(UserPreferences.Load(path).SetupDone);
            File.WriteAllText(path, "{ \"setupDone\": false }");
            Assert.False(UserPreferences.Load(path).SetupDone);
        }
        finally { Directory.Delete(dir, true); }
    }
}
