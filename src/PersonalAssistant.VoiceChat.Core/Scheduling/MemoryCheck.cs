using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>One question of the day, with the memory store it was answered from (a voice profile id, <c>guest</c>, or null for the
/// account's own store) and what the assistant had said just before it.</summary>
public sealed record DayExchange(string? Store, string Question, string? Answer, DateTimeOffset Time);

/// <summary>What the model proposed for one store, before the guards.</summary>
public sealed record ReviewProposal(IReadOnlyList<string> Add, IReadOnlyList<(string Id, string Reason)> Remove, string Comment);

/// <summary>What the check did for one store.</summary>
public sealed record StoreOutcome(string? Store, IReadOnlyList<string> Added, IReadOnlyList<string> Removed, string? Error);

/// <summary>The memory check's result: the French report and what changed.</summary>
public sealed record MemoryCheckResult(string Report, IReadOnlyList<StoreOutcome> Stores)
{
    public bool Failed => Stores.Count > 0 && Stores.All(s => s.Error is not null);
    public int Changes => Stores.Sum(s => s.Added.Count + s.Removed.Count);

    /// <summary>One spoken sentence (French) of what the check did: « j'ai vérifié la mémoire : une note ajoutée, deux retirées. ».</summary>
    public string Summary
    {
        get
        {
            if (Stores.Count == 0) return "je n'ai eu aucune conversation à relire.";
            if (Failed) return "je n'ai pas pu vérifier la mémoire.";
            var added = Stores.Sum(s => s.Added.Count);
            var removed = Stores.Sum(s => s.Removed.Count);
            if (added + removed == 0) return "j'ai vérifié la mémoire : tout était en ordre.";
            var parts = new List<string>();
            if (added > 0) parts.Add(added == 1 ? "une note ajoutée" : $"{added} notes ajoutées");
            if (removed > 0) parts.Add(removed == 1 ? "une note retirée" : $"{removed} notes retirées");
            return "j'ai vérifié la mémoire : " + string.Join(", ", parts) + ".";
        }
    }
}

/// <summary>The nightly memory check: rereads the day's conversations, asks the relay model what lasting facts are missing or wrong in
/// each person's memory, and fixes it. The model only proposes: removals are limited to the day's own notes, changes are capped, and
/// duplicates are dropped here in code. The report is written by the app from what was done.</summary>
public sealed class MemoryCheck(MemoryMaintenanceClient memory, LiteLlmClient llm, string model)
{
    public const int MaxChangesPerStore = 20;
    private const int MaxQuestionChars = 400;
    private const int MaxExchangesPerStore = 80;

    /// <summary>The questions asked on the local day <paramref name="day"/>, from every conversation but the one of the tasks. Questions from
    /// the control point and entries without a question are left out; a store is the entry's memory speaker (null: the account's own).</summary>
    public static IReadOnlyList<DayExchange> Collect(IEnumerable<SavedConversation> conversations, DateTime day, TimeZoneInfo zone, string tasksConversationId) =>
        [.. conversations.Where(c => c.Id != tasksConversationId)
            .SelectMany(c => c.Entries)
            .Where(e => e.Kind == SavedEntry.ExchangeKind && !e.FromControl && !string.IsNullOrWhiteSpace(e.Question)
                && TimeZoneInfo.ConvertTime(e.Time, zone).Date == day.Date)
            .OrderBy(e => e.Time)
            .Select(e => new DayExchange(e.Stats.Server?.MemorySpeaker, e.Question!.Trim(), e.Answer, e.Time))];

    // ---- text helpers

    /// <summary>A note's text reduced for comparing: no case, accents or punctuation, no leading « the user ».</summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        var words = builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var start = words.Length > 2 && words[0] == "the" && words[1] == "user" ? 2 : 0;
        return string.Join(' ', words.Skip(start));
    }

    /// <summary>The proposal in a model's reply (JSON, possibly inside a code fence), or null when it is not one.</summary>
    public static ReviewProposal? ParseProposal(string reply)
    {
        var start = reply.IndexOf('{');
        var end = reply.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            if (JsonNode.Parse(reply[start..(end + 1)]) is not JsonObject root) return null;
            var add = (root["add"] as JsonArray)?.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "")
                .Where(s => s.Length > 0).ToList() ?? [];
            var remove = new List<(string, string)>();
            if (root["remove"] is JsonArray array)
                foreach (var item in array.OfType<JsonObject>())
                    if (item["id"] is JsonValue idValue && idValue.TryGetValue<string>(out var id) && id.Length > 0)
                        remove.Add((id, item["reason"]?.ToString() ?? ""));
            return new ReviewProposal(add, remove, root["comment"]?.ToString() ?? "");
        }
        catch (JsonException) { return null; }
    }

    /// <summary>What may really be done from <paramref name="proposal"/>: only today's notes removed, added facts that are not already
    /// there (or repeated), at most <see cref="MaxChangesPerStore"/> changes in all, removals first.</summary>
    public static (IReadOnlyList<MemoryNote> Remove, IReadOnlyList<string> Add) Guard(
        ReviewProposal proposal, IReadOnlyList<MemoryNote> notes, string today)
    {
        var remove = new List<MemoryNote>();
        foreach (var (id, _) in proposal.Remove)
            if (notes.FirstOrDefault(n => n.Id == id && n.Date == today) is { } note && !remove.Contains(note) && remove.Count < MaxChangesPerStore)
                remove.Add(note);
        var known = notes.Where(n => !remove.Contains(n)).Select(n => Normalize(n.Text)).ToHashSet();
        var add = new List<string>();
        foreach (var fact in proposal.Add)
        {
            var key = Normalize(fact);
            if (key.Length == 0 || fact.Length > 500 || !known.Add(key)) continue;
            if (remove.Count + add.Count >= MaxChangesPerStore) break;
            add.Add(fact);
        }
        return (remove, add);
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    internal static string ReviewSystemPrompt => """
        Tu vérifies la mémoire à long terme d'un assistant vocal pour UNE personne. Tu reçois : les questions et phrases de cette personne aujourd'hui (avec, entre crochets, ce que l'assistant venait de dire), les notes enregistrées aujourd'hui (avec leur identifiant) et les notes plus anciennes (pour éviter les doublons).
        Une note est un fait durable sur la personne (identité, proches, santé, goûts, projets, habitudes, lieux), écrit seul et complet, à la troisième personne, en anglais, par exemple « The user's daughter is called Léa ».
        Ne note jamais : ce que dit l'assistant, une simple question (« quelle heure est-il »), une demande ponctuelle, une météo, un calcul, ni un fait incertain.
        Propose :
        - "add" : les faits durables dits aujourd'hui qui manquent dans les notes (ni d'aujourd'hui ni anciennes) ;
        - "remove" : les notes D'AUJOURD'HUI seulement qui sont fausses, qui ne sont pas un fait durable sur la personne, ou qui disent autre chose que ce qui a été dit (donne leur identifiant et la raison) ;
        - "comment" : une phrase courte.
        En cas de doute, ne change rien. Réponds uniquement par un objet JSON : {"add": ["…"], "remove": [{"id": "…", "reason": "…"}], "comment": "…"}
        """;

    internal static string ReviewInput(IReadOnlyList<DayExchange> exchanges, IReadOnlyList<MemoryNote> today, IReadOnlyList<MemoryNote> older)
    {
        var text = new StringBuilder("Questions et phrases d'aujourd'hui :\n");
        foreach (var e in exchanges.TakeLast(MaxExchangesPerStore))
            text.Append("- ").Append(Clip(e.Question, MaxQuestionChars)).AppendLine();
        text.AppendLine().AppendLine("Notes enregistrées aujourd'hui :");
        if (today.Count == 0) text.AppendLine("(aucune)");
        foreach (var n in today) text.Append("- [").Append(n.Id).Append("] ").AppendLine(n.Text);
        text.AppendLine().AppendLine("Notes plus anciennes :");
        if (older.Count == 0) text.AppendLine("(aucune)");
        foreach (var n in older.Take(200)) text.Append("- ").AppendLine(n.Text);
        return text.ToString();
    }

    // ---- the run

    /// <summary>Checks every store that had exchanges on <paramref name="day"/> and fixes it. A store that cannot be read or fixed is reported
    /// and the others go on. <paramref name="nameOf"/> gives a store's person name for the report.</summary>
    public async Task<MemoryCheckResult> RunAsync(IReadOnlyList<DayExchange> exchanges, DateTime day, Func<string?, string> nameOf, CancellationToken ct)
    {
        var today = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var outcomes = new List<StoreOutcome>();
        foreach (var group in exchanges.GroupBy(e => e.Store))
        {
            ct.ThrowIfCancellationRequested();
            outcomes.Add(await CheckStoreAsync(group.Key, [.. group], today, ct).ConfigureAwait(false));
        }
        return new MemoryCheckResult(Report(outcomes, nameOf), outcomes);
    }

    private async Task<StoreOutcome> CheckStoreAsync(string? store, IReadOnlyList<DayExchange> exchanges, string today, CancellationToken ct)
    {
        var added = new List<string>();
        var removed = new List<string>();
        try
        {
            var notes = await memory.ListAsync(store, ct).ConfigureAwait(false);
            var todays = notes.Where(n => n.Date == today).ToList();
            var older = notes.Where(n => n.Date != today).ToList();
            var payload = ChatPayloads.Text(model, ReviewSystemPrompt, ReviewInput(exchanges, todays, older), stream: false, maxTokens: 1200);
            payload["temperature"] = 0;
            payload["reasoning_effort"] = "none";
            var reply = await llm.CompleteAsync(payload, ct, new Dictionary<string, string> { [MemoryHeaders.Skip] = "1" }).ConfigureAwait(false);
            var proposal = ParseProposal(reply.Text) ?? throw new ModelException("Mémoire : la relecture n'a pas répondu en JSON.", failure: ModelFailure.BadReply);
            var (remove, add) = Guard(proposal, notes, today);
            foreach (var note in remove)
                if (await memory.DeleteAsync(store, note.Id, ct).ConfigureAwait(false)) removed.Add(note.Text);
            foreach (var fact in add)
                if (await memory.AddAsync(store, fact, ct).ConfigureAwait(false)) added.Add(fact);
            return new StoreOutcome(store, added, removed, null);
        }
        catch (Exception e) when (e is ModelException or HttpRequestException)
        {
            return new StoreOutcome(store, added, removed, e.Message);
        }
    }

    private static string Report(IReadOnlyList<StoreOutcome> outcomes, Func<string?, string> nameOf)
    {
        if (outcomes.Count == 0) return "Je n'ai pas eu de conversation à relire aujourd'hui : rien à vérifier.";
        var text = new StringBuilder("Vérification de la mémoire :");
        foreach (var o in outcomes)
        {
            text.Append("\n\n**").Append(nameOf(o.Store)).Append("**\n");
            if (o.Error is not null) text.Append("Échec : ").Append(o.Error).Append('\n');
            foreach (var fact in o.Added) text.Append("- ajouté : ").Append(fact).Append('\n');
            foreach (var fact in o.Removed) text.Append("- retiré : ").Append(fact).Append('\n');
            if (o.Error is null && o.Added.Count + o.Removed.Count == 0) text.Append("Rien à corriger.\n");
        }
        return text.ToString().TrimEnd();
    }
}
