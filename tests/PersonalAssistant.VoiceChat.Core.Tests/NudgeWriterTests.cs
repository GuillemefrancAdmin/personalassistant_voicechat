using System.Net;
using System.Text;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Nudges;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class NudgeWriterTests
{
    private static AppSettings Settings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["CONTINUE_REASONING_EFFORT"] = "none" };
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    private static HttpResponseMessage Reply(string text, bool withMemories)
    {
        var r = Completion(text);
        if (withMemories)
        {
            r.Headers.TryAddWithoutValidation(MemoryHeaders.Memories, MemorySourcesTests.Encode(("M1", "Le projet de l'utilisateur: une imprimante 3D"), ("M2", "Il aime la CNC")));
            r.Headers.TryAddWithoutValidation(MemoryHeaders.Count, "2");
        }
        return r;
    }

    private static (NudgeWriter Writer, FakeHandler Handler) Writer(Func<FakeRequest, CancellationToken, Task<HttpResponseMessage>> respond,
        AppSettings? settings = null, TimeSpan? timeout = null)
    {
        var h = new FakeHandler(respond);
        var s = settings ?? Settings();
        return (new NudgeWriter(new LiteLlmClient(new HttpClient(h), s.LiteLlmBaseUrl, ""), s, timeout, new Random(1)), h);
    }

    private static Task<HttpResponseMessage> Say(string text, bool memories = true) => Task.FromResult(Reply(text, memories));

    // ---- a relance from memory

    [Fact]
    public async Task A_relance_is_built_from_the_memory_and_asks_for_the_profile_and_stores_nothing()
    {
        var (w, h) = Writer((_, _) => Say("Alors, ta nouvelle imprimante 3D, elle tourne bien ?"));
        var n = await w.WriteAsync(["Une autre relance ?"], null, default);
        Assert.Equal(new NudgeText("Alors, ta nouvelle imprimante 3D, elle tourne bien ?", FromMemory: true), n);

        var request = h.Requests.Single();
        Assert.Equal("1", request.Header(MemoryHeaders.Readonly)); // nothing stored
        Assert.Equal("1", request.Header(MemoryHeaders.Profile));
        Assert.False(string.IsNullOrEmpty(request.Header(MemoryHeaders.Query)));
        Assert.Equal("big", request.Model); // the relay model: the one the memory proxy serves
        Assert.Equal("none", request.Json["reasoning_effort"]!.GetValue<string>());
        Assert.False(request.IsStream);
        Assert.True(request.Json["temperature"]!.GetValue<double>() > 0.5, "varied, not deterministic");
        Assert.Contains("You are Georges", request.System);
        Assert.Contains("Do not repeat or rephrase these earlier sentences: \"Une autre relance ?\"", request.System);
        Assert.Contains(DefaultPrompts.AddressTu, request.System);
        Assert.Null(request.Header(MemoryHeaders.Speaker)); // the guest names nobody
    }

    [Fact]
    public async Task A_relance_reads_the_active_persons_own_memory()
    {
        var (w, h) = Writer((_, _) => Say("Alors, tes études à Laval ?"));
        var person = Persona.Guest(Settings()) with { Name = "Maxime", Id = "c16df717" };
        await w.WriteAsync([], null, default, person);
        Assert.Equal("c16df717", h.Requests.Single().Header(MemoryHeaders.Speaker));
    }

    [Fact]
    public async Task The_prompt_follows_the_name_vous_and_a_custom_text()
    {
        var (w, h) = Writer((_, _) => Say("Et votre projet ?"), Settings(v =>
        {
            v["ASSISTANT_NAME"] = "Albert"; v["ASSISTANT_TUTOIEMENT"] = "false"; v["NUDGE_PROMPT"] = "Tu es {nom}. Une phrase.";
        }));
        await w.WriteAsync([], null, default);
        var system = h.Requests.Single().System!;
        Assert.StartsWith("Tu es Albert. Une phrase.", system);
        Assert.Contains(DefaultPrompts.AddressVous, system);
        Assert.DoesNotContain("Do not repeat", system); // no earlier relance to avoid
    }

    // ---- the general invitation instead

    [Fact]
    public async Task Without_memory_a_general_invitation_is_said_even_if_the_model_wrote_something()
    {
        var (w, _) = Writer((_, _) => Say("Alors, ton chat va bien ?", memories: false));
        var n = await w.WriteAsync([], null, default);
        Assert.False(n.FromMemory);
        Assert.Contains(n.Text, DefaultPrompts.NudgeFallback.Split('|').Select(p => p.Trim()));
    }

    [Theory]
    [InlineData("NONE")]
    [InlineData("none.")]
    [InlineData("")]
    [InlineData("Ok")]
    [InlineData("D'après mes notes, tu aimes la CNC, non ?")]
    [InlineData("Je me souviens de ta mémoire, dis-moi.")]
    [InlineData("Alors, dis-moi un peu comment avance ton très grand projet de construction de la nouvelle imprimante 3D de la maison ?")]
    public async Task An_unusable_model_text_gives_the_general_invitation(string text)
    {
        var (w, _) = Writer((_, _) => Say(text));
        var n = await w.WriteAsync([], null, default);
        Assert.False(n.FromMemory);
        Assert.Contains(n.Text, DefaultPrompts.NudgeFallback.Split('|').Select(p => p.Trim()));
    }

    [Fact]
    public async Task The_same_relance_as_a_recent_one_gives_the_general_invitation()
    {
        var (w, _) = Writer((_, _) => Say("Alors, ton imprimante 3D, ça avance ?"));
        var n = await w.WriteAsync(["alors ton imprimante 3d ça avance"], null, default);
        Assert.False(n.FromMemory);
    }

    [Fact]
    public async Task A_model_error_gives_the_general_invitation_and_never_throws()
    {
        var (w, _) = Writer((_, _) => Task.FromResult(PlainText(HttpStatusCode.InternalServerError, "boom")));
        var n = await w.WriteAsync([], null, default);
        Assert.False(n.FromMemory);
        Assert.False(string.IsNullOrWhiteSpace(n.Text));
    }

    [Fact]
    public async Task A_slow_model_is_given_up_on_after_the_timeout()
    {
        var (w, _) = Writer(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return Reply("x", true); }, timeout: TimeSpan.FromMilliseconds(80));
        var started = DateTime.UtcNow;
        var n = await w.WriteAsync([], null, default);
        Assert.False(n.FromMemory);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_cancellation_by_the_caller_is_not_swallowed()
    {
        using var cts = new CancellationTokenSource();
        var (w, _) = Writer(async (_, ct) => { cts.Cancel(); await Task.Delay(Timeout.Infinite, ct); return Reply("x", true); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => w.WriteAsync([], null, cts.Token));
    }

    [Fact]
    public async Task Without_a_relay_model_the_fast_model_is_asked_without_reasoning_effort()
    {
        var (w, h) = Writer((_, _) => Say("Alors, ton projet ?"), Settings(v => v["CONTINUE_MODEL"] = ""));
        await w.WriteAsync([], null, default);
        var request = h.Requests.Single();
        Assert.Equal("gemma", request.Model);
        Assert.Null(request.Json["reasoning_effort"]);
    }

    [Fact]
    public void The_default_timeout_is_eight_seconds() => Assert.Equal(TimeSpan.FromSeconds(8), NudgeWriter.DefaultTimeout);

    // ---- cleaning

    [Theory]
    [InlineData("Alors, ton projet avance ?", "Alors, ton projet avance ?")]
    [InlineData("« Alors, ton projet avance ? »", "Alors, ton projet avance ?")]
    [InlineData("\"Alors, ton projet avance ?\"", "Alors, ton projet avance ?")]
    [InlineData("**Alors,** ton projet avance ? Dis-moi tout.", "Alors, ton projet avance ?")]
    [InlineData("[sigh] Alors, ton projet avance ?", "Alors, ton projet avance ?")]
    [InlineData("Alors, ton projet avance ? [M1]", "Alors, ton projet avance ?")]
    public void The_first_sentence_is_kept_without_markdown_tags_or_quotes(string raw, string expected) =>
        Assert.Equal(expected, NudgePhrases.Clean(raw, []));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("NONE")]
    [InlineData("Non.")]
    public void Nothing_usable_gives_null(string? raw) => Assert.Null(NudgePhrases.Clean(raw, []));

    // ---- general invitations

    [Fact]
    public void General_invitations_never_repeat_the_last_one()
    {
        var s = Settings();
        var all = DefaultPrompts.NudgeFallback.Split('|').Select(p => p.Trim()).ToList();
        foreach (var last in all)
            for (var seed = 0; seed < 30; seed++)
            {
                var pick = NudgePhrases.Fallback(s, last, new Random(seed));
                Assert.Contains(pick, all);
                Assert.NotEqual(last, pick);
            }
    }

    [Fact]
    public void General_invitations_use_vous_when_tutoiement_is_off_unless_the_text_was_edited()
    {
        var vous = DefaultPrompts.NudgeFallbackVous.Split('|').Select(p => p.Trim()).ToList();
        for (var seed = 0; seed < 20; seed++)
            Assert.Contains(NudgePhrases.Fallback(Settings(v => v["ASSISTANT_TUTOIEMENT"] = "false"), null, new Random(seed)), vous);

        var own = Settings(v => { v["ASSISTANT_TUTOIEMENT"] = "false"; v["NUDGE_FALLBACK_TEXT"] = "Coucou ! | Hé ho !"; });
        for (var seed = 0; seed < 20; seed++)
            Assert.Contains(NudgePhrases.Fallback(own, null, new Random(seed)), new[] { "Coucou !", "Hé ho !" });
    }

    [Fact]
    public void An_empty_fallback_text_gives_the_original_phrases_and_one_phrase_is_said_every_time()
    {
        var empty = Settings(v => v["NUDGE_FALLBACK_TEXT"] = " | ");
        Assert.Contains(NudgePhrases.Fallback(empty, null, new Random(3)), DefaultPrompts.NudgeFallback.Split('|').Select(p => p.Trim()));
        var single = Settings(v => v["NUDGE_FALLBACK_TEXT"] = "Salut !");
        Assert.Equal("Salut !", NudgePhrases.Fallback(single, "Salut !", new Random(1)));
    }

    // ---- settings

    [Fact]
    public void The_nudge_settings_have_the_spec_defaults_and_are_checked()
    {
        var d = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal((60, 3, 10, 2), (d.NudgeStartupSeconds, d.NudgeStartupCount, d.NudgeSilenceMinutes, d.NudgeSilenceCount));
        Assert.Equal(DefaultPrompts.Nudge, d.NudgePrompt);
        Assert.Equal(DefaultPrompts.NudgeFallback, d.NudgeFallbackText);
        Assert.Empty(d.Errors);

        var set = AppSettings.FromValues(new Dictionary<string, string>
            { ["NUDGE_STARTUP_SECONDS"] = "30", ["NUDGE_STARTUP_COUNT"] = "0", ["NUDGE_SILENCE_MINUTES"] = "5", ["NUDGE_SILENCE_COUNT"] = "4" });
        Assert.Equal((30, 0, 5, 4), (set.NudgeStartupSeconds, set.NudgeStartupCount, set.NudgeSilenceMinutes, set.NudgeSilenceCount));

        foreach (var (key, bad) in new[] { ("NUDGE_STARTUP_SECONDS", "2"), ("NUDGE_STARTUP_COUNT", "-1"), ("NUDGE_SILENCE_MINUTES", "0"), ("NUDGE_SILENCE_COUNT", "x") })
        {
            var s = AppSettings.FromValues(new Dictionary<string, string> { [key] = bad });
            Assert.Contains(s.Errors, e => e.StartsWith(key));
        }
    }

    [Fact]
    public void The_nudge_settings_are_in_the_assistant_view_not_in_the_server_view()
    {
        foreach (var key in new[] { "NUDGE_STARTUP_SECONDS", "NUDGE_STARTUP_COUNT", "NUDGE_SILENCE_MINUTES", "NUDGE_SILENCE_COUNT", "NUDGE_PROMPT", "NUDGE_FALLBACK_TEXT" })
        {
            var info = SettingsCatalog.Find(key);
            Assert.NotNull(info);
            Assert.Equal(SettingsCatalog.AssistantNudges, info!.Group);
            Assert.True(SettingsCatalog.IsAssistantGroup(info.Group));
            Assert.True(info.Help.Length >= 20);
        }
    }

    [Fact]
    public async Task The_completion_carries_the_memories_the_proxy_gave()
    {
        var (w, _) = Writer((_, _) => Say("Alors, ton projet avance ?"));
        var client = new LiteLlmClient(new HttpClient(new FakeHandler((_, _) => Say("x"))), "http://x/v1", "");
        var withMemories = await client.CompleteAsync(ChatPayloads.Text("gemma", "s", "q", stream: false), default);
        Assert.Equal(2, withMemories.Memories!.Count);
        var without = await new LiteLlmClient(new HttpClient(new FakeHandler((_, _) => Say("x", memories: false))), "http://x/v1", "")
            .CompleteAsync(ChatPayloads.Text("gemma", "s", "q", stream: false), default);
        Assert.Null(without.Memories);
        Assert.NotNull(w);
    }
}
