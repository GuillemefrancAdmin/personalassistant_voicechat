using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class VoiceRegistrationTests
{
    private static readonly string[] Sentences = ["Un.", "Deux.", "Trois."];

    private static VoiceRegistration New(params string[] takenNames) =>
        new(Sentences, name => takenNames.Contains(name, StringComparer.OrdinalIgnoreCase) ? $"Le prénom « {name} » est déjà utilisé." : null);

    /// <summary>Offered, « oui », « Marie », « oui »: now reading the first sentence.</summary>
    private static VoiceRegistration AtFirstSentence(params string[] taken)
    {
        var r = New(taken);
        r.Offer();
        r.Reply(RegistrationReply.Yes);
        r.HearName("Marie");
        r.Reply(RegistrationReply.Yes);
        return r;
    }

    [Fact]
    public void The_offer_is_spoken_and_waits_for_a_reply()
    {
        var r = New();
        var turn = r.Offer();
        Assert.Equal(RegistrationLines.Offer, turn.Say);
        Assert.Null(turn.Ended);
        Assert.Equal(RegistrationStep.Offered, r.Step);
        Assert.True(r.IsOpen);
    }

    [Theory]
    [InlineData(RegistrationReply.No, RegistrationOutcome.Declined)]
    [InlineData(RegistrationReply.Never, RegistrationOutcome.Never)]
    [InlineData(RegistrationReply.Cancel, RegistrationOutcome.Cancelled)]
    public void A_refusal_ends_the_offer_with_its_outcome(RegistrationReply reply, RegistrationOutcome outcome)
    {
        var r = New();
        r.Offer();
        var turn = r.Reply(reply);
        Assert.Equal(outcome, turn.Ended);
        Assert.NotNull(turn.Say);
        Assert.False(r.IsOpen);
    }

    [Fact]
    public void A_question_instead_ends_the_offer_in_silence_and_goes_back_to_the_answer_path()
    {
        var r = New();
        r.Offer();
        var turn = r.Reply(RegistrationReply.Other);
        Assert.Equal(RegistrationOutcome.Question, turn.Ended);
        Assert.Null(turn.Say);
    }

    [Fact]
    public void Yes_asks_for_the_name_then_confirms_it_then_reads_the_first_sentence()
    {
        var r = New();
        r.Offer();
        Assert.Equal(RegistrationLines.AskName, r.Reply(RegistrationReply.Yes).Say);
        Assert.Equal(RegistrationLines.Confirm("Marie"), r.HearName("Marie").Say);
        var turn = r.Reply(RegistrationReply.Yes);
        Assert.Equal(RegistrationLines.FirstSentence("Marie", "Un."), turn.Say);
        Assert.Equal("Un.", r.CurrentSentence);
        Assert.Equal("Marie", r.Name);
    }

    [Fact]
    public void A_name_that_is_taken_is_explained_and_asked_again()
    {
        var r = New("François");
        r.Offer();
        r.Reply(RegistrationReply.Yes);
        var turn = r.HearName("François");
        Assert.Contains("déjà utilisé", turn.Say);
        Assert.Contains("Quel autre prénom", turn.Say);
        Assert.Equal(RegistrationStep.AskingName, r.Step);
        Assert.Null(r.Name);
        Assert.Equal(RegistrationLines.Confirm("Marie"), r.HearName("Marie").Say);
    }

    [Fact]
    public void No_name_heard_three_times_gives_up()
    {
        var r = New();
        r.Offer();
        r.Reply(RegistrationReply.Yes);
        Assert.Equal(RegistrationLines.NameRetry, r.HearName(null).Say);
        Assert.Equal(RegistrationLines.NameRetry, r.HearName("  ").Say);
        var last = r.HearName(null);
        Assert.Equal(RegistrationOutcome.Cancelled, last.Ended);
        Assert.Equal(RegistrationLines.GiveUp, last.Say);
    }

    [Fact]
    public void A_wrong_name_is_asked_again_at_most_three_times_in_all()
    {
        var r = New();
        r.Offer();
        r.Reply(RegistrationReply.Yes);
        r.HearName("Mari");
        Assert.Equal(RegistrationLines.NameAgain, r.Reply(RegistrationReply.No).Say);
        r.HearName("Marie");
        Assert.Equal(RegistrationLines.NameAgain, r.Reply(RegistrationReply.No).Say);
        r.HearName("Maria");
        var last = r.Reply(RegistrationReply.No);
        Assert.Equal(RegistrationOutcome.Cancelled, last.Ended);
    }

    [Fact]
    public void An_unclear_confirmation_is_asked_once_more_and_nothing_else_is_taken_for_a_name()
    {
        var r = New();
        r.Offer();
        r.Reply(RegistrationReply.Yes);
        r.HearName("Marie");
        Assert.Equal(RegistrationLines.ConfirmRetry("Marie"), r.Reply(RegistrationReply.Other).Say);
        Assert.Equal(RegistrationStep.ConfirmingName, r.Step);
    }

    [Fact]
    public void Three_valid_recordings_enrol_the_voice_and_the_end_greets_the_person()
    {
        var r = AtFirstSentence();
        Assert.Equal(RegistrationLines.NextSentence("Deux."), r.RecordingChecked(true).Say);
        Assert.Equal(RegistrationLines.NextSentence("Trois."), r.RecordingChecked(true).Say);
        var third = r.RecordingChecked(true);
        Assert.True(third.Enroll);
        Assert.Equal(RegistrationStep.Enrolling, r.Step);
        var done = r.Enrolled();
        Assert.Equal(RegistrationOutcome.Created, done.Ended);
        Assert.Equal(RegistrationLines.Done("Marie"), done.Say);
        Assert.False(r.IsOpen);
    }

    [Fact]
    public void A_recording_that_is_too_short_is_asked_again_and_nothing_moves_on()
    {
        var r = AtFirstSentence();
        Assert.Equal(RegistrationLines.TooShort("Un."), r.RecordingChecked(false).Say);
        Assert.Equal("Un.", r.CurrentSentence);
        Assert.Equal(RegistrationLines.TooShort("Un."), r.RecordingChecked(false).Say);
        Assert.Equal(RegistrationLines.NextSentence("Deux."), r.RecordingChecked(true).Say);
    }

    [Fact]
    public void If_saving_fails_the_name_is_asked_again_and_the_sentences_start_over()
    {
        var r = AtFirstSentence();
        r.RecordingChecked(true);
        r.RecordingChecked(true);
        r.RecordingChecked(true);
        var turn = r.EnrollFailed("Le prénom « Marie » est déjà utilisé.");
        Assert.Contains("Quel autre prénom", turn.Say);
        Assert.Equal(RegistrationStep.AskingName, r.Step);
        r.HearName("Léa");
        Assert.Equal(RegistrationLines.FirstSentence("Léa", "Un."), r.Reply(RegistrationReply.Yes).Say);
    }

    [Fact]
    public void Cancel_ends_any_open_step_and_does_nothing_when_closed()
    {
        var r = AtFirstSentence();
        var turn = r.Cancel();
        Assert.Equal(RegistrationOutcome.Cancelled, turn.Ended);
        Assert.Equal(RegistrationLines.Cancelled, turn.Say);
        Assert.Equal(new RegistrationTurn(), r.Cancel());
    }

    [Fact]
    public void Timeout_closes_the_offer_in_silence_and_a_later_step_with_a_line()
    {
        var offer = New();
        offer.Offer();
        var silent = offer.TimedOut();
        Assert.Equal(RegistrationOutcome.Timeout, silent.Ended);
        Assert.Null(silent.Say);

        var later = AtFirstSentence();
        var turn = later.TimedOut();
        Assert.Equal(RegistrationOutcome.Timeout, turn.Ended);
        Assert.Equal(RegistrationLines.Timeout, turn.Say);
    }

    [Fact]
    public void An_input_for_another_step_does_nothing()
    {
        var r = New();
        Assert.Equal(new RegistrationTurn(), r.HearName("Marie")); // not started
        r.Offer();
        Assert.Equal(new RegistrationTurn(), r.HearName("Marie")); // still the offer
        Assert.Equal(new RegistrationTurn(), r.RecordingChecked(true));
        Assert.Equal(new RegistrationTurn(), r.Enrolled());
    }
}

