using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class TextNormalizerTests
{
    [Fact]
    public void Newlines_become_spaces()
    {
        Assert.Equal("a  b c", TextNormalizer.OneLine("a\r\nb\nc"));
    }

    [Fact]
    public void Typographic_characters_become_plain()
    {
        Assert.Equal("Assure-toi 10 000 km", TextNormalizer.OneLine("Assure‑toi 10 000 km"));
    }
}

public class SoundTagsTests
{
    [Fact]
    public void Known_tag_lowercased_and_trimmed()
    {
        Assert.Equal("[surprise-oh] Eh oui", SoundTags.NormalizeForSynthesis("[ Surprise-oh ] Eh oui"));
    }

    [Fact]
    public void Unknown_bracket_removed()
    {
        Assert.Equal("[sigh] Bon.  Allons-y.", SoundTags.NormalizeForSynthesis("[Sigh] Bon. [music] Allons-y."));
    }

    [Fact]
    public void Long_brackets_are_kept()
    {
        var text = "[" + new string('a', 31) + "]";
        Assert.Equal(text, SoundTags.NormalizeForSynthesis(text));
    }

    [Fact]
    public void Display_strips_tags_and_preceding_space()
    {
        Assert.Equal("C'est drôle ! Voilà.", SoundTags.StripForDisplay("C'est drôle ! [laughter] Voilà."));
        Assert.Equal("Je suis désolé.", SoundTags.StripForDisplay("[Sigh] Je suis désolé."));
        Assert.Equal("Bon.", SoundTags.StripForDisplay("Bon. [dissatisfaction-hnn]"));
    }
}

public class RelayCutterTests
{
    private static string Words(int n) => string.Join(' ', Enumerable.Range(1, n).Select(i => "mot" + i));

    [Fact]
    public void No_cut_under_the_limit()
    {
        var after = Words(10) + ". Encore ";
        Assert.Null(RelayCutter.FindCut(Words(10), after, 25));
    }

    [Fact]
    public void Cut_at_first_sentence_end_past_the_limit()
    {
        var before = Words(27);
        var after = before + ". Suite du texte";
        var cut = RelayCutter.FindCut(before, after, 25);
        Assert.Equal(before.Length + 1, cut);
    }

    [Fact]
    public void No_cut_when_sentence_end_is_not_followed_by_whitespace()
    {
        var before = Words(27);
        Assert.Null(RelayCutter.FindCut(before, before + ".", 25));
    }

    [Fact]
    public void Earlier_sentence_ends_are_ignored()
    {
        // A sentence end before the latest delta does not count, even past the limit.
        var before = Words(27) + ". plus";
        var after = before + " encore";
        Assert.Null(RelayCutter.FindCut(before, after, 25));
    }
}

public class ContinuationFilterTests
{
    [Fact]
    public void A_Chinese_word_in_the_French_continuation_is_removed_and_reported()
    {
        // Seen 2026-12-06 with Qwen4 Compact on the relay route.
        var f = new ContinuationFilter();
        Assert.Equal(" Qu'est-ce que tu veux ?", Run(f, "Qu'est-ce que tu veux探讨 ?"));
        Assert.Equal("探讨", f.ForeignDropped);
        // split across deltas, between two words, and Japanese or Korean too
        var g = new ContinuationFilter();
        Assert.Equal(" On peut en parler ensemble.", Run(g, "On peut en 讨", "论 parler ensemble", "。", "."));
        Assert.Equal("讨论。", g.ForeignDropped);
        Assert.Equal("Il fait beau.", ForeignScript.Strip("Il fait ありがとう beau.", out var jp));
        Assert.Equal("ありがとう", jp);
        Assert.Equal("Bonjour.", ForeignScript.Strip("Bonjour안녕.", out _));
        // French, accents, guillemets and emoji stay
        Assert.Equal("« Ça va très bien » — merci ! 🙂", ForeignScript.Strip("« Ça va très bien » — merci ! 🙂", out var none));
        Assert.Equal("", none);
        Assert.Equal("", new ContinuationFilter().ForeignDropped);
    }

    [Fact]
    public void An_echoed_reaction_at_the_start_is_dropped()
    {
        var f = new ContinuationFilter(alreadySaid: "Super ! ");
        Assert.Equal(" Ça, c'est très technique.", Run(f, "Ah, super ! ", "Ça, c'est très technique."));
        Assert.Equal(" C'est vraiment fascinant.", Run(new ContinuationFilter(alreadySaid: "Eh oui !"), "Oh oui ! C'est vraiment fascinant."));
        // streamed one character at a time
        Assert.Equal(" Tu aimes ça ?", Run(new ContinuationFilter(alreadySaid: "Super !"), [.. "Ah, super ! Tu aimes ça ?".Select(c => c.ToString())]));
    }

