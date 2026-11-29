using System.Net;
using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Tts;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class DiagnosticsRunnerTests
{
    private sealed class FakeSpeech(bool fail = false) : ISpeechSynthesizer
    {
        public List<string?> Voices { get; } = [];
        public Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct)
        {
            lock (Voices) Voices.Add(voice);
            return fail ? throw new VoiceStudioException("Voice Studio unreachable: down") : Task.FromResult(new float[10]);
        }
    }

    private static AppSettings Settings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["CONTINUE_REASONING_EFFORT"] = "none",
            ["WEB_SEARCH_TOOL"] = "web-search",
        };
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    private static (DiagnosticsRunner, FakeHandler) Create(AppSettings s, FakeSpeech speech, HttpStatusCode llmStatus = HttpStatusCode.OK)
    {
        var h = new FakeHandler((req, _) => Task.FromResult(req.Uri.AbsolutePath.EndsWith("/search/web-search")
            ? Json(HttpStatusCode.OK, "{\"results\":[{\"title\":\"t\",\"url\":\"https://a.ex/\",\"snippet\":\"s\"}]}")
            : llmStatus != HttpStatusCode.OK ? PlainText(llmStatus, "down")
            // A stream request is the speculative probe: answer it with SSE text, as a route that
            // accepts a partial turn does.
            : req.IsStream ? Stream(new ScriptedStream(Sse([" Paris."])))
            : Completion("Bonjour")));
        var http = new HttpClient(h);
        var warm = new DiagnosticsRunner(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, speech,
            s.WebSearchConfigured ? new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5) : null);
        return (warm, h);
    }

    [Fact]
    public async Task The_checks_ask_the_proxy_to_store_no_memory()
    {
        // « Dis bonjour. » to the relay model was stored by Mem0 as « the user greeted the assistant » at every launch.
        var (warm, h) = Create(Settings(), new FakeSpeech());
        await warm.RunAsync(["v1"]);

        var chats = h.Requests.Where(r => r.Uri.AbsolutePath.EndsWith("/chat/completions") && !r.HasAudio).ToList();
        Assert.Contains(chats, r => r.Model == "big" && !r.IsStream); // the relay check
        Assert.Contains(chats, r => r.Model == "big" && r.IsStream); // the speculative probe
        Assert.All(chats, r => Assert.Equal("1", r.Header(MemoryHeaders.Readonly)));
    }

    [Fact]
    public async Task A_run_keeps_its_steps_so_they_can_be_read_back()
    {
        // Startup stores its run; « Vérifications » and the control point read it back without running the checks again.
        var s = Settings();
        var (warm, _) = Create(s, new FakeSpeech());
        var run = await warm.RunAsync(["v1"]);

        var stored = new DiagnosticsRun(run.At, [.. run.Steps]);
        Assert.Equal(run.Summary, stored.Summary);
        Assert.Equal(run.At, stored.At);
        Assert.Equal(
            run.Steps.Select(t => (t.Id, t.Ok, t.Skipped, t.Error, t.SkippedBecause, t.ElapsedMs >= 0)),
            stored.Steps.Select(t => (t.Id, t.Ok, t.Skipped, t.Error, t.SkippedBecause, t.ElapsedMs >= 0)));
        Assert.Contains(CheckIds.GemmaAudio, stored.Steps.Select(t => t.Id));
    }

    [Fact]
    public async Task Loads_relay_then_gemma_text_and_audio_plus_search_and_each_voice()
    {
        var speech = new FakeSpeech();
        var (warm, h) = Create(Settings(), speech);
        var steps = (await warm.RunAsync(["b55cfbdd", "3e46a72a", "b55cfbdd"])).Steps;

        Assert.All(steps.Where(s => !s.Skipped), s => Assert.True(s.Ok, s.Error));
        var chats = h.Requests.Where(r => r.Uri.AbsolutePath.EndsWith("/chat/completions")).ToList();
        Assert.Equal(["big", "big", "gemma", "gemma"], chats.Select(r => r.Model));
        Assert.Equal("none", chats[0].Json["reasoning_effort"]!.GetValue<string>());
        Assert.True(chats[1].IsStream); // the speculative probe streams, as the speculation does
        Assert.False(chats[2].HasAudio);
        Assert.True(chats[3].HasAudio); // Gemma last, with audio
        Assert.All(chats.Where(c => !c.IsStream), r => Assert.Equal(5, r.Json["max_tokens"]!.GetValue<int>()));
        Assert.Single(h.Requests, r => r.Uri.AbsolutePath.EndsWith("/search/web-search"));
        Assert.Equal(["b55cfbdd", "3e46a72a"], speech.Voices);
    }

    [Fact]
    public async Task The_speculative_probe_streams_and_passes_when_text_arrives()
    {
        // The fake route answers the probe with SSE text: the step goes ok.
        var (warm, h) = Create(Settings(), new FakeSpeech());
        var steps = (await warm.RunAsync(["default"])).Steps;
        Assert.Contains(steps, s => s is { Id: CheckIds.RelaySpeculative, Ok: true });

        var probe = h.Requests.Single(r => r.IsStream);
        Assert.Equal("big", probe.Model);
        var messages = probe.Json["messages"]!.AsArray();
        Assert.Equal("user", messages[^1]!["role"]!.GetValue<string>()); // the same layout as the speculation: the question last
        Assert.Equal(8, probe.Json["max_tokens"]!.GetValue<int>());

        // A route that answers with a completion and no deltas: the probe reports it failed, naming why.
        var plain = new FakeHandler((_, _) => Task.FromResult(Completion("Bonjour")));
        var s = Settings();
        var warm2 = new DiagnosticsRunner(new LiteLlmClient(new HttpClient(plain), s.LiteLlmBaseUrl, ""), s, new FakeSpeech());
        var down = (await warm2.RunAsync(["default"])).Steps;
        var step = down.Single(st => st.Id == CheckIds.RelaySpeculative);
        Assert.False(step.Ok);
        Assert.Contains("rien continué", step.Error);
    }

    [Fact]
    public async Task Skips_relay_and_search_when_not_configured()
    {
        var (warm, h) = Create(Settings(v => { v["CONTINUE_MODEL"] = ""; v["WEB_SEARCH_TOOL"] = ""; }), new FakeSpeech());
        var steps = (await warm.RunAsync(["default"])).Steps;
        Assert.Equal(["settings", "gemma text gemma", "gemma audio gemma", "voice default"],
            steps.Where(s => !s.Skipped && !s.Id.EndsWith(" file")).Select(s => s.Name));
        Assert.Contains(steps, s => s is { Id: CheckIds.Relay, SkippedBecause: "CONTINUE_MODEL" });
        Assert.Contains(steps, s => s is { Id: CheckIds.Whisper, SkippedBecause: "WHISPER_URL" });
        Assert.Contains(steps, s => s is { Id: CheckIds.WebSearch, SkippedBecause: "WEB_SEARCH_TOOL" });
        Assert.DoesNotContain(h.Requests, r => r.Uri.AbsolutePath.Contains("/search/"));
    }

    [Fact]
    public async Task Voice_checks_are_skipped_naming_the_litellm_setting_when_speech_is_not_configured()
    {
        var s = new AppSettings { LiteLlmModel = "gemma", ContinueModel = "big", LiteLlmBaseUrl = "" };
        var (warm, _) = Create(s, new FakeSpeech());
        var steps = (await warm.RunAsync(["default"])).Steps;
        Assert.Contains(steps, st => st is { Id: CheckIds.Voice, SkippedBecause: "LITELLM_BASE_URL" });
        Assert.DoesNotContain(steps, st => st.Name.StartsWith("voice default"));
    }

    [Fact]
    public async Task Proxy_500_behind_the_voice_check_fails_it_with_the_proxy_message()
    {
        // The real client against a proxy that cannot reach the synthesis service: the check fails naming the answer.
        var s = Settings();
        var h = new FakeHandler((req, _) => Task.FromResult(req.Uri.AbsolutePath.EndsWith("/audio/speech")
            ? Json(HttpStatusCode.InternalServerError, """{"error":{"message":"litellm.InternalServerError: connection refused"}}""")
            : req.IsStream ? Stream(new ScriptedStream(Sse([" Paris."]))) : Completion("Bonjour")));
        var http = new HttpClient(h);
        var warm = new DiagnosticsRunner(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, new VoiceStudioClient(http, s));
        var run = await warm.RunAsync(["default"]);

        var voice = Assert.Single(run.Steps, st => st.Id.StartsWith(CheckIds.Voice));
        Assert.False(voice.Ok);
        Assert.Contains("Voice Studio 500", voice.Error);
        Assert.Contains("connection refused", voice.Error);
        Assert.Contains(h.Requests, r => r.Uri.AbsolutePath.EndsWith("/audio/speech") && r.Uri.Host == "localaitools" && r.Uri.Port == 4000);
        Assert.Equal(1, run.FailedCount);
    }

    [Fact]
    public async Task Failures_are_reported_not_thrown()
    {
        var (warm, _) = Create(Settings(), new FakeSpeech(fail: true), HttpStatusCode.ServiceUnavailable);
        var steps = (await warm.RunAsync(["default"])).Steps;
        Assert.Contains(steps, s => s is { Name: "relay model big", Ok: false });
        Assert.Contains(steps, s => s is { Name: "voice default", Ok: false } && s.Error!.Contains("unreachable"));
        Assert.Contains(steps, s => s is { Name: "web search web-search", Ok: true });
    }
}