public class RegistrationRepliesTests
{
    [Theory]
    [InlineData("Oui", RegistrationReply.Yes)]
    [InlineData("oui, vas-y", RegistrationReply.Yes)]
    [InlineData("D'accord", RegistrationReply.Yes)]
    [InlineData("Non merci", RegistrationReply.No)]
    [InlineData("Non", RegistrationReply.No)]
    [InlineData("Ne plus demander", RegistrationReply.Never)]
    [InlineData("Ne me le demande plus", RegistrationReply.Never)]
    [InlineData("Non, ne me le demandez plus jamais", RegistrationReply.Never)]
    [InlineData("Annuler", RegistrationReply.Cancel)]
    [InlineData("Laisse tomber", RegistrationReply.Cancel)]
    public void Common_short_replies_are_understood_without_a_model(string said, RegistrationReply expected) =>
        Assert.Equal(expected, RegistrationReplies.Quick(said));

    [Theory]
    [InlineData("Et la météo demain ?")]
    [InlineData("Quelle heure est-il")]
    [InlineData("")]
    public void Anything_else_is_left_to_the_model(string said) => Assert.Null(RegistrationReplies.Quick(said));

    [Theory]
    [InlineData("OUI", RegistrationReply.Yes)]
    [InlineData("Non.", RegistrationReply.No)]
    [InlineData("JAMAIS", RegistrationReply.Never)]
    [InlineData("annuler", RegistrationReply.Cancel)]
    [InlineData("AUTRE", RegistrationReply.Other)]
    [InlineData("n'importe quoi", RegistrationReply.Other)]
    [InlineData("", RegistrationReply.Other)]
    public void The_models_word_is_read(string word, RegistrationReply expected) =>
        Assert.Equal(expected, RegistrationReplies.Parse(word));
}

