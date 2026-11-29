using PersonalAssistant.VoiceChat.Core.Configuration;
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
        for (var i = 0; i < 30; i++) Assert.StartsWith(hello, StartupGreeting.Pick(now, null, "Georges", null, new Random(i)));
    }

    [Fact]
    public void It_never_repeats_the_previous_phrase_and_the_defaults_never_ask_a_question()
    {
        var now = new DateTime(2026, 11, 29, 20, 0, 0);
        foreach (var template in StartupGreeting.Templates)
        {
            Assert.DoesNotContain('?', template);
            var last = StartupGreeting.Fill(template, "Bonsoir", "Georges");
            for (var i = 0; i < 40; i++) Assert.NotEqual(last, StartupGreeting.Pick(now, last, "Georges", null, new Random(i)));
        }
    }

    [Fact]
    public void Every_default_phrase_says_the_name_and_that_it_waits_for_questions()
    {
        foreach (var t in StartupGreeting.Templates)
        {
            var phrase = StartupGreeting.Fill(t, "Bonjour", "Georges");
            Assert.True(phrase.Length <= 80, phrase);
            Assert.Contains("Georges", phrase);
            Assert.Contains("questions", phrase);
        }
    }

    [Fact]
    public void The_users_own_phrases_are_used_with_the_hour_and_the_name()
    {
        var now = new DateTime(2026, 11, 29, 9, 0, 0);
        Assert.Equal("Bonjour Albert ici, vas-y.", StartupGreeting.Pick(now, null, "Albert", "{bonjour} {nom} ici, vas-y."));
        // A single phrase is said every time, even right after itself.
        Assert.Equal("Salut !", StartupGreeting.Pick(now, "Salut !", "Georges", "Salut !"));
        var two = "{BONJOUR} un | {bonjour} deux |  ";
        for (var i = 0; i < 20; i++) Assert.Equal("Bonjour deux", StartupGreeting.Pick(now, "Bonjour un", "Georges", two, new Random(i)));
        Assert.Equal(StartupGreeting.Templates, StartupGreeting.Parse("  |  "));
    }

    [Fact]
    public void The_setting_defaults_to_the_built_in_phrases()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal(StartupGreeting.DefaultText, s.StartupGreetingText);
        Assert.Equal("Georges", s.AssistantName);
        Assert.Equal("Coucou {nom}", AppSettings.FromValues(new Dictionary<string, string> { ["STARTUP_GREETING_TEXT"] = "Coucou {nom}" }).StartupGreetingText);
    }
}

public class WelcomeTests
{
    private static readonly DateTime Morning = new(2026, 11, 29, 9, 0, 0);

    [Fact]
    public void Every_default_welcome_holds_the_first_name()
    {
        foreach (var t in Welcome.Templates) Assert.Contains(Welcome.PersonMark, t);
        for (var i = 0; i < 30; i++)
        {
            var phrase = Welcome.Pick(Morning, "François", null, "Georges", null, new Random(i));
            Assert.Contains("François", phrase);
            Assert.DoesNotContain("{", phrase);
        }
    }

    [Fact]
    public void It_never_says_the_same_welcome_twice_in_a_row()
    {
        foreach (var t in Welcome.Templates)
        {
            var last = Welcome.Pick(Morning, "Marie", null, "Georges", t);
            for (var i = 0; i < 30; i++) Assert.NotEqual(last, Welcome.Pick(Morning, "Marie", last, "Georges", null, new Random(i)));
        }
    }

    [Fact]
    public void The_users_own_phrase_is_filled_in()
    {
        Assert.Equal("Salut François, c'est Georges.", Welcome.Pick(Morning, "François", null, "Georges", "Salut {prenom}, c'est {nom}."));
        Assert.Equal("Bonsoir Léa", Welcome.Pick(new DateTime(2026, 11, 29, 21, 0, 0), "Léa", null, "Georges", "{bonjour} {PRENOM}"));
        Assert.Equal(Welcome.DefaultText, AppSettings.FromValues(new Dictionary<string, string>()).WelcomeText);
    }
}