[Collection(SpeakerModelCollection.Name)]
public class SpeakerWarmUpTests
{
    private static (DiagnosticsRunner Warm, SpeakerIdentifier Speakers) Create(string model, string profiles)
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "", ["SPEAKER_MODEL"] = model, ["SPEAKER_PROFILES_PATH"] = profiles,
        });
        var handler = new FakeHandler((_, _) => Task.FromResult(Completion("Bonjour")));
        var speakers = SpeakerRecognition.Create(s, AppContext.BaseDirectory);
        return (new DiagnosticsRunner(new LiteLlmClient(new HttpClient(handler), s.LiteLlmBaseUrl, ""), s, speakers: speakers), speakers);
    }

    [Fact]
    public async Task Missing_model_is_reported_and_never_fatal()
    {
        using var dir = new TempDir();
        var (warm, speakers) = Create(dir.File("absent.onnx"), dir.File("s.json"));
        using var _ = speakers;
        var steps = (await warm.RunAsync([])).Steps;

        var step = Assert.Single(steps, s => s.Name == "speaker model");
        Assert.False(step.Ok);
        Assert.Contains("modèle introuvable", step.Error);
        Assert.Contains(steps, s => s.Name == "gemma text gemma" && s.Ok);
        Assert.False(speakers.Available);
        Assert.Contains("modèle introuvable", speakers.UnavailableReason);
        Assert.Contains("modèle introuvable", speakers.Identify([1, 2]).Error);
    }

    [ModelFact]
    public async Task Real_model_loads_and_the_profile_file_is_opened()
    {
        using var dir = new TempDir();
        var (warm, speakers) = Create(SpeakerFixtures.ModelPath!, dir.File("s.json"));
        using var _ = speakers;
        var steps = (await warm.RunAsync([])).Steps;
        Assert.True(Assert.Single(steps, s => s.Name == "speaker model").Ok);
        Assert.True(speakers.Available);
        Assert.Null(speakers.UnavailableReason);
        Assert.Empty(speakers.Store!.Profiles);
        Assert.False(speakers.HasProfiles);
    }

    [Fact]
    public void Relative_paths_start_at_the_app_folder_and_the_default_profile_file_sits_with_the_preferences()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal(Path.Combine(@"C:\app", @"models\speaker\x.onnx"), SpeakerRecognition.ResolvePath(@"models\speaker\x.onnx", @"C:\app"));
        Assert.Equal(@"D:\abs\x.onnx", SpeakerRecognition.ResolvePath(@"D:\abs\x.onnx", @"C:\app"));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(UserPreferences.DefaultPath)!, "speakers.json"), SpeakerRecognition.ProfilesPath(s, @"C:\app"));
        var custom = AppSettings.FromValues(new Dictionary<string, string> { ["SPEAKER_PROFILES_PATH"] = @"voices\s.json" });
        Assert.Equal(Path.GetFullPath(@"C:\app\voices\s.json"), SpeakerRecognition.ProfilesPath(custom, @"C:\app"));
    }
}

