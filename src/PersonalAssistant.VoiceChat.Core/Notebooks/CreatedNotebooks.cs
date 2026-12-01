using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>A notebook the proxy created while answering (the model used its NotebookLM tools).</summary>
public sealed record CreatedNotebook(string Id, string Title, string? Url = null);

/// <summary>The proxy's report of the notebooks it created during an answer: the <c>X-NotebookLM-Created</c> response
/// header, or a <c>notebooklm_created</c> field in a stream chunk (a notebook created while the answer streams is only
/// known after the headers went out). Both hold JSON <c>[{"id", "title", "url"?}]</c>, percent-encoded UTF-8 in the
/// header; the stream field may also be the array itself.</summary>
public static class CreatedNotebooks
{
    public const string Header = "X-NotebookLM-Created";
    public const string StreamField = "notebooklm_created";

    /// <summary>The notebooks in a header value (percent-encoded or plain JSON). A malformed value gives none, logged;
    /// entries without an id or a title are skipped.</summary>
    public static IReadOnlyList<CreatedNotebook> Parse(string? value)
    {
        var raw = value?.Trim() ?? "";
        if (raw.Length == 0) return [];
        try
        {
            var text = raw.StartsWith('[') || raw.StartsWith('{') ? raw : Uri.UnescapeDataString(raw);
            return FromNode(JsonNode.Parse(text));
        }
        catch (Exception e) when (e is JsonException or UriFormatException)
        {
            Trace.WriteLine($"[Notebooks] bad created-notebook report: {(raw.Length > 200 ? raw[..200] : raw)}");
            return [];
        }
    }

    /// <summary>The notebooks in a stream chunk's field: the array, or a string holding it.</summary>
    public static IReadOnlyList<CreatedNotebook> FromElement(JsonElement field) => field.ValueKind switch
    {
        JsonValueKind.String => Parse(field.GetString()),
        JsonValueKind.Array or JsonValueKind.Object => Parse(field.GetRawText()),
        _ => [],
    };

    private static IReadOnlyList<CreatedNotebook> FromNode(JsonNode? node)
    {
        IEnumerable<JsonNode?> items = node switch
        {
            JsonArray a => a,
            JsonObject o => [o],
            _ => [],
        };
        var list = new List<CreatedNotebook>();
        foreach (var item in items.OfType<JsonObject>())
        {
            var id = Str(item, "id");
            var title = Str(item, "title");
            if (id is null || title is null) continue;
            list.Add(new CreatedNotebook(id, title, Str(item, "url")));
        }
        if (list.Count == 0 && node is not JsonArray { Count: 0 })
            Trace.WriteLine("[Notebooks] created-notebook report without a usable notebook");
        return list;
    }

    private static string? Str(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;
}

/// <summary>The NotebookLM address of a notebook: only <c>https://notebooklm.google.com</c> addresses are ever opened.</summary>
public static class NotebookLinks
{
    public const string Host = "notebooklm.google.com";

    /// <summary>The reported address when it is https on NotebookLM's host, else the notebook's page from its id; null
    /// when neither is usable.</summary>
    public static string? Address(string? id, string? url)
    {
        if (Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
            && u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) && u.UserInfo.Length == 0 && u.IsDefaultPort)
            return u.AbsoluteUri;
        var key = id?.Trim() ?? "";
        return key.Length == 0 ? null : $"https://{Host}/notebook/{Uri.EscapeDataString(key)}";
    }
}

/// <summary>Opens a notebook's NotebookLM page in Google Chrome, or in the default browser when Chrome is not installed.
/// Nothing from the report reaches the command line but the checked address.</summary>
public sealed class NotebookOpener(Func<string?> findChrome, Action<ProcessStartInfo> start)
{
    /// <summary>The address opened and whether Chrome opened it; null when the notebook has no usable address.</summary>
    public (string Address, bool Chrome)? Open(string? id, string? url)
    {
        if (NotebookLinks.Address(id, url) is not { } address) return null;
        if (findChrome() is { Length: > 0 } chrome)
        {
            var info = new ProcessStartInfo(chrome) { UseShellExecute = false };
            info.ArgumentList.Add(address);
            start(info);
            return (address, true);
        }
        start(new ProcessStartInfo(address) { UseShellExecute = true });
        return (address, false);
    }
}
