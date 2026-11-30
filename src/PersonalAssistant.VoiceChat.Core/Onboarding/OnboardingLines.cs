using PersonalAssistant.VoiceChat.Core.Commands;

namespace PersonalAssistant.VoiceChat.Core.Onboarding;

/// <summary>What the assistant says during the onboarding. « tu » by default; « vous » once the person (or the computer) chose it.
/// A question that ends the line is also what the window shows.</summary>
public static class OnboardingLines
{
    private static string T(bool tu, string yes, string no) => tu ? yes : no;

    // ---- The flow

    public static string Intro(bool tu, string name) => T(tu,
        $"Faisons connaissance, {name}. Je vais te poser quelques questions, et tu pourras choisir comment je suis. À tout moment, dis « passer » pour sauter une question, ou « plus tard » pour continuer une autre fois.",
        $"Faisons connaissance, {name}. Je vais vous poser quelques questions, et vous pourrez choisir comment je suis. À tout moment, dites « passer » pour sauter une question, ou « plus tard » pour continuer une autre fois.");

    public static string ResumeOffer(bool tu) => T(tu, "On finit de faire connaissance ?", "On finit de faire connaissance ?");
    public static string Resuming(bool tu) => T(tu, "Très bien, on reprend.", "Très bien, on reprend.");
    public static string Later(bool tu) => T(tu, "D'accord, on continuera une autre fois.", "D'accord, on continuera une autre fois.");
    public static string Cancelled(bool tu) => T(tu, "D'accord, j'arrête là. Ce que tu m'as dit est gardé.", "D'accord, j'arrête là. Ce que vous m'avez dit est gardé.");
    public static string NeverAgain(bool tu) => T(tu, "C'est noté, je ne te le proposerai plus.", "C'est noté, je ne vous le proposerai plus.");
    public static string Completed(bool tu, string name) => T(tu,
        $"Voilà, {name}, on se connaît un peu mieux. Pose-moi ta première question quand tu veux.",
        $"Voilà, {name}, on se connaît un peu mieux. Posez-moi votre première question quand vous voulez.");

    private static readonly string[] Acks = ["Merci.", "Très bien.", "D'accord.", "C'est noté.", "Bien reçu."];

    /// <summary>A short acknowledgement of an answer, never the same twice in a row.</summary>
    public static string Ack(int index) => Acks[index % Acks.Length];

    // ---- About you

    public const string SexQuestion = "Tu es un homme ou une femme ?";
    public const string SexQuestionVous = "Êtes-vous un homme ou une femme ?";
    public static string AskSex(bool tu) => tu ? SexQuestion : SexQuestionVous;
    public static string SexAgain(bool tu) => T(tu, "Je n'ai pas compris. Un homme ou une femme ?", "Je n'ai pas compris. Un homme ou une femme ?");

    /// <summary>The questions of <c>ONBOARDING_ABOUT_QUESTIONS</c>: <c>topic=question</c> separated by « | » (a question alone is its own topic).</summary>
    public const string DefaultAboutQuestions =
        "travail=Qu'est-ce que tu fais dans la vie ?|lieu=Où habites-tu ?|loisirs=Qu'est-ce que tu aimes faire de ton temps libre ?|aide=Y a-t-il quelque chose que je devrais savoir pour mieux t'aider ?";
    public const string DefaultAboutQuestionsVous =
        "travail=Que faites-vous dans la vie ?|lieu=Où habitez-vous ?|loisirs=Qu'aimez-vous faire de votre temps libre ?|aide=Y a-t-il quelque chose que je devrais savoir pour mieux vous aider ?";

    public sealed record AboutQuestion(string Topic, string Text);

    public static IReadOnlyList<AboutQuestion> ParseAboutQuestions(string? text, bool tu)
    {
        var source = string.IsNullOrWhiteSpace(text) ? (tu ? DefaultAboutQuestions : DefaultAboutQuestionsVous) : text;
        var list = new List<AboutQuestion>();
        foreach (var raw in source.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = raw.IndexOf('=');
            // « topic=question »: the topic is a short label, never longer than the question.
            if (eq > 0 && eq < 30 && !raw[..eq].Contains(' ') && !raw[..eq].Contains('?')) list.Add(new(raw[..eq].Trim(), raw[(eq + 1)..].Trim()));
            else list.Add(new(raw.TrimEnd('?', ' ', '.'), raw));
        }
        return list.Where(q => q.Text.Length > 0).ToList();
    }

    // ---- Your assistant

