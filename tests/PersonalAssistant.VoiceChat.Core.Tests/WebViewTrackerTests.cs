using PersonalAssistant.VoiceChat.Core.Browsing;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class WebViewTrackerTests
{
    private static readonly Uri Cine = new("https://www.cine.ex/");
    private static readonly Uri Horaires = new("https://www.cine.ex/horaires");
    private static readonly Uri Films = new("https://films.ex/dune");

    private static (WebViewTracker Tracker, List<(WebViewSnapshot Snapshot, WebViewChange Kind)> Log) Make()
    {
        var t = new WebViewTracker();
        var log = new List<(WebViewSnapshot, WebViewChange)>();
        t.Changed += (s, k) => log.Add((s, k));
        return (t, log);
    }

    [Fact]
    public void Nothing_is_shown_before_a_page_starts()
    {
        var (t, log) = Make();
        Assert.False(t.Snapshot.Visible);
        t.Frame(Cine, [1]); // a frame for an unknown page is ignored
        Assert.Empty(log);
    }

    [Fact]
    public void The_panel_appears_when_the_first_page_starts_loading()
    {
        var (t, log) = Make();
        t.Started(Cine);
        var shown = Assert.Single(log);
        Assert.Equal(WebViewChange.Shown, shown.Kind);
        Assert.True(shown.Snapshot.Visible);
        Assert.Equal("www.cine.ex", shown.Snapshot.Title); // the host until the title is known
        Assert.Equal("cine.ex", shown.Snapshot.Site);
        Assert.Equal("https://www.cine.ex/", shown.Snapshot.Url);
        Assert.Null(shown.Snapshot.Jpeg);
    }

    [Fact]
    public void Frames_and_the_title_update_the_page_shown()
    {
        var (t, log) = Make();
        t.Started(Cine);
        t.Frame(Cine, [1, 2]);
        Assert.Equal([1, 2], t.Snapshot.Jpeg);
        t.Opened("Cinéma Opéra — Jonquière", Cine, Cine);
        Assert.Equal("Cinéma Opéra — Jonquière", t.Snapshot.Title);
        Assert.Equal([WebViewChange.Shown, WebViewChange.Updated, WebViewChange.Updated], log.Select(l => l.Kind));
    }

    [Fact]
    public void The_view_follows_the_page_that_started_last_and_ignores_frames_of_the_others()
    {
        var (t, log) = Make();
        t.Started(Cine);
        t.Started(Films); // two start pages loading at once
        t.Frame(Cine, [1]);
        Assert.Null(t.Snapshot.Jpeg); // Cine is not the page shown
        Assert.Equal("https://films.ex/dune", t.Snapshot.Url);
        t.Opened("Cinéma", Cine, Cine); // its title must not replace the page shown's
        Assert.Equal("films.ex", t.Snapshot.Title);
        Assert.Equal([WebViewChange.Shown, WebViewChange.Shown], log.Select(l => l.Kind));
    }

    [Fact]
    public void A_followed_link_replaces_its_start_page()
    {
        var (t, log) = Make();
        t.Started(Cine);
        t.Frame(Cine, [1]);
        t.Opened("Cinéma", Cine, Cine);
        t.Started(Horaires);
        Assert.Equal("https://www.cine.ex/horaires", t.Snapshot.Url);
        Assert.Null(t.Snapshot.Jpeg);
        Assert.Equal(WebViewChange.Shown, log[^1].Kind);
    }

    [Fact]
    public void A_redirect_keeps_the_title_on_the_requested_page()
    {
        var (t, _) = Make();
        t.Started(Cine);
        t.Opened("Accueil", new Uri("https://www.cine.ex/fr/"), Cine);
        Assert.Equal("Accueil", t.Snapshot.Title);
        Assert.Equal("https://www.cine.ex/fr/", t.Snapshot.Url);
    }

    [Fact]
    public void A_page_that_fails_does_not_replace_the_other_one()
    {
        var (t, log) = Make();
        t.Started(Cine);
        t.Frame(Cine, [7]);
        t.Started(Films);
        t.Failed(Films, "HTTP 403");
        Assert.True(t.Snapshot.Visible);
        Assert.Equal("https://www.cine.ex/", t.Snapshot.Url);
        Assert.Equal([7], t.Snapshot.Jpeg);
        Assert.Null(t.Snapshot.Message);
        Assert.Equal(WebViewChange.Shown, log[^1].Kind);
    }

    [Fact]
    public void When_no_page_loads_the_panel_says_why()
    {
        var (t, _) = Make();
        t.Started(Cine);
        t.Failed(Cine, "HTTP 403");
        Assert.True(t.Snapshot.Visible);
        Assert.Equal("Page refusée (HTTP 403)", t.Snapshot.Message);
        Assert.Null(t.Snapshot.Jpeg);
    }

    [Fact]
    public void The_last_page_stays_until_the_next_question()
    {
        var (t, log) = Make();
        t.Started(Cine);
        t.Frame(Cine, [1]);
        t.Opened("Cinéma", Cine, Cine);
        Assert.True(t.Snapshot.Visible); // browsing is over, the page stays
        t.Reset();
        Assert.False(t.Snapshot.Visible);
        Assert.Null(t.Snapshot.Jpeg); // the picture is dropped
        Assert.Equal(WebViewChange.Hidden, log[^1].Kind);
    }

    [Fact]
    public void Closing_hides_it_for_this_answer_only()
    {
        var (t, log) = Make();
        t.Started(Cine);
        t.Hide();
        Assert.False(t.Snapshot.Visible);
        Assert.Equal(WebViewChange.Hidden, log[^1].Kind);
        t.Started(Horaires); // the answer keeps browsing: still hidden
        t.Frame(Horaires, [1]);
        Assert.False(t.Snapshot.Visible);
        var count = log.Count;
        t.Hide(); // closing again changes nothing
        Assert.Equal(count, log.Count);

        t.Reset(); // the next question
        t.Started(Films);
        Assert.True(t.Snapshot.Visible);
        Assert.Equal("https://films.ex/dune", t.Snapshot.Url);
    }

    [Fact]
    public void With_the_option_off_the_panel_is_never_shown()
    {
        var (t, log) = Make();
        t.Enabled = false;
        t.Started(Cine);
        t.Frame(Cine, [1]);
        Assert.False(t.Snapshot.Visible);
        Assert.Empty(log);
    }

    [Fact]
    public void Turning_the_option_off_while_shown_hides_it_and_on_shows_the_next_page()
    {
        var (t, log) = Make();
        t.Started(Cine);
        t.Enabled = false;
        Assert.False(t.Snapshot.Visible);
        Assert.Equal(WebViewChange.Hidden, log[^1].Kind);
        t.Enabled = true; // the page being read comes back with the option
        Assert.True(t.Snapshot.Visible);
        Assert.Equal("https://www.cine.ex/", t.Snapshot.Url);
    }

    [Fact]
    public void A_snapshot_holds_the_picture_only_while_shown()
    {
        var (t, _) = Make();
        t.Started(Cine);
        t.Frame(Cine, [1, 2, 3]);
        Assert.NotNull(t.Snapshot.Jpeg);
        t.Hide();
        Assert.Equal(WebViewSnapshot.Hidden, t.Snapshot);
        t.Reset();
        t.Started(Cine); // nothing from before the reset comes back
        Assert.Null(t.Snapshot.Jpeg);
    }
}
