using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class NotebookTextTests
{
    [Theory]
    [InlineData("NON", NotebookDecisionKind.None, -1, "")]
    [InlineData("Non.", NotebookDecisionKind.None, -1, "")]
    [InlineData("", NotebookDecisionKind.None, -1, "")]
    [InlineData("CARNET 1 : Que dit le carnet sur les risques ?", NotebookDecisionKind.Pick, 0, "Que dit le carnet sur les risques ?")]
    [InlineData("carnet 2: « Et les coûts ? »", NotebookDecisionKind.Pick, 1, "Et les coûts ?")]
    [InlineData("CARNET 2", NotebookDecisionKind.Pick, 1, "")]
    [InlineData("\"CARNET 1 - Quels risques ?\"\nautre ligne", NotebookDecisionKind.Pick, 0, "Quels risques ?")]
    [InlineData("CARNET ?", NotebookDecisionKind.Which, -1, "")]
    [InlineData("CARNET INCONNU", NotebookDecisionKind.Unknown, -1, "")]
    [InlineData("CARNET 7 : hors liste", NotebookDecisionKind.None, -1, "")]
    [InlineData("CARNET 0 : zéro", NotebookDecisionKind.None, -1, "")]
    [InlineData("Carnetier célèbre", NotebookDecisionKind.None, -1, "")]
    [InlineData("Je pense que CARNET 1", NotebookDecisionKind.None, -1, "")]
    public void Decision_line(string line, NotebookDecisionKind kind, int index, string question)
    {
        var d = NotebookReplies.Parse(line, count: 2);
        Assert.Equal(kind, d.Kind);
        Assert.Equal(index, d.Index);
        Assert.Equal(question, d.Question);
    }

    [Fact]
    public void Numbered_and_spoken_titles()
    {
        Assert.Equal("1. A\n2. B", NotebookReplies.Numbered([new("x", "A"), new("y", "B")]));
        Assert.Equal("« A »", NotebookReplies.Spoken(["A"]));
        Assert.Equal("« A », « B » et « C »", NotebookReplies.Spoken(["A", "B", "C"]));
    }

    [Theory]
    [InlineData("Les risques sont identifiés tôt [1, 2]. **Ensuite** on les évalue [3].", "Les risques sont identifiés tôt. Ensuite on les évalue.")]
    [InlineData("Voir [3-5] et [1, 3-5] puis 【1】 et ¹².", "Voir et puis et.")]
    [InlineData("## Titre\n- point *un*\n1. point deux", "Titre\npoint un\npoint deux")]
    [InlineData("Lire [la norme](https://iso.org/x) ici.", "Lire la norme ici.")]
    [InlineData("| Phase | Rôle |\n|---|---|\n| Début | Chef |", "Phase, Rôle.\nDébut, Chef.")]
    [InlineData("`code` et ~~barré~~ et __gras__", "code et barré et gras")]
    public void Clean_removes_citations_and_markdown(string markdown, string expected) =>
        Assert.Equal(expected, NotebookText.Clean(markdown));

    [Fact]
    public void Clean_real_answer_has_no_citation_or_markdown()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(NotebookClientTests.Fixture("ask-success.json"))!;
        var answer = json["structuredContent"]!["answer"]!.GetValue<string>();
        var clean = NotebookText.Clean(answer);
        Assert.DoesNotMatch(@"\[\s*\d", clean);
        Assert.DoesNotContain("**", clean);
        Assert.Contains("ISO 21502", clean);
        Assert.True(clean.Length <= NotebookText.MaxChars);
    }

    [Fact]
    public void Stream_filter_removes_a_citation_split_across_chunks()
    {
        var f = new CitationStreamFilter();
        var said = f.Push("Les risques sont identifiés tôt [") + f.Push("1, ") + f.Push("2]. **Ensuite") + f.Push("** on évalue [3") + f.Push("].") + f.Flush();
        Assert.Equal("Les risques sont identifiés tôt. Ensuite on évalue.", said);
    }

    [Fact]
    public void Stream_filter_lets_ordinary_brackets_through()
    {
        var f = new CitationStreamFilter();
        var said = f.Push("Un [") + f.Push("exemple] ici") + f.Flush();
        Assert.Equal("Un [exemple] ici", said);
    }
}
