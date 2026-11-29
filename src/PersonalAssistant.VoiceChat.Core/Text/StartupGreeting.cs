namespace PersonalAssistant.VoiceChat.Core.Text;

/// <summary>The short introduction the assistant says when the app has started: it greets by the time of day and invites the
/// person to talk, so that the first reply identifies them. A fixed list of phrases (instant, never a question, never
/// off-topic), never the same one twice in a row.</summary>
public static class StartupGreeting
{
    /// <summary>The phrases, with {0} for « Bonjour » or « Bonsoir ». None asks a question.</summary>
    public static readonly IReadOnlyList<string> Templates =
    [
        "{0}, je suis là. Dis-moi ce que je peux faire pour toi.",
        "{0} ! Je t'écoute, dis-moi tout.",
        "{0}, je suis prêt. Dis-moi ce dont tu as besoin.",
        "{0} ! Content de t'entendre. Parle-moi quand tu veux.",
        "{0} ! Je suis à ton écoute, vas-y.",
        "{0}, me voilà. Dis-moi ce qu'il te faut.",
        "{0} ! Tout est prêt. Je t'écoute.",
        "{0}, je suis réveillé. Dis-moi comment je peux t'aider.",
    ];

    /// <summary>« Bonsoir » from 18 h to 4 h, « Bonjour » otherwise.</summary>
    public static string Hello(DateTime now) => now.Hour >= 18 || now.Hour < 4 ? "Bonsoir" : "Bonjour";

    /// <summary>The phrase for this launch: not <paramref name="last"/> (the previous launch's, when known).</summary>
    public static string Pick(DateTime now, string? last, Random? random = null)
    {
        random ??= Random.Shared;
        var hello = Hello(now);
        var phrases = Templates.Select(t => string.Format(t, hello)).Where(p => p != last).ToList();
        return phrases[random.Next(phrases.Count)];
    }
}