    [Fact]
    public void A_start_with_new_content_or_a_long_sentence_is_kept()
    {
        // New content is kept; only the leading « Ah, » goes.
        Assert.Equal(" La mécanique ! C'est passionnant.", Run(new ContinuationFilter(alreadySaid: "Super !"), "Ah, la mécanique ! C'est passionnant."));
        Assert.Equal(" Super, on va pouvoir en parler longtemps ensemble ! Oui.", // long: kept, only its « Ah, » goes
            Run(new ContinuationFilter(alreadySaid: "Super !"), "Ah, super, on va pouvoir en parler longtemps ensemble ! Oui."));
        Assert.Equal(" Oui. C'est ça.", Run(new ContinuationFilter(alreadySaid: "Super !"), "Oui. C'est ça.")); // not an exclamation
        Assert.Equal(" Oui ! Bien sûr.", Run(new ContinuationFilter(), "Oui ! Bien sûr.")); // nothing said before: no echo check
    }

    [Fact]
    public void A_leading_ah_or_oh_is_dropped_and_the_sentence_kept()
    {
        var said = "Ah, ces techniques modernes sont vraiment super puissantes.";
        Assert.Equal(" La CNC et l'impression 3D, c'est un duo vraiment puissant.",
            Run(new ContinuationFilter(alreadySaid: said), "Ah, la CNC et l'impression 3D, c'est un duo vraiment puissant."));
        Assert.Equal(" Et puis c'est très précis.", Run(new ContinuationFilter(alreadySaid: said), "Oh, ", "et puis c'est très précis."));
        Assert.Equal(" Alors, on commence par le cadre.", Run(new ContinuationFilter(alreadySaid: said), "Alors, on commence par le cadre."));
        // The opening did not react: « Ah, » stays (a search result arriving after « je lance la recherche »).
        Assert.Equal(" Ah, j'ai trouvé.", Run(new ContinuationFilter(alreadySaid: "D'accord, je lance la recherche."), "Ah, j'ai trouvé."));
        Assert.Equal(" Ah, la mécanique, c'est vaste.", Run(new ContinuationFilter(alreadySaid: "La mécanique est un beau domaine."), "Ah, la mécanique, c'est vaste."));
    }

    [Fact]
    public void An_echo_cut_by_the_end_of_the_stream_is_decided_at_the_flush()
    {
        var f = new ContinuationFilter(alreadySaid: "Super !");
        Assert.Equal("", f.Push("Ah, super"));
        Assert.Equal(" Super", f.Flush()); // no end mark came: kept, without its « Ah, »
        var g = new ContinuationFilter(alreadySaid: "Super !");
        Assert.Equal("", g.Push("Ah, super !"));
        Assert.Equal("", g.Flush()); // only an echo: nothing left
    }

    [Fact]
    public void The_prompts_ask_for_openings_that_say_something_and_no_second_reaction()
    {
        Assert.Contains("never a bare exclamation", PersonalAssistant.VoiceChat.Core.Configuration.DefaultPrompts.Opener);
        Assert.Contains("only agrees or confirms", PersonalAssistant.VoiceChat.Core.Configuration.DefaultPrompts.Opener);
        Assert.Contains("do not react again", PersonalAssistant.VoiceChat.Core.Configuration.DefaultPrompts.Continue);
    }

    [Fact]
    public void A_sentence_restating_the_opening_is_dropped_wherever_it_comes()
    {
        // Seen 2026-11-30 with the serial relay (Qualité): the continuation said the opening again in other words.
        Assert.Equal("", Run(new ContinuationFilter(alreadySaid: "Je m'appelle Georges, pour que tu saches. "), "Je m'appelle Georges."));
        Assert.Equal(" [sigh] Je crois qu'il y a un petit malentendu.",
            Run(new ContinuationFilter(alreadySaid: "Je suis là pour t'aider avec toutes tes questions. "),
                "[sigh] Je crois qu'il y", " a un petit malentendu.", " Je suis là pour répondre", " à tes questions."));
        // In the middle: the sentences around it stay, with one space between them.
        Assert.Equal(" Ils le font quand ils sont contents. Ou pour se calmer.",
            Run(new ContinuationFilter(alreadySaid: "Les chats ronronnent pour plusieurs raisons."),
                "Ils le font quand ils sont contents. Les chats ronronnent pour diverses raisons. Ou pour se calmer."));
        // Streamed one character at a time.
        Assert.Equal(" C'est un nom que j'aime bien.",
            Run(new ContinuationFilter(alreadySaid: "Je m'appelle Georges."), [.. "Je m'appelle bien Georges. C'est un nom que j'aime bien.".Select(c => c.ToString())]));
    }

