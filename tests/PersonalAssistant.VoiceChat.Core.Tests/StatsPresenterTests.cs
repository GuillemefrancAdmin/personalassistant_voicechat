using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class StatsPresenterTests
{
    [Theory]
    [InlineData(349.6, "350 ms")]
    [InlineData(349.4, "349 ms")]
    [InlineData(999.4, "999 ms")]
    [InlineData(1000, "1.00 s")]
    [InlineData(1400, "1.40 s")]
    [InlineData(12345, "12.35 s")]
    public void Formats_durations(double ms, string expected)
    {
        Assert.Equal(expected, StatsPresenter.FormatMs(ms));
    }

    [Fact]
    public void Unknown_duration_is_null()
    {
        Assert.Null(StatsPresenter.FormatMs(null));
        Assert.Null(StatsPresenter.FormatMs(double.NaN));
    }

    private static Dictionary<string, string> Chips(IReadOnlyList<StatGroup> groups) =>
        groups.SelectMany(g => g.Chips.Select(c => (Key: $"{g.Name}/{c.Label}", c.Value))).ToDictionary(x => x.Key, x => x.Value);

    [Fact]
    public void Transcribe_stats_chips()
    {
        var server = new AnswerStats
        {
            Mode = PipelineMode.Transcribe, AudioMs = 4174.1, ConvertMs = 30.9, FirstTokenMs = 250,
            GenerateMs = 800, PromptTokens = 120, CompletionTokens = 30, TokensPerS = 52.3, ServerMs = 840,
        };
        var c = Chips(StatsPresenter.Build(new MessageStats(server, ClientFirstTokenMs: 260, ClientTotalMs: 850, StopToRequestMs: 40)));
        Assert.Equal("4.17 s", c["Entrée/Audio"]);
        Assert.Equal("31 ms", c["Entrée/Conversion"]);
        Assert.Equal("800 ms", c["STT/Décodage"]);
        Assert.Equal("250 ms", c["STT/1er token"]);
        Assert.Equal("5.2×", c["STT/Temps réel"]);
        Assert.Equal("120 → 30", c["Tokens/Entrée → sortie"]);
        Assert.Equal("52.3 tok/s", c["Tokens/Vitesse"]);
        Assert.Equal("850 ms", c["Tokens/Total"]);
        Assert.Equal("300 ms", c["Latence/1er texte"]);
        Assert.False(c.ContainsKey("LLM/1er token"));
        Assert.False(c.ContainsKey("Latence/Voix → voix"));
    }

    [Fact]
    public void Answer_with_relay_and_tts_chips()
    {
        var server = new AnswerStats
        {
            Mode = PipelineMode.Answer, AudioMs = 3000, ConvertMs = 20, QuestionMs = 320, FirstTokenMs = 200,
            GenerateMs = 600, Relay = true, Continued = true, OpenerChars = 40, ContinueFirstTokenMs = 1500, ContinueMs = 5000,
        };
        var tts = new TtsStats("p1", 3, [600, 700, 800], 6000, 1400, 250);
        var c = Chips(StatsPresenter.Build(new MessageStats(server, Tts: tts), "Narrateur"));
        Assert.Equal("320 ms", c["STT/Décodage"]);
        Assert.False(c.ContainsKey("STT/1er token"));
        Assert.Equal("200 ms", c["LLM/1er token"]);
        Assert.Equal("oui", c["Relais/Suite"]);
        Assert.Equal("Narrateur", c["TTS/Voix"]);
        Assert.Equal("3", c["TTS/Phrases"]);
        Assert.Equal("700 ms", c["TTS/Synthèse"]);
        Assert.Equal("600 ms", c["TTS/1re phrase"]);
        Assert.Equal("0.35", c["TTS/RTF"]);
        Assert.Equal("250 ms", c["TTS/Attentes"]);
        Assert.Equal("1.40 s", c["Latence/Voix → voix"]);
    }

    [Fact]
    public void Relay_short_answer_labels()
    {
        var s = new AnswerStats { Mode = PipelineMode.Answer, Relay = true, Continued = false, OpenerChars = 30 };
        Assert.Equal("rien à ajouter", Chips(StatsPresenter.Build(new MessageStats(s)))["Relais/Suite"]);
        s.OpenerChars = null;
        Assert.Equal("réponse courte", Chips(StatsPresenter.Build(new MessageStats(s)))["Relais/Suite"]);
    }

    [Fact]
    public void Web_search_chips()
    {
        var s = new AnswerStats { Mode = PipelineMode.Answer, Relay = true, Continued = true, OpenerChars = 30 };
        Assert.Equal("désactivée", Chips(StatsPresenter.Build(new MessageStats(s)))["Relais/Recherche web"]);

        s.WebSearch = true;
        s.SearchDecisionMs = 151.4;
        var c = Chips(StatsPresenter.Build(new MessageStats(s)));
        Assert.Equal("non utilisée", c["Relais/Recherche web"]);
        Assert.Equal("151 ms", c["Relais/Temps décision"]);
        Assert.False(c.ContainsKey("Relais/Temps recherche"));
        Assert.False(c.ContainsKey("Relais/Ta réponse"));

        s.SearchPending = "météo Saguenay 18 novembre 2026";
        Assert.Equal("météo Saguenay 18 novembre 2026", Chips(StatsPresenter.Build(new MessageStats(s)))["Relais/Recherche proposée"]);

        s.SearchPending = null;
        s.ConfirmReply = "oui";
        s.SearchQueries = ["météo Saguenay"];
        s.SearchResults = [5];
        s.SearchMs = 900;
        s.WebSearchError = "timeout";
        c = Chips(StatsPresenter.Build(new MessageStats(s)));
        Assert.Equal("oui, recherche lancée", c["Relais/Ta réponse"]);
        Assert.Equal("1 (5 résultats)", c["Relais/Recherche web"]);
        Assert.Equal("900 ms", c["Relais/Temps recherche"]);
        Assert.Equal("timeout", c["Relais/Erreur recherche"]);

        s.ConfirmReply = "non";
        Assert.Equal("non, arrêt", Chips(StatsPresenter.Build(new MessageStats(s)))["Relais/Ta réponse"]);
        s.ConfirmReply = "autre";
        Assert.Equal("autre question", Chips(StatsPresenter.Build(new MessageStats(s)))["Relais/Ta réponse"]);
    }

    [Fact]
    public void Chips_have_french_help_text_and_empty_groups_are_hidden()
    {
        var groups = StatsPresenter.Build(new MessageStats(new AnswerStats { Mode = PipelineMode.Transcribe, AudioMs = 1000 }));
        Assert.All(groups.SelectMany(g => g.Chips), c => Assert.False(string.IsNullOrWhiteSpace(c.Help)));
        Assert.DoesNotContain(groups, g => g.Name == "TTS");
        Assert.DoesNotContain(groups, g => g.Name == "Latence");
    }
}