    public static string AskName(bool tu, string current) => T(tu,
        $"Pour l'instant, je m'appelle {current}. Comment veux-tu m'appeler ? Dis « garde-le » pour garder ce nom.",
        $"Pour l'instant, je m'appelle {current}. Comment voulez-vous m'appeler ? Dites « gardez-le » pour garder ce nom.");
    public static string NameAgain(bool tu) => T(tu, "Je n'ai pas compris le nom. Comment veux-tu m'appeler ?", "Je n'ai pas compris le nom. Comment voulez-vous m'appeler ?");
    public static string ConfirmName(string name) => $"Je m'appellerai {name}, c'est bien ça ?";
    public static string ConfirmNameRetry(bool tu, string name) => T(tu, $"Réponds par oui ou non : je m'appellerai {name}, c'est bien ça ?", $"Répondez par oui ou non : je m'appellerai {name}, c'est bien ça ?");
    public static string NameKept(string name) => $"D'accord, je reste {name}.";
    public static string NameSet(string name) => $"Parfait, je m'appelle {name}.";

    public static string AskAssistantSex(bool tu) => T(tu, "Et moi, je suis un homme ou une femme ?", "Et moi, je suis un homme ou une femme ?");
    public static string AssistantSexSet(string sex) => sex == Speakers.Sexes.Woman ? "D'accord, je serai une femme." : "D'accord, je serai un homme.";

    public static string AskCharacter(bool tu) => T(tu,
        "Quel caractère veux-tu que j'aie ? Par exemple calme, enjoué, direct ou chaleureux. Ou décris-le avec tes mots.",
        "Quel caractère voulez-vous que j'aie ? Par exemple calme, enjoué, direct ou chaleureux. Ou décrivez-le avec vos mots.");
    public static string CharacterSet(string label) => $"D'accord, je serai {label}.";
    public static string CharacterSetOwn() => "D'accord, c'est noté.";

    public static string AskTutoiement(bool tu) => T(tu, "Tu préfères qu'on se tutoie ou qu'on se vouvoie ?", "Préférez-vous qu'on se tutoie ou qu'on se vouvoie ?");
    public static string TutoiementAgain() => "Je n'ai pas compris. On se tutoie ou on se vouvoie ?";
    public static string TutoiementSet(bool tu) => tu ? "D'accord, on se tutoie." : "D'accord, on se vouvoie.";

    public static string VoicesIntro(bool tu, int count) => T(tu,
        $"Je vais te faire entendre {count} voix.", $"Je vais vous faire entendre {count} voix.");
    public static string VoiceSample(int number) => $"Voix {number} : bonjour, voici ma voix.";
    public static string AskVoice(bool tu) => T(tu,
        "Laquelle préfères-tu ? Dis le numéro, ou « répète » pour les réentendre.",
        "Laquelle préférez-vous ? Dites le numéro, ou « répète » pour les réentendre.");
    public static string VoiceAgain(bool tu) => T(tu, "Je n'ai pas compris. Dis un numéro, comme « deux ».", "Je n'ai pas compris. Dites un numéro, comme « deux ».");
    public static string VoiceSet(int number) => $"D'accord, voix {number}.";

    /// <summary>The four characters offered: what to say, the words that pick it, and the instruction the models get.</summary>
    public sealed record CharacterPreset(string Label, string[] Words, string Instruction);

    public static readonly IReadOnlyList<CharacterPreset> Characters =
    [
        new("calme", ["calme", "posé", "pose", "tranquille", "patient", "doux"],
            "Your character: calm and patient. You speak softly and simply, take your time, and never rush or pressure the user."),
        new("enjoué", ["enjoué", "enjoue", "drôle", "drole", "joyeux", "joyeuse", "blagueur", "rigolo", "amusant", "gai", "humour"],
            "Your character: playful and cheerful, with a good sense of humour. You joke lightly when it fits and keep the mood light."),
        new("direct", ["direct", "franc", "concis", "bref", "efficace", "sérieux", "serieux"],
            "Your character: direct and concise. You get to the point and give clear answers, with no filler and no long introductions."),
        new("chaleureux", ["chaleureux", "chaleureuse", "gentil", "gentille", "bienveillant", "bienveillante", "attentionné", "affectueux", "sympa"],
            "Your character: warm and caring, attentive to how the user feels, encouraging and kind."),
    ];

    /// <summary>Words that only soften a choice (« plutôt drôle », « je veux qu'il soit calme »).</summary>
    private static readonly HashSet<string> Fillers =
    [
        "plutôt", "plutot", "assez", "très", "tres", "un", "une", "peu", "le", "la", "les", "je", "veux", "voudrais", "préfère", "prefere",
        "sois", "soit", "être", "etre", "qu", "il", "elle", "tu", "et", "ou", "mais", "ça", "ca", "serait", "bien", "genre", "disons",
    ];

