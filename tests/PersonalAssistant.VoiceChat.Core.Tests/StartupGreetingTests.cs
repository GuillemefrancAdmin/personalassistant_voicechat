using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class StartupGreetingTests
{
    [Theory]
    [InlineData(9, "Bonjour")]
    [InlineData(17, "Bonjour")]
    [InlineData(18, "Bonsoir")]
    [InlineData(20, "Bonsoir")]
    [InlineData(2, "Bonsoir")]
    [InlineData(4, "Bonjour")]
    public void It_greets_by_the_hour(int hour, string hello)
    {
        var now = new DateTime(2026, 11, 29, hour, 0, 0);
        for (var i = 0; i < 30; i++) Assert.StartsWith(hello, StartupGreeting.Pick(now, null, new Random(i)));
    }

    [Fact]
    public void It_never_repeats_the_previous_phrase_and_never_asks_a_question()
    {
        var now = new DateTime(2026, 11, 29, 20, 0, 0);
        Assert.True(StartupGreeting.Templates.Count >= 6);
        foreach (var template in StartupGreeting.Templates)
        {
            Assert.DoesNotContain('?', template);
            var last = string.Format(template, "Bonsoir");
            for (var i = 0; i < 40; i++) Assert.NotEqual(last, StartupGreeting.Pick(now, last, new Random(i)));
        }
    }

    [Fact]
    public void Every_phrase_invites_the_person_to_talk_and_is_short()
    {
        foreach (var t in StartupGreeting.Templates)
        {
            var phrase = string.Format(t, "Bonjour");
            Assert.True(phrase.Length <= 80, phrase);
            Assert.Matches("écoute|dis-moi|parle-moi|vas-y", phrase.ToLowerInvariant());
        }
    }
}
