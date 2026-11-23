using PersonalAssistant.VoiceChat.Core.Commands;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class VoiceCommandTests
{
    private static RecognizedWord[] Heard(string text, double conf = 1.0) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => new RecognizedWord(w, conf))];

    public static IEnumerable<object[]> ModelPhrases =>
        VoiceCommands.All.SelectMany(c => c.Phrases.Select(p => new object[] { p, c.Name }));

    [Theory]
    [MemberData(nameof(ModelPhrases))]
    public void Every_model_phrase_runs_its_command(string phrase, string name) =>
        Assert.Equal(name, VoiceCommands.Match(Heard(phrase))?.Name);

    [Fact]
    public void Names_and_phrases_are_unique()
    {
        Assert.Equal(VoiceCommands.All.Count, VoiceCommands.All.Select(c => c.Name).Distinct().Count());
        var phrases = VoiceCommands.All.SelectMany(c => c.AllPhrases).Select(VoiceCommands.Normalize).ToList();
        Assert.Equal(phrases.Count, phrases.Distinct().Count());
        Assert.Equal(16, VoiceCommands.All.Count);
    }

    [Theory]
    [InlineData("pause s'il te plaît")] // a command inside a sentence
    [InlineData("mets la page en pause")]
    [InlineData("voix")] // part of a phrase
    [InlineData("oui")]
    [InlineData("veille")] // a grammar word that is not a phrase alone
    [InlineData("pause [unk]")]
    [InlineData("[unk]")]
    public void Anything_but_a_whole_phrase_runs_nothing(string heard) =>
        Assert.Null(VoiceCommands.Match(Heard(heard)));

    [Fact]
    public void Nothing_heard_runs_nothing() => Assert.Null(VoiceCommands.Match([]));

    [Fact]
    public void Each_word_must_reach_the_threshold()
    {
        Assert.Null(VoiceCommands.Match([new("change", 1.0), new("de", 0.84), new("voix", 1.0)]));
        Assert.Equal("next_voice", VoiceCommands.Match([new("change", 1.0), new("de", 0.85), new("voix", 1.0)])?.Name);
    }

    [Fact]
    public void A_trained_threshold_replaces_the_default_for_that_command_only()
    {
        var trained = new Dictionary<string, double> { ["stop"] = 0.6 };
        Assert.Equal("stop", VoiceCommands.Match(Heard("tais-toi", 0.65), trained)?.Name);
        Assert.Null(VoiceCommands.Match(Heard("tais-toi", 0.65)));
        Assert.Null(VoiceCommands.Match(Heard("pause", 0.65), trained)); // pause keeps 0.85
    }

    [Theory]
    [InlineData("Stop.", "stop")]
    [InlineData("Arrête !", "stop")] // transcript-only: missing from the small model
    [InlineData("  Répète.  ", "repeat")]
    [InlineData("Voix précédente.", "previous_voice")]
    [InlineData("Réveille-toi !", "wake")]
    [InlineData("Nouvelle conversation", "new_conversation")]
    [InlineData("TAIS-TOI", "stop")]
    [InlineData("Quelles sont les commandes ?", "help")]
    public void A_transcript_that_is_exactly_a_phrase_runs_its_command(string transcript, string name) =>
        Assert.Equal(name, VoiceCommands.MatchText(transcript)?.Name);

    [Theory]
    [InlineData("Arrête de parler de la météo.")]
    [InlineData("Quelle est la pause syndicale ?")]
    [InlineData("Le temps est magnifique aujourd'hui.")]
    [InlineData("")]
    public void Other_transcripts_run_nothing(string transcript) => Assert.Null(VoiceCommands.MatchText(transcript));

    [Fact]
    public void Transcript_only_phrases_are_kept_out_of_the_grammar()
    {
        var grammar = VoiceCommands.GrammarPhrases.ToHashSet();
        Assert.DoesNotContain("arrête", grammar);
        Assert.DoesNotContain("répète", grammar);
        Assert.Contains("stop", grammar);
        Assert.Null(VoiceCommands.Match(Heard("arrête"))); // only the transcript can run it
    }

    [Theory]
    [InlineData("Mets-toi en VEILLE", "mets toi en veille")]
    [InlineData("réveille-toi", "reveille toi")]
    [InlineData("Ça suffit !", "ca suffit")]
    [InlineData("d'avant", "d avant")]
    public void Normalize_ignores_case_accents_and_punctuation(string text, string expected) =>
        Assert.Equal(expected, VoiceCommands.Normalize(text));

    [Fact]
    public void Commands_are_found_by_name() =>
        Assert.Same(VoiceCommands.NextVoice, VoiceCommands.ByName(" NEXT_VOICE "));

    [Theory]
    [InlineData(0.93, 0.97, 0.83)]
    [InlineData(1.0, 1.0, 0.9)] // at most 0.9
    [InlineData(0.5, 0.9, 0.6)] // at least 0.6
    public void Trained_threshold_is_the_lowest_confidence_minus_a_tenth(double a, double b, double expected) =>
        Assert.Equal(expected, VoiceCommands.TrainedThreshold([a, b]));

    [Fact]
    public void Vosk_results_are_parsed()
    {
        var words = VoskCommandRecognizer.Parse("""{"result":[{"conf":0.97,"end":1.0,"start":0.5,"word":"voix"},{"conf":1.0,"word":"suivante"}],"text":"voix suivante"}""");
        Assert.Equal([new RecognizedWord("voix", 0.97), new RecognizedWord("suivante", 1.0)], words);
        Assert.Empty(VoskCommandRecognizer.Parse("""{"text":""}"""));
    }

    [Fact]
    public void A_missing_model_says_how_to_get_it()
    {
        using var rec = new VoskCommandRecognizer(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
        Assert.Contains("download.ps1", rec.Unavailable);
        Assert.Empty(rec.Recognize(new float[1600]));
    }
}