    /// <summary>The character built into a preset when the reply is only one of its words (with softeners), else null: a reply
    /// with another idea (« sarcastique mais gentil »), or with two presets (« calme et drôle »), goes to the model.</summary>
    public static CharacterPreset? PresetFor(string said)
    {
        var words = said.ToLowerInvariant().Replace('’', '\'').Split([' ', ',', '.', '!', '?', '-', '\''], StringSplitOptions.RemoveEmptyEntries);
        var hits = Characters.Where(c => words.Any(w => c.Words.Contains(w))).ToList();
        if (hits.Count != 1) return null;
        var others = words.Where(w => !hits[0].Words.Contains(w) && !Fillers.Contains(w));
        return others.Any() ? null : hits[0];
    }

    /// <summary>What the model is asked to write from the person's own description of the character.</summary>
    public const string DefaultCharacterPrompt =
        "The user describes, in French, the character they want their voice assistant to have. Write it as one or two short English " +
        "instructions that start with \"Your character:\", in the second person, faithful to what they said and nothing more. " +
        "Reply with the instruction only, without quotes.";

    // ---- Voice commands

    public sealed record CommandLesson(VoiceCommand Command, string What);

    public static readonly IReadOnlyList<CommandLesson> Lessons =
    [
        new(VoiceCommands.Stop, "elle me fait taire et arrête ma réponse"),
        new(VoiceCommands.Pause, "elle met ma réponse en pause"),
        new(VoiceCommands.Continue, "elle la reprend où elle s'était arrêtée"),
        new(VoiceCommands.Repeat, "elle me fait répéter ma dernière réponse"),
        new(VoiceCommands.Help, "elle me fait lister toutes les commandes"),
    ];

    public static string CommandsIntro(bool tu) => T(tu,
        "Je comprends aussi des commandes courtes, dites toutes seules, sans question autour. Elles agissent tout de suite, sans que j'y réfléchisse.",
        "Je comprends aussi des commandes courtes, dites toutes seules, sans question autour. Elles agissent tout de suite, sans que j'y réfléchisse.");
    public static string CommandsTrainingIntro(bool tu) => T(tu,
        "Essayons les principales, pour que je m'habitue à ta voix.", "Essayons les principales, pour que je m'habitue à votre voix.");
    public static string CommandsExplainOnly(bool tu) => T(tu,
        "Je ne peux pas les essayer maintenant, mais je te les explique.", "Je ne peux pas les essayer maintenant, mais je vous les explique.");

    /// <summary>The line that explains a command: the phrase to say and what it does.</summary>
    public static string Explain(CommandLesson lesson) => $"« {lesson.Command.Phrases[0]} » : {lesson.What}.";

    public static string SayTwice(bool tu, CommandLesson lesson) => T(tu,
        $"{Explain(lesson)} Dis « {lesson.Command.Phrases[0]} », deux fois, une à la fois.",
        $"{Explain(lesson)} Dites « {lesson.Command.Phrases[0]} », deux fois, une à la fois.");
    public static string AgainOnce(bool tu) => T(tu, "Encore une fois.", "Encore une fois.");
    public static string Recognised() => "Parfait, je t'ai bien entendu.";
    public static string NotRecognised(bool tu, string heard, string? suggestion) => (heard.Length == 0
            ? T(tu, "Je n'ai rien compris.", "Je n'ai rien compris.")
            : $"J'ai entendu « {heard} ».")
        + (suggestion is null ? "" : T(tu, $" Essaie plutôt « {suggestion} », deux fois.", $" Essayez plutôt « {suggestion} », deux fois."));
    public static string GiveUp(bool tu) => T(tu, "Ce n'est pas grave, on passera.", "Ce n'est pas grave, on passera.");
    public static string SayAloud(bool tu) => T(tu, "Dis-le à voix haute, s'il te plaît.", "Dites-le à voix haute, s'il vous plaît.");
    /// <summary>The help command is said « quelles sont les commandes » (« aide » is only its label in the window).</summary>
    private static string HelpPhrase => VoiceCommands.Help.Phrases[0];
    public static string CommandsEnd(bool tu) => T(tu,
        $"Voilà. Dis « {HelpPhrase} » pour entendre toutes les commandes.", $"Voilà. Dites « {HelpPhrase} » pour entendre toutes les commandes.");
}