    [Fact]
    public void A_sentence_with_new_content_or_too_short_is_kept()
    {
        var said = "Les chats ronronnent pour plusieurs raisons.";
        Assert.Equal(" Les chats ronronnent surtout quand ils sont contents.",
            Run(new ContinuationFilter(alreadySaid: said), "Les chats ronronnent surtout quand ils sont contents."));
        Assert.Equal(" Les chats ? Oui.", Run(new ContinuationFilter(alreadySaid: said), "Les chats ? Oui.")); // under three words each
        Assert.Equal(" Elle fait 3.5 kilos.", Run(new ContinuationFilter(alreadySaid: said), "Elle fait 3.5 kilos.")); // no sentence end inside a number
        // Nothing said before: no check, and nothing is held back.
        var f = new ContinuationFilter();
        Assert.Equal(" Les chats ronronnent.", f.Push("Les chats ronronnent."));
    }

    private static string Run(ContinuationFilter f, params string[] deltas) =>
        string.Concat(deltas.Select(f.Push)) + f.Flush();

    [Fact]
    public void A_repeated_acknowledgement_is_removed_even_split_across_tokens()
    {
        var f = new ContinuationFilter(leadingSpace: false, alreadySaid: "D'accord, je lance la recherche. ");
        Assert.Equal("Ah, j'ai trouvé les films.", Run(f, "D'acc", "ord, je lance", " la recherche.", " Ah, j'ai trouvé", " les films."));
        Assert.True(f.Continued);
    }

    [Fact]
    public void A_repeat_with_other_case_and_punctuation_is_removed()
    {
        var f = new ContinuationFilter(alreadySaid: "Avalon, voyons ça.");
        Assert.Equal(" Je ne connais pas ce produit.", Run(f, "avalon voyons ça ! ", "Je ne connais pas ce produit."));
    }

    [Fact]
    public void A_partial_match_is_kept()
    {
        var f = new ContinuationFilter(alreadySaid: "D'accord, je lance la recherche.");
        Assert.Equal(" D'accord, voici ce que j'ai trouvé.", Run(f, "D'accord, ", "voici ce que j'ai trouvé."));
        var g = new ContinuationFilter(alreadySaid: "Les avions, bonne question.");
        Assert.Equal(" Les avionneurs le savent bien.", Run(g, "Les avion", "neurs le savent bien."));
    }

    [Fact]
    public void Text_without_a_repeat_is_untouched_and_a_short_end_is_flushed()
    {
        var f = new ContinuationFilter(alreadySaid: "Les avions, bonne question.");
        Assert.Equal(" Ils volent grâce à la portance.", Run(f, "Ils volent ", "grâce à la portance."));
        var g = new ContinuationFilter(alreadySaid: "Les avions, bonne question.");
        Assert.Equal(" Les avions", Run(g, "Les avions")); // the stream ended mid-prefix: kept
        var h = new ContinuationFilter(alreadySaid: "Les avions, bonne question.");
        Assert.Equal("", Run(h, "Les avions, bonne question.[FIN]"));
        Assert.False(h.Continued);
    }

    [Fact]
    public void A_lone_leading_punctuation_is_dropped()
    {
        // Seen 2026-11-28 with Gemma 4 26B continuing serially: « Le téléphone, bonne question. . C'est… ».
        var f = new ContinuationFilter(alreadySaid: "Le téléphone, bonne question.");
        Assert.Equal(" C'est Alexander Graham Bell.", Run(f, ".", " C'est Alexander", " Graham Bell."));
        var g = new ContinuationFilter(alreadySaid: "Mars, eh !");
        Assert.Equal(" Deux lunes.", Run(g, " . ", "Deux lunes."));
        var h = new ContinuationFilter(alreadySaid: "Bonne question.");
        Assert.Equal(" « Bell », dit-on.", Run(h, "« Bell », dit-on."));
        var only = new ContinuationFilter(alreadySaid: "Bonne question.");
        Assert.Equal("", Run(only, "."));
        Assert.False(only.Continued);
    }