/// <summary>The real Vosk model, when it was downloaded (deploy\command-model\download.ps1). PAVC_REQUIRE_COMMAND_MODEL=1
/// makes a missing model a failure.</summary>
public class VoskCommandRecognizerTests
{
    private static string? ModelPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "models", "commands", "vosk-model-small-fr-0.22");
            if (Directory.Exists(path)) return path;
        }
        return null;
    }

    [Fact]
    public void The_real_model_loads_and_hears_no_command_in_silence_or_noise()
    {
        if (ModelPath() is not { } path)
        {
            Assert.True(Environment.GetEnvironmentVariable("PAVC_REQUIRE_COMMAND_MODEL") != "1", "command model missing");
            return;
        }
        using var rec = new VoskCommandRecognizer(path);
        Assert.Null(rec.Warm());
        Assert.Null(VoiceCommands.Match(rec.Recognize(new float[16000])));
        var rnd = new Random(3);
        var noise = Enumerable.Range(0, 24000).Select(_ => (float)((rnd.NextDouble() - 0.5) * 0.02)).ToArray();
        Assert.Null(VoiceCommands.Match(rec.Recognize(noise)));
    }
}

public class CommandTrainingTests
{
    private static IReadOnlyList<RecognizedWord> Heard(string text, double conf) =>
        [.. text.Split(' ').Select(w => new RecognizedWord(w, conf))];

    [Fact]
    public void Recognized_twice_keeps_a_threshold_from_the_samples()
    {
        var t = new CommandTraining();
        var r = t.Train(VoiceCommands.Pause, [Heard("pause", 0.93), Heard("pause", 0.97)]);
        Assert.True(r.Ok);
        Assert.Equal(0.83, r.Threshold);
        Assert.Equal(0.83, t.Thresholds["pause"]);
        Assert.NotNull(t.Trained);
    }

    [Fact]
    public void A_sample_heard_as_something_else_keeps_the_default_and_suggests_synonyms()
    {
        var t = new CommandTraining();
        var r = t.Train(VoiceCommands.Stop, [Heard("tais-toi", 0.9), Heard("[unk]", 1.0)]);
        Assert.False(r.Ok);
        Assert.False(t.Thresholds.ContainsKey("stop"));
        Assert.Equal("[unk]", r.Samples[1].Heard);
        Assert.Equal(["silence", "assez", "tais-toi"], r.Suggestions);
    }

    [Fact]
    public void Low_confidence_samples_still_train_with_a_low_threshold()
    {
        var t = new CommandTraining();
        var r = t.Train(VoiceCommands.Stop, [Heard("tais-toi", 0.47), Heard("tais-toi", 0.7)]);
        Assert.Equal(0.6, r.Threshold); // floor
    }

    [Fact]
    public void The_file_round_trips_without_audio_and_drops_unknown_or_out_of_range_entries()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var t = new CommandTraining();
            t.Train(VoiceCommands.Pause, [Heard("pause", 0.95), Heard("pause", 0.95)]);
            t.Save(path);
            var text = File.ReadAllText(path);
            Assert.Contains("\"pause\": 0.85", text);
            Assert.Equal(0.85, CommandTraining.Load(path).Thresholds["pause"]);

            File.WriteAllText(path, """{"thresholds":{"pause":0.7,"dance":0.7,"stop":2}}""");
            var loaded = CommandTraining.Load(path);
            Assert.Equal(["pause"], loaded.Thresholds.Keys);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_missing_or_broken_file_means_no_training()
    {
        Assert.Empty(CommandTraining.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json")).Thresholds);
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{ not json");
            Assert.Empty(CommandTraining.Load(path).Thresholds);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_file_sits_next_to_the_preferences() =>
        Assert.Equal(Path.Combine("C:\\data", "voice-commands.json"), CommandTraining.DefaultPath(Path.Combine("C:\\data", "preferences.json")));
}
