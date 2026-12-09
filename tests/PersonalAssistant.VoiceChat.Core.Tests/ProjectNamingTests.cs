using PersonalAssistant.VoiceChat.Core.Projects;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ProjectNamingTests
{
    [Theory]
    [InlineData("crée un projet Jardin")]
    [InlineData("Créer un nouveau projet")]
    [InlineData("Nouveau projet « Jardin »")]
    [InlineData("Je voudrais créer un projet")]
    public void Recognizes_project_creation_requests_without_using_a_suggested_name(string text) =>
        Assert.True(ProjectNaming.IsCreateRequest(text));

    [Theory]
    [InlineData("Jardin", ProjectNameReplyKind.Name)]
    [InlineData("Mon projet de jardin", ProjectNameReplyKind.Name)]
    [InlineData("annule", ProjectNameReplyKind.Cancel)]
    [InlineData("Comment fonctionne le jardin ?", ProjectNameReplyKind.Unrelated)]
    [InlineData("Comment ça marche", ProjectNameReplyKind.Unrelated)]
    [InlineData("../ailleurs", ProjectNameReplyKind.Invalid)]
    [InlineData("CON.txt", ProjectNameReplyKind.Invalid)]
    public void Classifies_name_prompt_replies(string text, ProjectNameReplyKind expected) =>
        Assert.Equal(expected, ProjectNaming.ClassifyReply(text).Kind);
}
