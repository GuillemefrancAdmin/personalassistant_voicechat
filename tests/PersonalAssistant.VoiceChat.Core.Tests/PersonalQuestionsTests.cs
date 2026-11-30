using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class PersonalQuestionsTests
{
    [Theory]
    // what the assistant knows or remembers
    [InlineData("Qu'est-ce que tu sais de moi ?")]
    [InlineData("Que sais-tu de moi ?")]
    [InlineData("Que savez-vous sur moi ?")]
    [InlineData("Est-ce que tu te souviens de mon projet ?")]
    [InlineData("Tu te rappelles ce que je t'ai dit hier ?")]
    [InlineData("Te souviens-tu de ma fille ?")]
    [InlineData("Qu'est-ce que tu as retenu à mon sujet ?")]
    [InlineData("Tu connais mon chien ?")]
    [InlineData("Tu sais qui je suis ?")]
    [InlineData("Est-ce que tu sais ce que j'aime ?")]
    // the user's own things
    [InlineData("Comment s'appelle ma fille ?")]
    [InlineData("Comment s'appellent mes enfants ?")]
    [InlineData("Quel est mon nom ?")]
    [InlineData("Quelle est mon nom.")] // as Whisper wrote it
    [InlineData("Quel est le nom de ma compagnie ?")]
    [InlineData("C'est quand mon anniversaire ?")]
    [InlineData("Où est ma voiture ?")]
    [InlineData("Quels sont mes projets ?")]
    [InlineData("Quand est mon prochain rendez-vous ?")]
    // first person
    [InlineData("Quel genre de projet est-ce que j'aime ?")]
    [InlineData("Qu'est-ce que j'aime faire ?")]
    [InlineData("Quel âge j'ai ?")]
    [InlineData("Où j'habite ?")]
    [InlineData("Où est-ce que je travaille ?")]
    [InlineData("Qui suis-je ?")]
    [InlineData("Comment je m'appelle ?")]
    [InlineData("Quel est mon sport préféré ?")]
    public void It_recognises_a_question_about_the_user(string question) => Assert.True(PersonalQuestions.IsAboutUser(question), question);

    [Theory]
    [InlineData("Raconte-moi une histoire de pirate.")]
    [InlineData("Dis-moi quelle heure il est.")]
    [InlineData("Explique-moi comment fonctionne un moteur.")]
    [InlineData("Donne-moi la météo de demain.")]
    [InlineData("Pourquoi le ciel est bleu ?")]
    [InlineData("Quelle est la capitale de la France ?")]
    [InlineData("Combien de pattes a une araignée ?")]
    [InlineData("C'est quoi la CNC ?")]
    [InlineData("Qui est le président de la France ?")]
    [InlineData("Tu sais comment faire une omelette ?")]
    [InlineData("Tu sais comment je peux installer Python ?")]
    [InlineData("Comment installer une imprimante 3D ?")]
    [InlineData("Où est-ce que je peux acheter un filament ?")]
    [InlineData("Mon ordinateur ne démarre pas, comment faire ?")]
    [InlineData("Peux-tu me dire quel temps il fera ?")]
    [InlineData("Oui.")]
    [InlineData("Exactement.")]
    [InlineData("")]
    [InlineData("   ")]
    public void It_leaves_other_questions_alone(string question) => Assert.False(PersonalQuestions.IsAboutUser(question), question);

    [Fact]
    public void A_missing_question_is_not_about_the_user() => Assert.False(PersonalQuestions.IsAboutUser(null));

    [Fact]
    public void A_curly_apostrophe_works_like_a_straight_one()
    {
        Assert.True(PersonalQuestions.IsAboutUser("Qu’est-ce que j’aime ?"));
        Assert.True(PersonalQuestions.IsAboutUser("Comment s’appelle ma fille ?"));
    }
}