public class NameExtractionTests
{
    [Theory]
    [InlineData("Je m'appelle Marie.", "Marie")]
    [InlineData("je m’appelle marie", "Marie")]
    [InlineData("C'est Jean-Pierre", "Jean-Pierre")]
    [InlineData("Moi c'est Léa !", "Léa")]
    [InlineData("Mon prénom c'est Zoé", "Zoé")]
    [InlineData("Marie", "Marie")]
    [InlineData("MARIE", "Marie")]
    [InlineData("Anne Sophie", "Anne Sophie")]
    [InlineData("Appelle-moi Paul", "Paul")]
    public void A_plain_name_is_found_without_a_model(string said, string expected) =>
        Assert.Equal(expected, NameExtraction.Quick(said));

    [Theory]
    [InlineData("")]
    [InlineData("Euh je ne sais pas trop comment tu veux que je m'appelle")]
    [InlineData("42")]
    [InlineData("Je m'appelle")]
    public void Anything_else_is_left_to_the_model(string said) => Assert.Null(NameExtraction.Quick(said));

    [Theory]
    [InlineData("Marie", "Marie")]
    [InlineData("\"Jean-Pierre\".", "Jean-Pierre")]
    [InlineData("AUCUN", null)]
    [InlineData("aucun.", null)]
    [InlineData("", null)]
    [InlineData("Je ne sais pas qui tu es, désolé, vraiment", null)]
    public void The_models_answer_is_read_as_a_name(string answer, string? expected) =>
        Assert.Equal(expected, NameExtraction.Parse(answer));

    [Theory]
    [InlineData("mcAdam", "mcAdam")]
    [InlineData("jean-pierre", "Jean-Pierre")]
    public void Capitals_inside_a_name_are_kept(string word, string expected) =>
        Assert.Equal(expected, NameExtraction.Capitalize(word));
}

/// <summary>The name asked right away (« Demander le prénom »): no yes/no offer, no sentences, the print from the
/// conversation.</summary>
public class VoiceRegistrationAskNameTests
{
    private static VoiceRegistration New(params string[] takenNames) =>
        new(["Un.", "Deux.", "Trois."], name => takenNames.Contains(name, StringComparer.OrdinalIgnoreCase) ? $"Le prénom « {name} » est déjà utilisé." : null);