/// <summary>The checks answered locally: a model file names the path it looked for, a setting that is off says which one to
/// set, and bad settings are their own line. No request is made.</summary>
public class LocalChecksTests
{
    private static VoskCommandRecognizer Recognizer(AppSettings s, string appDir) =>
        new(SpeakerRecognition.ResolvePath(s.CommandModel, appDir));

    private static DiagnosticsRunner Create(AppSettings s, string appDir, SpeakerIdentifier? speakers = null,
        Func<bool>? controlPortListening = null, Func<VoskCommandRecognizer?>? commands = null) =>
        new(new LiteLlmClient(new HttpClient(new FakeHandler((_, _) => Task.FromResult(Completion("Bonjour")))), s.LiteLlmBaseUrl, ""),
            s, speakers: speakers, appDirectory: appDir, commands: commands, controlPortListening: controlPortListening);

    [Fact]
    public async Task A_missing_speaker_model_file_names_the_path_looked_for()
    {
        using var dir = new TempDir();
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "",
            ["SPEAKER_MODEL"] = @"models\speaker\absent.onnx", ["SPEAKER_PROFILES_PATH"] = dir.File("s.json"),
        });
        var speakers = SpeakerRecognition.Create(s, dir.Path);
        using var _ = speakers;
        var steps = (await Create(s, dir.Path, speakers).RunAsync([])).Steps;

        var step = Assert.Single(steps, x => x.Id == $"{CheckIds.SpeakerModel} file");
        Assert.False(step.Ok);
        Assert.False(step.Skipped);
        Assert.Contains(System.IO.Path.Combine(dir.Path, @"models\speaker\absent.onnx"), step.Error);
        Assert.DoesNotContain("http", step.Error); // answered locally
    }

    [Fact]
    public async Task A_missing_command_model_folder_says_which_script_fetches_it()
    {
        using var dir = new TempDir();
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "" });
        var steps = (await Create(s, dir.Path, commands: () => Recognizer(s, dir.Path)).RunAsync([])).Steps;

        var step = Assert.Single(steps, x => x.Id == $"{CheckIds.CommandModel} file");
        Assert.False(step.Ok);
        Assert.Contains("download.ps1", step.Error);
    }

    [Fact]
    public async Task A_command_model_folder_with_its_am_subfolder_is_ok()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(System.IO.Path.Combine(dir.Path, @"models\commands\vosk-model-small-fr-0.22\am"));
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "" });
        var steps = (await Create(s, dir.Path, commands: () => Recognizer(s, dir.Path)).RunAsync([])).Steps;

        Assert.True(Assert.Single(steps, x => x.Id == $"{CheckIds.CommandModel} file").Ok);
    }

    [Fact]
    public async Task Bad_settings_are_their_own_line_naming_the_setting()
    {
        using var dir = new TempDir();
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "", ["VOICE_STUDIO_SEED"] = "abc",
        });
        var steps = (await Create(s, dir.Path).RunAsync([])).Steps;

        var step = Assert.Single(steps, x => x.Id == CheckIds.Settings);
        Assert.False(step.Ok);
        Assert.Contains("VOICE_STUDIO_SEED", step.Error);
    }

    [Fact]
    public async Task A_check_whose_setting_is_off_names_the_setting_to_set()
    {
        using var dir = new TempDir();
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "" });
        var steps = (await Create(s, dir.Path).RunAsync([])).Steps;

        Assert.Equal("VOICE_COMMANDS", Assert.Single(steps, x => x.Id == $"{CheckIds.CommandModel} file").SkippedBecause);
        Assert.DoesNotContain(steps, x => x.Id == $"{CheckIds.CommandModel} file" && !x.Skipped);
    }

    [Fact]
    public async Task The_control_port_check_applies_only_when_the_control_point_is_on()
    {
        using var dir = new TempDir();
        var off = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "" });
        var steps = (await Create(off, dir.Path).RunAsync([])).Steps;
        Assert.Equal("CONTROL_MCP_ENABLED", Assert.Single(steps, x => x.Id == CheckIds.ControlPort).SkippedBecause);

        var on = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "", ["CONTROL_MCP_ENABLED"] = "1", ["CONTROL_MCP_TOKEN"] = "t",
        });
        var listening = (await Create(on, dir.Path, controlPortListening: () => false).RunAsync([])).Steps;
        var failed = Assert.Single(listening, x => x.Id == CheckIds.ControlPort);
        Assert.False(failed.Ok);
        Assert.Contains("8765", failed.Error);
    }
}