    [Fact]
    public void Marker_split_across_deltas_and_markdown_removed()
    {
        var f = new ContinuationFilter();
        var output = f.Push("**Elles** ont huit pattes.[FI") + f.Push("N]") + f.Flush();
        Assert.Equal(" Elles ont huit pattes.", output);
        Assert.True(f.Continued);
    }

    [Fact]
    public void Leading_whitespace_replaced_by_single_space()
    {
        var f = new ContinuationFilter();
        Assert.Equal("", f.Push("  "));
        Assert.Equal(" Oui", f.Push("\nOui"));
        Assert.Equal(" !", f.Push(" !"));
    }

    [Fact]
    public void Partial_marker_prefix_that_is_not_a_marker_is_released()
    {
        var f = new ContinuationFilter();
        Assert.Equal(" Voir ", f.Push("Voir ["));
        Assert.Equal("[note", f.Push("note"));
    }

    [Fact]
    public void Tail_flushed_at_end()
    {
        var f = new ContinuationFilter();
        Assert.Equal(" Fin ", f.Push("Fin ["));
        Assert.Equal("", f.Flush()); // "[" alone is a marker prefix: dropped
        var g = new ContinuationFilter();
        Assert.Equal(" a ", g.Push("a [F"));
        Assert.Equal("", g.Flush());
    }

    [Fact]
    public void Nothing_emitted_means_not_continued()
    {
        var f = new ContinuationFilter();
        f.Push("[FIN]");
        f.Flush();
        Assert.False(f.Continued);
    }
}

public class ThinkFilterTests
{
    private static string Run(ContinuationFilter f, params string[] deltas) =>
        string.Concat(deltas.Select(f.Push)) + f.Flush();

    [Fact]
    public void A_closed_reasoning_block_is_never_said()
    {
        var f = new ContinuationFilter();
        Assert.Equal(" C'est le mont Logan.", Run(f, "<think>The user asks", " about Canada.</think>", "C'est le mont Logan."));
        Assert.True(f.ThinkingChars > 0);
    }

    [Fact]
    public void Tags_split_across_deltas_are_found()
    {
        Assert.Equal(" Huit pattes.", Run(new ContinuationFilter(), "<th", "ink>hmm", " ok</thi", "nk>Huit pattes."));
    }

    [Fact]
    public void An_unclosed_block_keeps_only_its_final_answer()
    {
        var f = new ContinuationFilter();
        var text = Run(f, "<think>: The user is asking for the highest mountain. ",
            "Draft: \"C'est le mont Logan.\" Check the rules. Final content: ", "La plus haute montagne du Canada est le mont Logan.");
        Assert.Equal(" La plus haute montagne du Canada est le mont Logan.", text);
    }

    [Fact]
    public void An_unclosed_block_without_a_final_answer_says_nothing()
    {
        var f = new ContinuationFilter();
        Assert.Equal("", Run(f, "<think>I should think about", " this for a long time"));
        Assert.False(f.Continued);
    }

    [Fact]
    public void Text_without_tags_and_a_lone_angle_bracket_pass_through()
    {
        Assert.Equal(" 3 < 5 et 7 > 2.", Run(new ContinuationFilter(), "3 <", " 5 et 7 > 2."));
    }
}

public class SseLineParserTests
{
    [Fact]
    public void Delta_line()
    {
        var c = SseLineParser.Parse("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Bonjour\"}}]}");
        Assert.Equal("Bonjour", c!.Value.Delta);
        Assert.False(c.Value.IsDone);
        Assert.Null(c.Value.Usage);
    }

    [Fact]
    public void Usage_line_without_choices()
    {
        var c = SseLineParser.Parse("data: {\"choices\":[],\"usage\":{\"prompt_tokens\":120,\"completion_tokens\":7,\"total_tokens\":127}}");
        Assert.Null(c!.Value.Delta);
        Assert.Equal(new TokenUsage(120, 7), c.Value.Usage);
    }

    [Fact]
    public void Done_line()
    {
        Assert.True(SseLineParser.Parse("data: [DONE]")!.Value.IsDone);
    }

    [Theory]
    [InlineData("")]
    [InlineData(": keep-alive")]
    [InlineData("event: x")]
    [InlineData("data: ")]
    [InlineData("data: {not json")]
    [InlineData("data: [1,2]")]
    public void Lines_without_content_are_ignored(string line)
    {
        Assert.Null(SseLineParser.Parse(line));
    }

    [Fact]
    public void Role_only_delta_has_no_content()
    {
        var c = SseLineParser.Parse("data: {\"choices\":[{\"delta\":{\"role\":\"assistant\"}}]}");
        Assert.Null(c!.Value.Delta);
    }
}
