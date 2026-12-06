using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class SuggestionsTests
{
    [Fact]
    public void Repondre_shows_four_samples_and_greets_with_the_name()
    {
        var s = Suggestions.For(PipelineMode.Answer, webSearch: false, notebooks: false, "Georges");
        Assert.Equal("Bonjour, je suis Georges.", s.Greeting);
        Assert.Equal([Suggestions.Story, Suggestions.Dinner, Suggestions.Rainbow, Suggestions.Day], s.Questions);
    }

    [Fact]
    public void The_fourth_sample_follows_the_options_and_notebooks_only_when_on()
    {
        Assert.Equal(Suggestions.Weather, Suggestions.For(PipelineMode.Answer, true, false, "G").Questions[3]);
        Assert.Equal(Suggestions.Notebooks, Suggestions.For(PipelineMode.Answer, true, true, "G").Questions[3]);
        foreach (var web in new[] { true, false })
            Assert.DoesNotContain(Suggestions.For(PipelineMode.Answer, web, false, "G").Questions, q => q.Contains("carnet", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Suggestions.For(PipelineMode.Answer, false, false, "G").Questions, q => q == Suggestions.Weather);
    }

    [Fact]
    public void Transcrire_explains_dictation_and_has_no_samples()
    {
        var s = Suggestions.For(PipelineMode.Transcribe, true, true, "Georges");
        Assert.Empty(s.Questions);
        Assert.Contains("écrira ici", s.Hint);
    }

    [Fact]
    public void Without_a_name_the_greeting_is_plain() =>
        Assert.Equal("Bonjour !", Suggestions.For(PipelineMode.Answer, false, false, "  ").Greeting);
}