/// <summary>The run's summary line and the French labels of the « Vérifications » view.</summary>
public class DiagnosticsSummaryTests
{
    private static CheckStep Ok(string id) => new(id, id, true, 10);
    private static CheckStep Bad(string id, string error = "injoignable") => new(id, id, false, 10, error);

    [Fact]
    public void Only_a_voice_failing_still_says_the_app_can_transcribe_and_answer()
    {
        var run = new DiagnosticsRun(DateTimeOffset.Now,
            [Ok(CheckIds.Settings), Ok(CheckIds.GemmaText), Ok(CheckIds.GemmaAudio), Ok(CheckIds.Whisper),
             Bad($"{CheckIds.Voice} 3e46a72a"), new CheckStep(CheckIds.WebSearch, "web search", false, 0, SkippedBecause: "WEB_SEARCH_TOOL")]);

        Assert.Equal(1, run.FailedCount);
        Assert.Equal(1, run.SkippedCount);
        Assert.Equal(4, run.OkCount);
        Assert.True(run.CanTranscribe);
        Assert.True(run.CanAnswer);
        Assert.Equal("4 ok, 1 échoué, 1 non configuré · l'application peut transcrire et répondre", run.Summary);
    }

    [Fact]
    public void A_transcriber_down_says_what_the_app_can_no_longer_do()
    {
        // Gemma answers but the answer model does not: nothing can be answered.
        var noAnswer = new DiagnosticsRun(DateTimeOffset.Now, [Ok(CheckIds.GemmaAudio), Bad(CheckIds.GemmaText)]);
        Assert.Contains("peut transcrire, mais pas répondre", noAnswer.Summary);

        var none = new DiagnosticsRun(DateTimeOffset.Now, [Bad(CheckIds.GemmaText), Bad(CheckIds.GemmaAudio), Bad(CheckIds.Whisper)]);
        Assert.Contains("ni transcrire ni répondre", none.Summary);
    }

