using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>Requests about the notebooks that are not questions to a notebook.</summary>
public static partial class NotebookRequests
{
    /// <summary>A request to create a notebook (« Crée un nouveau carnet sur… », « Fais-moi un notebook… »): the usual answer
    /// handles it, where the proxy's tools create the notebook. Case and accents ignored. The verb comes first, at most
    /// four words before « carnet » / « notebook », and the request does not start by speaking of the user's notebooks.</summary>
    public static bool IsCreate(string question)
    {
        var plain = Plain(question);
        var m = CreateRequest().Match(plain);
        if (!m.Success) return false;
        var before = plain[..m.Index];
        return !before.Contains("mon carnet") && !before.Contains("mes carnets") && !before.Contains("mon notebook");
    }

    private static string Plain(string text) =>
        new string(text.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();

    [GeneratedRegex(@"\b(cree|creer|creez|creons|fais|faire|faites|ouvre|ouvrir|ouvrez|demarre|demarrer|commence|commencer|nouveau|nouvel|nouvelle)\b(?:[\s\-']+[\w']+){0,4}?[\s\-']+(carnet|notebook)s?\b")]
    private static partial Regex CreateRequest();
}
