using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Nudges;

/// <summary>A relance ready to say, and whether it was built from what the assistant knows of the user.</summary>
public sealed record NudgeText(string Text, bool FromMemory);

/// <summary>The words of a relance: cleaning what the model wrote, and the general invitations said when it has nothing to ask.</summary>
public static class NudgePhrases
{
    /// <summary>The most words a relance has.</summary>
    public const int MaxWords = 20;

    private static readonly Regex Tags = new(@"\[[^\]]{0,40}\]", RegexOptions.Compiled);
    // A relance that talks about the assistant's memory sounds like a database: refused, a general invitation is said.
    private static readonly Regex TalksAboutMemory = new(
        @"\b(m[ée]moire|souvenirs?|notes?|enregistr[ée]|ma base|mes donn[ée]es|d'apr[èe]s mes)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static string Plain(string text) => ContinuationFilter.Normalize(text);

    /// <summary>The relance in what the model wrote: its first sentence, without tags, markdown or quotation marks. Null when it
    /// is unusable: nothing to ask (« NONE »), empty, over <see cref="MaxWords"/> words, about the assistant's memory, or the
    /// same as one of <paramref name="recent"/>.</summary>
    public static string? Clean(string? raw, IReadOnlyList<string> recent)
    {
        var text = Tags.Replace(raw ?? "", " ").Replace("*", "").Replace("#", "").Replace("_", " ");
        text = Regex.Replace(text, @"\s+", " ").Trim().Trim('"', '«', '»', '“', '”', ' ');
        if (text.Length == 0 || string.Equals(Plain(text), "none", StringComparison.Ordinal)) return null;
        var first = Regex.Split(text, @"(?<=[.!?…])\s+").FirstOrDefault(s => s.Length > 0) ?? "";
        first = first.Trim().Trim('"', '«', '»', '“', '”', ' ');
        if (first.Length < 6) return null;
        if (first.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MaxWords) return null;
        if (TalksAboutMemory.IsMatch(first)) return null;
        var plain = Plain(first);
        if (recent.Any(r => Plain(r) == plain)) return null;
        return first;
    }

    /// <summary>A general invitation from <c>NUDGE_FALLBACK_TEXT</c>, never <paramref name="last"/> when another exists. With
    /// « Tutoyer » off and the original phrases, the « vous » version is used.</summary>
    public static string Fallback(AppSettings settings, string? last, Random? random = null, AssistantIdentity? identity = null)
    {
        identity ??= AssistantIdentity.Of(settings);
        var text = !identity.Tutoiement && settings.NudgeFallbackText == DefaultPrompts.NudgeFallback
            ? DefaultPrompts.NudgeFallbackVous
            : settings.NudgeFallbackText;
        var phrases = StartupGreeting.Parse(text, StartupGreeting.Parse(identity.Tutoiement ? DefaultPrompts.NudgeFallback : DefaultPrompts.NudgeFallbackVous));
        return StartupGreeting.Choose([.. phrases.Select(p => StartupGreeting.Fill(p, "", identity.Name))], last, random);
    }
}

/// <summary>Writes a relance: the relay model (<c>CONTINUE_MODEL</c>, the one the memory proxy serves) is given what it knows of the user (the whole profile, asked with
/// <see cref="MemoryHeaders.Profile"/>, and nothing stored from this request) and asked for one friendly question about it.
/// When the proxy gave no memory, the model says there is nothing to ask, it fails, or takes too long, a general invitation is
/// said instead. Never throws for a model failure.</summary>
public sealed class NudgeWriter(LiteLlmClient client, AppSettings settings, TimeSpan? timeout = null, Random? random = null,
    TimeProvider? time = null)
{
    /// <summary>How long the model has before the general invitation is said instead.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);

    private const int MaxTokens = 60;
    private const double Temperature = 0.9;
    // The search text for the profile request: the relance has no question of its own.
    private const string ProfileQuery = "What do you know about the user: their name, family, projects, interests and plans?";

    private TimeSpan Timeout => timeout ?? DefaultTimeout;
    // The clock for "how long the assistant has served this person"; null means the system clock.
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>The system prompt: <c>NUDGE_PROMPT</c> with the assistant's name, tu or vous, and the recent relances to avoid.</summary>
    internal string SystemPrompt(IReadOnlyList<string> recent, Persona? person = null)
    {
        var identity = person?.Assistant ?? AssistantIdentity.Of(settings);
        var name = identity.Name;
        var prompt = (settings.NudgePrompt.Trim().Length > 0 ? settings.NudgePrompt : DefaultPrompts.Nudge)
            .Replace("{nom}", name, StringComparison.OrdinalIgnoreCase);
        var parts = new List<string> { prompt, identity.Tutoiement ? DefaultPrompts.AddressTu : DefaultPrompts.AddressVous };
        if (settings.AssistantSexPrompt.Trim().Length > 0)
            parts.Add(settings.AssistantSexPrompt.Replace("{genre}", Sexes.Genre(identity.Sex)).Replace("{accord}", Sexes.Agreement(identity.Sex)));
        // Who the relance is for: their sex, card and how long the assistant has served them.
        if (SpeakerPrompts.About(person, settings, _time.GetUtcNow()) is { Length: > 0 } about) parts.Add(about);
        if (recent.Count > 0)
            parts.Add("Do not repeat or rephrase these earlier sentences: " + string.Join(" / ", recent.Select(r => $"\"{r}\"")));
        return string.Join(' ', parts);
    }

    /// <summary>A relance to say now. <paramref name="recent"/>: the last relances said (newest last), to avoid;
    /// <paramref name="lastFallback"/>: the general invitation said last, to avoid.</summary>
    public async Task<NudgeText> WriteAsync(IReadOnlyList<string> recent, string? lastFallback, CancellationToken ct, Persona? person = null)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Timeout);
            // The relay model: the proxy gives memories to it, not to Gemma (kept out of Mem0 for speed). Without it, no memory.
            var model = settings.RelayAvailable ? settings.ContinueModel : settings.LiteLlmModel;
            var payload = ChatPayloads.Text(model, SystemPrompt(recent, person), Conversation.SilenceMarker, stream: false, MaxTokens);
            payload["temperature"] = Temperature;
            if (settings.RelayAvailable && settings.ContinueReasoningEffort.Length > 0)
                payload["reasoning_effort"] = settings.ContinueReasoningEffort; // a thinking model would take seconds otherwise
            var headers = new Dictionary<string, string>
            {
                [MemoryHeaders.Readonly] = "1", // writing a relance stores nothing
                [MemoryHeaders.Profile] = "1",
                [MemoryHeaders.Query] = MemoryHeaders.EncodeQuery(ProfileQuery),
            };
            MemoryHeaders.AddSpeaker(headers, person?.Id); // the relance is about the active person's own memories
            var r = await client.CompleteAsync(payload, limit.Token, headers).ConfigureAwait(false);
            // Without a memory the model would only invent: the general invitation is the honest one.
            if (r.Memories is { Count: > 0 } && NudgePhrases.Clean(r.Text, recent) is { } text)
                return new NudgeText(text, FromMemory: true);
        }
        catch (Exception e) when (e is ModelException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            // Failure or timeout: fall through to the general invitation.
        }
        return new NudgeText(NudgePhrases.Fallback(settings, lastFallback, random, person?.Assistant), FromMemory: false);
    }
}
