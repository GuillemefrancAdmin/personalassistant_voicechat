namespace PersonalAssistant.VoiceChat.Core.Text;

/// <summary>The short introduction the assistant says when the app has started: it greets by the time of day, says its name
/// and that it waits for questions, so that the first reply identifies the person. The phrases come from
/// <c>STARTUP_GREETING_TEXT</c> (several, separated by « | »), never the same one twice in a row.</summary>
public static class StartupGreeting
{
    /// <summary>Replaced by « Bonjour » or « Bonsoir ».</summary>
    public const string HelloMark = "{bonjour}";
    /// <summary>Replaced by the assistant's name (<c>ASSISTANT_NAME</c>).</summary>
    public const string NameMark = "{nom}";

    /// <summary>The phrases used when the setting is empty. None asks a question.</summary>
    public static readonly IReadOnlyList<string> Templates =
    [
        "{bonjour}, je suis {nom}. J'attends tes questions.",
        "{bonjour} ! Ici {nom}, j'attends tes questions.",
        "{bonjour}, c'est {nom}. Je suis prêt pour tes questions.",
        "{bonjour} ! Moi, c'est {nom}. J'attends tes questions.",
        "{bonjour}, ici {nom}. Pose-moi tes questions quand tu veux.",
        "{bonjour} ! {nom} à ton écoute, j'attends tes questions.",
    ];

    /// <summary>The default value of <c>STARTUP_GREETING_TEXT</c>.</summary>
    public static readonly string DefaultText = string.Join(" | ", Templates);

    /// <summary>« Bonsoir » from 18 h to 4 h, « Bonjour » otherwise.</summary>
    public static string Hello(DateTime now) => now.Hour >= 18 || now.Hour < 4 ? "Bonsoir" : "Bonjour";

    /// <summary>The phrases of a setting value: separated by « | », blanks dropped; the defaults when none is left.</summary>
    public static IReadOnlyList<string> Parse(string? text)
    {
        var phrases = (text ?? "").Split('|').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        return phrases.Count > 0 ? phrases : Templates;
    }

    /// <summary>A phrase with « Bonjour » / « Bonsoir » and the name put in.</summary>
    public static string Fill(string template, string hello, string name) =>
        template.Replace(HelloMark, hello, StringComparison.OrdinalIgnoreCase).Replace(NameMark, name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The phrase for this launch: not <paramref name="last"/> (the previous launch's) when another one exists.</summary>
    public static string Pick(DateTime now, string? last, string name = "Georges", string? text = null, Random? random = null)
    {
        random ??= Random.Shared;
        var hello = Hello(now);
        var all = Parse(text).Select(t => Fill(t, hello, name)).Distinct().ToList();
        var phrases = all.Count > 1 ? all.Where(p => p != last).ToList() : all;
        return phrases[random.Next(phrases.Count)];
    }
}
