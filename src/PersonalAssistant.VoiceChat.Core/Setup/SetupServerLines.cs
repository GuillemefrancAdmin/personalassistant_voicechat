using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.Core.Setup;

/// <summary>One service of the Serveur step: its name, how it is, and for a failure what to do.</summary>
public sealed record SetupServiceLine(string Id, string Name, string Status, string Text)
{
    public const string Ok = "ok";
    public const string Failed = "failed";
    public const string NotConfigured = "not_configured";
    public const string Checking = "checking";

    public string Glyph => Status switch { Ok => "✓", Failed => "✗", NotConfigured => "—", _ => "…" };

    /// <summary>What a screen reader says for the line: « Transcription : Ça marche ».</summary>
    public override string ToString() => $"{Name} : {Text}";
}

/// <summary>The checks of « Vérifications » as the four plain lines of the Serveur step: Modèle de réponse, Transcription,
/// Voix, Recherche web. A failure says what to do, through <see cref="FriendlyError"/>.</summary>
public static class SetupServerLines
{
    public const string Answer = "answer";
    public const string Transcription = "transcription";
    public const string Voice = "voice";
    public const string WebSearch = "web_search";

    private static readonly (string Id, string Name, string[] Checks)[] Services =
    [
        (Answer, "Modèle de réponse", [CheckIds.Relay, CheckIds.GemmaText]),
        (Transcription, "Transcription", [CheckIds.Whisper, CheckIds.GemmaAudio]),
        (Voice, "Voix", [CheckIds.Voice]),
        (WebSearch, "Recherche web", [CheckIds.WebSearch]),
    ];

    /// <summary>The lines while the checks run (or before any run).</summary>
    public static IReadOnlyList<SetupServiceLine> Checking() =>
        [.. Services.Select(s => new SetupServiceLine(s.Id, s.Name, SetupServiceLine.Checking, "Vérification en cours…"))];

    public static IReadOnlyList<SetupServiceLine> From(DiagnosticsRun run, IEnumerable<string>? secrets = null) =>
        [.. Services.Select(s => Line(s.Id, s.Name, s.Checks, run, secrets))];

    private static SetupServiceLine Line(string id, string name, string[] checks, DiagnosticsRun run, IEnumerable<string>? secrets)
    {
        // The first check that applies speaks for the service (relay before Gemma, Whisper before Gemma audio). The voice
        // check is one per voice ("voice <name>"): one that works is enough.
        int Rank(CheckStep st) => Array.FindIndex(checks, c => st.Id == c || st.Id.StartsWith(c + " ", StringComparison.Ordinal));
        var applying = run.Steps.Where(st => !st.Skipped && Rank(st) >= 0).GroupBy(Rank).OrderBy(g => g.Key).FirstOrDefault()?.ToList();
        // Nothing that applies in a finished run (skipped, or no such check at all): that service is not set up.
        if (applying is null) return new(id, name, SetupServiceLine.NotConfigured, "Non configuré.");
        if (applying.Any(st => st.Ok)) return new(id, name, SetupServiceLine.Ok, "Fonctionne.");
        var failed = applying[0];
        var e = FriendlyError.From(failed.Error ?? "", secrets);
        var hint = e.Hint.Length > 0 ? char.ToLowerInvariant(e.Hint[0]) + e.Hint[1..] : "";
        return new(id, name, SetupServiceLine.Failed, $"{e.Title} : {hint}");
    }
}
