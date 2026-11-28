using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class InterruptedTurnTests
{
    private const string Whole = "Le mont Logan fait 5 959 mètres. Il se trouve au Yukon. C'est le plus haut sommet du Canada.";

    [Fact]
    public void What_was_heard_is_kept_with_the_interrupted_marker()
    {
        var kept = InterruptedTurn.Kept("Le mont Logan fait 5 959 mètres. Il se trouve au Yukon.", Whole);
        Assert.Equal("Le mont Logan fait 5 959 mètres. Il se trouve au Yukon. … (interrompu)", kept);
        Assert.EndsWith("… (interrompu)", kept);
    }

    [Fact]
    public void Nothing_heard_keeps_nothing()
    {
        Assert.Null(InterruptedTurn.Kept("", Whole));
        Assert.Null(InterruptedTurn.Kept("   ", Whole));
        Assert.Null(InterruptedTurn.Kept("[sigh] ", Whole)); // only a sound tag
    }

    [Fact]
    public void An_answer_heard_to_its_last_chunk_was_not_cut_off()
    {
        Assert.Null(InterruptedTurn.Kept(Whole, Whole));
        Assert.Null(InterruptedTurn.Kept(Whole + " ", Whole));
    }

    [Fact]
    public void Tags_and_memory_marks_never_reach_the_conversation()
    {
        var kept = InterruptedTurn.Kept("Ah, [laughter] vous habitez à Lyon [M1]. Voilà ça.", "Ah, vous habitez à Lyon [M1]. Voilà ça. Et encore beaucoup de choses à dire.");
        Assert.Equal("Ah, vous habitez à Lyon. Voilà ça. … (interrompu)", kept);
    }

    [Fact]
    public void The_text_stays_on_one_line()
    {
        var kept = InterruptedTurn.Kept("Un.\nDeux.", "Un. Deux. Trois. Quatre.");
        Assert.NotNull(kept);
        Assert.DoesNotContain('\n', kept);
        Assert.StartsWith("Un. Deux.", kept);
    }
}

public class InterruptedTurnLibraryTests
{
    private static SavedEntry Exchange(string q, string a) => new() { Kind = SavedEntry.ExchangeKind, Question = q, Answer = a };

    private static ConversationLibrary NewLibrary() =>
        new(null, new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void A_recorded_turn_is_cut_down_to_what_was_heard_in_memory_and_in_the_saved_conversation()
    {
        var lib = NewLibrary();
        var ask = lib.BeginQuestion(useTurns: true);
        var saved = lib.AddEntry(ask, Exchange("Quel est le plus haut sommet du Canada ?", "Le mont Logan. Au Yukon. Très haut."),
            new ConversationTurn("Quel est le plus haut sommet du Canada ?", "Le mont Logan. Au Yukon. Très haut."), true)!;
        lib.EndQuestion(ask);

        Assert.True(lib.AmendTurn(ask, saved.Turn!.Value, "Le mont Logan. … (interrompu)"));

        Assert.Equal("Le mont Logan. … (interrompu)", Assert.Single(lib.Turns.Turns).Assistant);
        Assert.Equal("Quel est le plus haut sommet du Canada ?", lib.Turns.Turns[0].User);
        Assert.Equal("Le mont Logan. … (interrompu)", Assert.Single(lib.Current.Turns).Assistant);
        // The history entry keeps what the assistant wrote.
        Assert.Equal("Le mont Logan. Au Yukon. Très haut.", lib.Current.Entries[0].Answer);
        // The next question carries the cut-off turn.
        var next = lib.BeginQuestion(useTurns: true);
        Assert.Equal("Le mont Logan. … (interrompu)", Assert.Single(next.History!).Assistant);
    }

    [Fact]
    public void Only_the_asked_turn_changes()
    {
        var lib = NewLibrary();
        for (var i = 1; i <= 3; i++)
        {
            var ask = lib.BeginQuestion(true);
            lib.AddEntry(ask, Exchange($"q{i}", $"a{i}"), new ConversationTurn($"q{i}", $"a{i}"), true);
            lib.EndQuestion(ask);
        }
        var current = lib.BeginQuestion(true);
        Assert.True(lib.AmendTurn(current, 2, "a2 … (interrompu)"));
        Assert.Equal(["a1", "a2 … (interrompu)", "a3"], lib.Turns.Turns.Select(t => t.Assistant));
        Assert.False(lib.AmendTurn(current, 9, "x")); // no such turn
        Assert.False(lib.AmendTurn(current, 0, "x"));
    }

    [Fact]
    public void A_cut_off_answer_that_was_not_complete_adds_a_turn_without_an_entry()
    {
        var lib = NewLibrary();
        var ask = lib.BeginQuestion(useTurns: true);

        Assert.True(lib.AddTurn(ask, new ConversationTurn("Raconte-moi une histoire.", "Il était une fois… (interrompu)")));

        Assert.Equal("Il était une fois… (interrompu)", Assert.Single(lib.Turns.Turns).Assistant);
        Assert.Empty(lib.Current.Entries); // no entry for an answer that never completed
        Assert.Single(lib.Current.Turns);
        lib.EndQuestion(ask);
    }

    [Fact]
    public void Nothing_changes_when_the_conversation_does_not_use_turns_or_was_started_over()
    {
        var lib = NewLibrary();
        var off = lib.BeginQuestion(useTurns: false);
        Assert.False(lib.AddTurn(off, new ConversationTurn("q", "a")));
        Assert.False(lib.AmendTurn(off, 1, "a"));
        Assert.Empty(lib.Turns.Turns);

        var ask = lib.BeginQuestion(useTurns: true);
        lib.StartNew(); // another conversation became current: the in-memory turns are not touched
        Assert.True(lib.AddTurn(ask, new ConversationTurn("ancienne", "réponse")));
        Assert.Empty(lib.Turns.Turns);
    }
}