    [Fact]
    public void Whisper_is_only_needed_when_it_is_configured()
    {
        // No whisper line at all (WHISPER_URL unset): Gemma transcribing is enough.
        var run = new DiagnosticsRun(DateTimeOffset.Now, [Ok(CheckIds.GemmaText), Ok(CheckIds.GemmaAudio)]);
        Assert.True(run.CanTranscribe);

        // Whisper down while Gemma answers: the checkbox can be unchecked, so transcription still works.
        var whisperDown = new DiagnosticsRun(DateTimeOffset.Now,
            [Ok(CheckIds.GemmaText), Ok(CheckIds.GemmaAudio), Bad(CheckIds.Whisper)]);
        Assert.True(whisperDown.CanTranscribe);
    }

    [Theory]
    [InlineData(CheckIds.Settings, "Réglages")]
    [InlineData(CheckIds.Whisper, "Transcription Whisper")]
    [InlineData(CheckIds.GemmaAudio, "Transcription Gemma")]
    [InlineData(CheckIds.SpeakerModel, "Reconnaissance des voix")]
    [InlineData($"{CheckIds.SpeakerModel} file", "Reconnaissance des voix (fichier)")]
    [InlineData($"{CheckIds.Voice} 3e46a72a", "Voix (Voice Studio) 3e46a72a")]
    public void Each_check_has_a_french_label(string id, string label) => Assert.Equal(label, DiagnosticsLabels.For(id));

