using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class NotebookRequestsTests
{
    [Theory]
    [InlineData("Crée un nouveau carnet NotebookLM intitulé « Test connexion Google ».")]
    [InlineData("Fais-moi un notebook sur les abeilles")]
    [InlineData("crée un carnet pour mon plan de rénovation")]
    [InlineData("Peux-tu créer un carnet sur le moteur Stirling ?")]
    [InlineData("Ouvre un nouveau carnet NotebookLM sur la thermopompe")]
    [InlineData("Je voudrais un nouveau carnet sur les LIMS")]
    [InlineData("CREE UN CARNET")]
    public void Creation_requests_are_recognised(string question) => Assert.True(NotebookRequests.IsCreate(question));

    [Theory]
    [InlineData("Qu'est-ce que dit mon carnet sur la gestion de projet à propos des risques ?")]
    [InlineData("Regarde dans mes carnets.")]
    [InlineData("Que dit mon carnet de jardinage sur les tomates ?")]
    [InlineData("Que dit mon carnet sur la création d'un nouveau carnet ?")]
    [InlineData("Comment faire une bonne sauce ?")]
    [InlineData("Ouvre la page de la météo")]
    [InlineData("Crée une liste de courses")]
    public void Questions_about_notebooks_and_others_are_not(string question) => Assert.False(NotebookRequests.IsCreate(question));
}
