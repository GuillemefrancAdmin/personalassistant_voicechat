using System.Globalization;
using System.Text;

namespace PersonalAssistant.VoiceChat.Core.Projects;

public enum ProjectNameReplyKind { Name, Cancel, Unrelated, Invalid }

public sealed record ProjectNameReply(ProjectNameReplyKind Kind, string? Name = null);

public sealed record PendingProjectNaming(string ConversationId, string Root);

public static class ProjectNaming
{
    private static readonly string[] CreatePrefixes =
    [
        "cree un projet",
        "creer un projet",
        "cree un nouveau projet",
        "creer un nouveau projet",
        "nouveau projet",
        "fais un projet",
        "je veux creer un projet",
        "je voudrais creer un projet",
    ];

    private static readonly string[] QuestionPrefixes =
    [
        "comment ", "pourquoi ", "qui ", "que ", "quoi ", "ou ", "quand ", "combien ",
        "est ce que ", "qu est ce que ", "peux tu ", "pourrais tu ",
    ];

    private static readonly string[] AssociatePrefixes =
    [
        "ajoute cette conversation",
        "ajouter cette conversation",
        "ajoute la conversation",
        "ajouter la conversation",
        "associe cette conversation",
        "associer cette conversation",
        "peux tu ajouter cette conversation",
        "peux tu ajouter la conversation",
        "je veux ajouter cette conversation",
    ];

    public static bool IsCreateRequest(string text)
    {
        var normalized = Normalize(text);
        return CreatePrefixes.Any(prefix => normalized.StartsWith(prefix, StringComparison.Ordinal));
    }

    public static ProjectNameReply ClassifyReply(string text)
    {
        var trimmed = text.Trim();
        var normalized = Normalize(trimmed);
        if (normalized is "annule" or "annuler" or "laisse tomber" or "abandonne" or "stop" or "cancel" or "non")
            return new(ProjectNameReplyKind.Cancel);
        if (trimmed.Contains('?') || IsCreateRequest(trimmed) || IsAssociationRequest(trimmed)
            || QuestionPrefixes.Any(prefix => normalized.StartsWith(prefix, StringComparison.Ordinal)))
            return new(ProjectNameReplyKind.Unrelated);
        return ProjectFolders.IsValidName(trimmed)
            ? new(ProjectNameReplyKind.Name, trimmed)
            : new(ProjectNameReplyKind.Invalid);
    }

    public static bool IsAssociationRequest(string text)
    {
        var normalized = Normalize(text);
        return AssociatePrefixes.Any(prefix => normalized.StartsWith(prefix, StringComparison.Ordinal));
    }

    public static ConversationProject? FindRequestedProject(string text, IReadOnlyList<ConversationProject> projects)
    {
        var normalized = Normalize(text);
        var matches = projects
            .Select(project => (Project: project, Name: Normalize(project.Name), Id: Normalize(project.Id)))
            .Where(item => normalized.Contains(item.Name, StringComparison.Ordinal)
                || normalized.Contains(item.Id, StringComparison.Ordinal))
            .OrderByDescending(item => Math.Max(item.Name.Length, item.Id.Length))
            .ToArray();
        if (matches.Length == 0) return null;
        var bestLength = Math.Max(matches[0].Name.Length, matches[0].Id.Length);
        var best = matches.Where(item => Math.Max(item.Name.Length, item.Id.Length) == bestLength).ToArray();
        return best.Length == 1 ? best[0].Project : null;
    }

    private static string Normalize(string text)
    {
        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var normalized = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                normalized.Append(character);
        return string.Join(' ', normalized.ToString().Normalize(NormalizationForm.FormC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
