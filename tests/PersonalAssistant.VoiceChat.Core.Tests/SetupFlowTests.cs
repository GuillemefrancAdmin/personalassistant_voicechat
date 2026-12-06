using PersonalAssistant.VoiceChat.Core.Setup;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class SetupFlowTests
{
    [Fact]
    public void The_google_step_is_there_only_with_notebooks()
    {
        Assert.Equal([SetupFlow.Microphone, SetupFlow.Server, SetupFlow.Voice, SetupFlow.Done], new SetupFlow(false).Steps);
        Assert.Equal([SetupFlow.Microphone, SetupFlow.Server, SetupFlow.Voice, SetupFlow.Google, SetupFlow.Done], new SetupFlow(true).Steps);
    }

    [Fact]
    public void Walking_through_marks_each_step_and_finish_ends_it()
    {
        var f = new SetupFlow();
        Assert.NotNull(f.Next()); // closed
        f.Open();
        Assert.Equal(SetupFlow.Microphone, f.Step);
        Assert.Equal(SetupFlow.Current, f.StatusOf(SetupFlow.Microphone));
        Assert.Null(f.Next());
        Assert.Null(f.Skip()); // « Passer » on Serveur
        Assert.Equal(SetupFlow.Voice, f.Step);
        Assert.Equal(SetupFlow.Completed, f.StatusOf(SetupFlow.Microphone));
        Assert.Equal(SetupFlow.Skipped, f.StatusOf(SetupFlow.Server));
        Assert.Equal(SetupFlow.Pending, f.StatusOf(SetupFlow.Done));
        Assert.NotNull(f.Finish()); // not on the last step
        Assert.Null(f.Next());
        Assert.True(f.IsLast);
        Assert.NotNull(f.Next());
        Assert.NotNull(f.Skip());
        Assert.Null(f.Finish());
        Assert.False(f.IsOpen);
    }

    [Fact]
    public void Back_is_refused_on_the_first_step_and_returns_otherwise()
    {
        var f = new SetupFlow();
        f.Open();
        Assert.Contains("first step", f.Back());
        f.Next();
        Assert.Null(f.Back());
        Assert.Equal(SetupFlow.Microphone, f.Step);
        Assert.Equal(SetupFlow.Pending, f.StatusOf(SetupFlow.Server));
    }

    [Fact]
    public void Close_ends_on_any_step_and_reopening_starts_over()
    {
        var f = new SetupFlow(true);
        f.Open();
        f.Next();
        Assert.Null(f.Close());
        Assert.NotNull(f.Close());
        f.Open();
        Assert.Equal(SetupFlow.Microphone, f.Step);
        Assert.Equal(SetupFlow.Pending, f.StatusOf(SetupFlow.Server));
    }

    [Fact]
    public void Notebooks_going_away_removes_the_google_step_shown()
    {
        var f = new SetupFlow(true);
        f.Open();
        f.Next(); f.Next(); f.Next();
        Assert.Equal(SetupFlow.Google, f.Step);
        f.SetNotebooksOffered(false);
        Assert.Equal(SetupFlow.Done, f.Step);
    }
}