    [Fact]
    public void The_name_is_asked_right_away()
    {
        var r = New();
        var turn = r.AskName();
        Assert.Equal(RegistrationLines.AskNameDirect, turn.Say);
        Assert.Equal(RegistrationStep.AskingName, r.Step);
        Assert.Equal(RegistrationMode.AskName, r.Mode);
        Assert.True(r.IsAwaitingFirstReply);
    }

    [Fact]
    public void Name_confirmed_with_enough_speech_enrols_without_sentences_and_says_welcome()
    {
        var r = New();
        r.AskName();
        Assert.Equal(RegistrationLines.Confirm("Marie"), r.HearName("Marie").Say);
        var turn = r.Reply(RegistrationReply.Yes, enoughSpeech: true);
        Assert.True(turn.Enroll);
        Assert.Null(turn.Say);
        Assert.Equal(RegistrationStep.Enrolling, r.Step);
        var done = r.Enrolled();
        Assert.Equal(RegistrationOutcome.Created, done.Ended);
        Assert.Equal("Enchanté, Marie.", done.Say);
    }

    [Fact]
    public void Too_little_speech_asks_one_extra_sentence_then_enrols()
    {
        var r = New();
        r.AskName();
        r.HearName("Marie");
        var turn = r.Reply(RegistrationReply.Yes, enoughSpeech: false);
        Assert.Equal(RegistrationLines.ExtraSentence, turn.Say);
        Assert.Equal(RegistrationStep.ExtraSentence, r.Step);
        Assert.True(r.ExtraChecked(true).Enroll);
    }

    [Fact]
    public void Still_too_little_after_the_extra_sentence_ends_without_a_profile()
    {
        var r = New();
        r.AskName();
        r.HearName("Marie");
        r.Reply(RegistrationReply.Yes, enoughSpeech: false);
        var turn = r.ExtraChecked(false);
        Assert.Equal(RegistrationOutcome.NotEnoughSpeech, turn.Ended);
        Assert.Equal(RegistrationLines.NotEnoughSpeech, turn.Say);
        Assert.False(r.IsOpen);
    }

    [Fact]
    public void A_first_reply_with_no_name_is_an_ordinary_question()
    {
        var r = New();
        r.AskName();
        var turn = r.HearName(null);
        Assert.Equal(RegistrationOutcome.Question, turn.Ended);
        Assert.Null(turn.Say);
    }

    [Fact]
    public void After_a_refused_name_a_missing_name_is_asked_again()
    {
        var r = New("François");
        r.AskName();
        Assert.Null(r.HearName("François").Ended);
        Assert.Equal(RegistrationStep.AskingName, r.Step);
        Assert.Equal(RegistrationLines.NameRetry, r.HearName(null).Say);
    }

    [Theory]
    [InlineData(RegistrationReply.No, RegistrationOutcome.Declined)]
    [InlineData(RegistrationReply.Never, RegistrationOutcome.Never)]
    [InlineData(RegistrationReply.Cancel, RegistrationOutcome.Cancelled)]
    public void A_refusal_of_the_name_question_ends_it(RegistrationReply reply, RegistrationOutcome outcome)
    {
        var r = New();
        r.AskName();
        Assert.Equal(outcome, r.Reply(reply).Ended);
    }

    [Fact]
    public void No_reply_to_the_name_question_ends_in_silence_but_a_later_step_says_so()
    {
        var r = New();
        r.AskName();
        var t = r.TimedOut();
        Assert.Equal(RegistrationOutcome.Timeout, t.Ended);
        Assert.Null(t.Say);

        r.AskName();
        r.HearName("Marie");
        Assert.Equal(RegistrationLines.Timeout, r.TimedOut().Say);
    }

    [Fact]
    public void The_sentence_mode_is_unchanged_after_an_ask_name_flow()
    {
        var r = New();
        r.AskName();
        r.Reply(RegistrationReply.No);
        r.Offer();
        Assert.Equal(RegistrationMode.Sentences, r.Mode);
        r.Reply(RegistrationReply.Yes);
        r.HearName("Marie");
        var turn = r.Reply(RegistrationReply.Yes);
        Assert.Equal(RegistrationStep.Reading, r.Step);
        Assert.False(turn.Enroll);
        Assert.Null(r.HearName(null).Ended); // not at the name step: nothing happens
    }
}