public class SpeakerStatsTests
{
    private static Dictionary<string, string> Chips(AnswerStats server) =>
        StatsPresenter.Build(new MessageStats(server))
            .SelectMany(g => g.Chips.Select(c => (Key: $"{g.Name}/{c.Label}", c.Value)))
            .ToDictionary(x => x.Key, x => x.Value);

    private static AnswerStats Stats(SpeakerResult? speaker, PipelineMode mode = PipelineMode.Answer) =>
        new() { Mode = mode, AudioMs = 3000, Speaker = speaker };

    [Fact]
    public void Known_speaker_shows_name_score_and_time()
    {
        var c = Chips(Stats(new SpeakerResult("id1", "Marie", 0.724, 33.6)));
        Assert.Equal("Marie", c["Voix/Qui parle"]);
        Assert.Equal("0,72", c["Voix/Score"]);
        Assert.Equal("34 ms", c["Voix/Temps"]);
    }

    [Fact]
    public void Unknown_voice_shows_inconnue_with_its_best_score()
    {
        var c = Chips(Stats(new SpeakerResult(null, null, 0.31, 28)));
        Assert.Equal("inconnue", c["Voix/Qui parle"]);
        Assert.Equal("0,31", c["Voix/Score"]);
        Assert.Equal("28 ms", c["Voix/Temps"]);
    }

    [Fact]
    public void Short_recording_says_trop_court_without_score_or_time()
    {
        var c = Chips(Stats(new SpeakerResult(null, null, null, 1, Skipped: "short")));
        Assert.Equal("trop court", c["Voix/Qui parle"]);
        Assert.DoesNotContain("Voix/Score", c.Keys);
        Assert.DoesNotContain("Voix/Temps", c.Keys);
    }

    [Fact]
    public void Unavailable_shows_the_reason_and_a_timeout_says_so()
    {
        var c = Chips(Stats(new SpeakerResult(null, null, null, 0, Error: "modèle introuvable (x.onnx)")));
        Assert.Equal("indisponible — modèle introuvable (x.onnx)", c["Voix/Qui parle"]);
        Assert.DoesNotContain("Voix/Temps", c.Keys);

        var t = Chips(Stats(new SpeakerResult(null, null, null, 412, Error: "timeout")));
        Assert.Equal("délai dépassé", t["Voix/Qui parle"]);
        Assert.Equal("412 ms", t["Voix/Temps"]);
    }

    [Fact]
    public void No_recognition_means_no_voice_group()
    {
        Assert.DoesNotContain(StatsPresenter.Build(new MessageStats(Stats(null))), g => g.Name == "Voix");
        Assert.DoesNotContain(
            StatsPresenter.Build(new MessageStats(Stats(new SpeakerResult("i", "Marie", 0.9, 5), PipelineMode.Transcribe))),
            g => g.Name == "Voix");
    }
}
