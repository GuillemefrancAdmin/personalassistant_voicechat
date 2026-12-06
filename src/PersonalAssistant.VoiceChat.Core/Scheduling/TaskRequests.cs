using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>A task the assistant understood from a spoken request, before the person says « oui ».</summary>
public sealed record TaskProposal(string Name, string Instruction, TaskSchedule Schedule);

/// <summary>What reading a spoken request gave: a proposal to confirm, or a question to ask (the time was missing), or nothing (not a request
/// for a task).</summary>
public sealed record TaskRequestReading(TaskProposal? Proposal, string? Ask);

public enum Confirmation { Yes, No, Other }

/// <summary>Creating a task by voice: « Chaque soir à 22 h, résume-moi ma journée ». A cheap check tells which sentences may be such a request, the
/// relay model turns them into a task, the assistant repeats it, and « oui » creates it. The model only reads the sentence: the schedule is
/// checked by <see cref="TaskSchedule.Validate"/>, and nothing is created without the confirmation.</summary>
public static partial class TaskRequests
{
    [GeneratedRegex(@"\b(chaque|tous les|toutes les|tout les|tous mes|demain|ce soir|ce matin|cet après-midi|lundi|mardi|mercredi|jeudi|vendredi|samedi|dimanche|dans \w+ (minutes?|heures?|jours?)|à \d{1,2}\s?(h|heures?|:)\d{0,2}|rappelle[- ]moi|programme|planifie|chaque jour|quotidien|hebdomadaire)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Scheduled();

    [GeneratedRegex(@"^\W*(oui|ouais|yes|ok|okay|d'accord|dac|vas-y|allez|exact|exactement|c'est bon|c'est ça|parfait|bien sûr|tout à fait|affirmatif)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex YesPattern();

    [GeneratedRegex(@"^\W*(non|nan|no|annule|laisse tomber|laisse|oublie|pas du tout|surtout pas|stop|négatif)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoPattern();

    /// <summary>True when the sentence may ask for something at a time or on a schedule (the model decides afterwards).</summary>
    public static bool LooksScheduled(string question) => Scheduled().IsMatch(question);

    /// <summary>« oui », « non » or anything else, for the reply to « D'accord ? ».</summary>
    public static Confirmation Confirm(string reply) =>
        YesPattern().IsMatch(reply) ? Confirmation.Yes : NoPattern().IsMatch(reply) ? Confirmation.No : Confirmation.Other;

    /// <summary>« Je programme « Résumé de ma journée », chaque jour à 22 h. D'accord ? ».</summary>
    public static string Repeat(TaskProposal proposal) =>
        $"Je programme « {proposal.Name} », {proposal.Schedule.Describe()}. D'accord ?";

    public const string AskWhen = "Pour quand veux-tu que je le fasse ?";

    internal static string SystemPrompt(DateTime now) => $$"""
        Tu transformes une demande parlée en tâche programmée pour un assistant. Date et heure actuelles : {{now.ToString("dddd d MMMM yyyy HH:mm", CultureInfo.GetCultureInfo("fr-CA"))}}.
        Si la phrase ne demande PAS de faire quelque chose à une heure précise ou de façon répétée (une simple question, une demande tout de suite), réponds {"task": false}.
        Sinon réponds uniquement par un objet JSON :
        {"task": true, "name": "nom court", "instruction": "la phrase à exécuter à l'heure dite, sans l'heure, ex. « Résume-moi ma journée. »", "kind": "once" | "daily" | "weekdays" | "every_hours", "time": "HH:mm", "date": "yyyy-MM-dd" (once seulement), "days": ["mon","tue","wed","thu","fri","sat","sun"] (weekdays seulement), "hours": 1 à 24 (every_hours seulement), "missing": false}
        Si le jour ou l'heure n'est pas dit, mets "missing": true et laisse le reste vide. « Chaque soir » vaut 21:00 si aucune heure n'est dite, « chaque matin » 08:00.
        """;

    /// <summary>Reads <paramref name="question"/> with the relay model. Null when it is not a request for a task, or the model did not answer in JSON.</summary>
    public static async Task<TaskRequestReading?> ReadAsync(LiteLlmClient llm, string model, string question, DateTime now, CancellationToken ct)
    {
        var payload = ChatPayloads.Text(model, SystemPrompt(now), question, stream: false, maxTokens: 300);
        payload["temperature"] = 0;
        payload["reasoning_effort"] = "none";
        var reply = await llm.CompleteAsync(payload, ct, MemoryHeaders.StoreNothing).ConfigureAwait(false);
        return Parse(reply.Text);
    }

    /// <summary>The model's JSON as a reading; null when it is not a task or not valid.</summary>
    public static TaskRequestReading? Parse(string reply)
    {
        var start = reply.IndexOf('{');
        var end = reply.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        JsonObject? root;
        try { root = JsonNode.Parse(reply[start..(end + 1)]) as JsonObject; }
        catch (System.Text.Json.JsonException) { return null; }
        if (root is null || root["task"] is not JsonValue flag || !flag.TryGetValue<bool>(out var isTask) || !isTask) return null;
        if (root["missing"] is JsonValue missing && missing.TryGetValue<bool>(out var gap) && gap) return new TaskRequestReading(null, AskWhen);
        string? Text(string key) => root[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : null;
        var days = (root["days"] as JsonArray)?.Select(d => d?.ToString().Trim().ToLowerInvariant() ?? "").Where(d => d.Length > 0).ToList() ?? [];
        int? hours = root["hours"] is JsonValue h && h.TryGetValue<int>(out var n) ? n : null;
        var schedule = new TaskSchedule
        {
            Kind = Text("kind")?.ToLowerInvariant() ?? "", Time = Text("time") ?? "", Date = Text("date") is { Length: > 0 } d ? d : null, Days = days, Hours = hours,
        };
        var name = Text("name");
        var instruction = Text("instruction");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(instruction) || schedule.Validate() is not null) return new TaskRequestReading(null, AskWhen);
        return new TaskRequestReading(new TaskProposal(name, instruction, schedule), null);
    }
}