    [Fact]
    public void A_step_reads_as_ok_echoue_or_non_configure()
    {
        Assert.Equal("ok", DiagnosticsLabels.Status(Ok(CheckIds.Whisper)));
        Assert.Equal("échoué", DiagnosticsLabels.Status(Bad(CheckIds.Whisper)));
        Assert.Equal("non configuré", DiagnosticsLabels.Status(new CheckStep(CheckIds.WebSearch, "w", false, 0, SkippedBecause: "WEB_SEARCH_TOOL")));
        Assert.Contains("WEB_SEARCH_TOOL", DiagnosticsLabels.SkippedReason(new CheckStep(CheckIds.WebSearch, "w", false, 0, SkippedBecause: "WEB_SEARCH_TOOL")));
    }
}

/// <summary>Reading the log file (the « Journal » view reads it directly, so past runs are visible), which lines read as
/// failures and hiding key values.</summary>
public class AppLogReaderTests
{
    private static string WriteLogFile(params string[] lines)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pavc-log-{Guid.NewGuid():N}.log");
        File.WriteAllText(path, string.Join(Environment.NewLine, lines) + Environment.NewLine);
        return path;
    }


    /// <summary>What « Copier » builds: the newest part of the log as plain text, capped, keys hidden — the text that
    /// leaves the machine when it is pasted into another AI chat.</summary>
    private static string ClipboardText(List<string> lines, int maxBytes, IEnumerable<string> secrets)
    {
        var sb = new System.Text.StringBuilder();
        int used = 0, taken = 0;
        foreach (var line in lines)
        {
            var text = LogRedaction.Redact(line, secrets);
            int size = System.Text.Encoding.UTF8.GetByteCount(text) + 1;
            if (used + size > maxBytes) break;
            sb.Append(text).AppendLine();
            used += size;
            taken++;
        }
        if (taken < lines.Count)
            sb.Insert(0, $"(les {taken} lignes les plus récentes sur {lines.Count} ; journal limité à {maxBytes / 1024} ko)" + "\n");
        return sb.ToString();
    }

    [Fact]
    public void Copied_log_keeps_the_newest_lines_and_says_what_was_left_out()
    {
        // Newest first, as the view shows them: the cap keeps the part that matters when debugging.
        var lines = Enumerable.Range(1, 50).Select(i => $"13:2{i % 6}:0{i % 10}.000 request {i} ok").ToList();
        var text = ClipboardText(lines, 400, []);
        Assert.StartsWith("(les ", text);
        Assert.Contains("lignes les plus récentes sur 50 ; journal limité à 0 ko)", text);
        Assert.Contains("request 1 ok", text);
        Assert.DoesNotContain("request 50 ok", text);
    }

    [Fact]
    public void Copied_log_hides_key_values_and_stays_under_its_cap()
    {
        var lines = Enumerable.Range(1, 400).Select(i => $"13:25:17.440 warm-up: voice ok LITELLM_API_KEY=sk-secret-value-123 #{i}").ToList();
        var text = ClipboardText(lines, 4096, ["sk-secret-value-123"]);
        Assert.DoesNotContain("sk-secret", text);
        Assert.Contains("LITELLM_API_KEY=…", text);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(text) <= 4096 + 200);
    }
    [Fact]
    public void The_tail_comes_back_newest_first()
    {
        var path = WriteLogFile("un", "deux", "trois", "quatre");
        try { Assert.Equal(["quatre", "trois"], AppLogReader.Tail(path, 2)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Asking_for_more_lines_than_exist_gives_all_of_them()
    {
        var path = WriteLogFile("un", "deux");
        try
        {
            Assert.Equal(["deux", "un"], AppLogReader.Tail(path, 500));
            Assert.Equal(2, AppLogReader.CountLines(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_missing_or_locked_file_has_no_lines()
    {
        var missing = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pavc-absent-{Guid.NewGuid():N}.log");
        Assert.Empty(AppLogReader.Tail(missing, 10));
        Assert.Equal(0, AppLogReader.CountLines(missing));
        Assert.Equal("", AppLogReader.ReadAll(missing));

        // The app may be writing right now: reading shares the file instead of failing.
        var path = WriteLogFile("pendant");
        try
        {
            using var held = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            Assert.Equal(["pendant"], AppLogReader.Tail(path, 10));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    // Real lines the app writes when something fails.
    [InlineData("13:25:17.443 warm-up: speaker model failed (modèle introuvable) in 8 ms")]
    [InlineData("09:02:11.004 [Voice Studio] send failed: impossible de se connecter")]
    [InlineData("09:02:12.500 Whisper: HTTP 503 depuis http://localaitools:8000")]
    [InlineData("09:02:13.100 request to http://litellm:4000 failed with HTTP 401")]
    [InlineData("09:02:14.000 System.NullReferenceException: Object reference not set…")]
    [InlineData("09:02:15.000 erreur de lecture du fichier de profils")]
    // Innocent lines that must stay the normal colour.
    [InlineData("13:25:17.440 warm-up: whisper whisper ok in 882 ms")]
    [InlineData("09:02:01.000 commands: model ready in 1200 ms (3 trained)")]
    [InlineData("09:02:02.000 [Voice Studio] synthétisé « Bonjour » en 340 ms")]
    [InlineData("09:02:03.000 ---- start ----")]
    public void Failure_lines_are_the_app_s_own_conventions(string line) =>
        Assert.Equal(line.Contains("failed (") || line.Contains("send failed") || line.Contains("Whisper:")
            || line.Contains("Voice Studio] send") || line.Contains("HTTP 4") || line.Contains("HTTP 5")
            || line.Contains("modèle introuvable") || line.Contains("Exception") || line.Contains("erreur"),
            LogFailureLines.IsFailure(line));

    [Fact]
    public void A_key_value_never_shows_nor_is_copied()
    {
        var s = Configuration.AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "",
            ["LITELLM_API_KEY"] = "sk-abc123456789", ["CONTROL_MCP_TOKEN"] = "tok-98765",
        });
        var line = "09:02:12.500 request with LITELLM_API_KEY=sk-abc123456789 to http://litellm:4000 failed with HTTP 401 (token tok-98765)";
        var red = LogRedaction.Redact(line, LogRedaction.SecretValues(s));

        Assert.DoesNotContain("sk-abc123456789", red);
        Assert.DoesNotContain("tok-98765", red);
        Assert.Contains("failed with HTTP 401", red); // the rest of the line is kept for debugging
    }

    [Fact]
    public void A_key_written_in_the_log_is_masked_even_when_its_value_is_not_known()
    {
        var red = LogRedaction.Redact("09:02 WHISPER_API_KEY=opq-55667788 Whisper: HTTP 401", []);
        Assert.DoesNotContain("opq-55667788", red);
        Assert.Contains("WHISPER_API_KEY=…", red); // the name stays, its value does not
    }

    [Fact]
    public void Every_check_has_a_description()
    {
        var ids = typeof(CheckIds).GetFields().Select(f => (string)f.GetValue(null)!)
            .Concat([CheckIds.SpeakerModel + " file", CheckIds.CommandModel + " file", CheckIds.Voice + " b55cfbdd"]);
        Assert.DoesNotContain(ids, id => DiagnosticsLabels.Help(id).Length < 20);
    }
}
