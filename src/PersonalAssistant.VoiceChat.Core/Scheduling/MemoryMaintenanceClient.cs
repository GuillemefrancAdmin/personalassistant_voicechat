using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>A note in a person's long-term memory.</summary>
public sealed record MemoryNote(string Id, string Text, string Date);

/// <summary>Reads and changes one person's long-term memory through LiteLLM (<c>X-Mem0-Maintain</c>): the proxy answers with JSON
/// without calling a model and stores nothing from the request. The store is the one the speaker header names (a voice profile id,
/// <see cref="MemoryHeaders.GuestSpeaker"/>, or none for the account's own store).</summary>
public sealed class MemoryMaintenanceClient(LiteLlmClient llm, string model)
{
    private async Task<JsonObject> CallAsync(string op, string? speaker, JsonObject argument, CancellationToken ct)
    {
        var headers = new Dictionary<string, string> { [MemoryHeaders.Maintain] = op };
        MemoryHeaders.AddSpeaker(headers, speaker);
        var payload = ChatPayloads.Text(model, "Memory maintenance.", argument.ToJsonString(), stream: false, maxTokens: 16);
        var result = await llm.CompleteAsync(payload, ct, headers).ConfigureAwait(false);
        JsonObject? answer;
        try { answer = JsonNode.Parse(result.Text) as JsonObject; }
        catch (JsonException) { answer = null; }
        if (answer is null) throw new ModelException($"Mémoire : réponse inattendue du proxy ({op}).", failure: ModelFailure.BadReply);
        if (answer["error"]?.GetValue<string>() is { } error) throw new ModelException($"Mémoire : {op} refusé ({error}).", failure: ModelFailure.BadReply);
        return answer;
    }

    /// <summary>Every note of the store, newest first as the proxy gives them.</summary>
    public async Task<IReadOnlyList<MemoryNote>> ListAsync(string? speaker, CancellationToken ct)
    {
        var answer = await CallAsync("list", speaker, [], ct).ConfigureAwait(false);
        var notes = new List<MemoryNote>();
        if (answer["notes"] is JsonArray array)
            foreach (var item in array.OfType<JsonObject>())
                if (item["id"]?.GetValue<string>() is { Length: > 0 } id && item["text"]?.GetValue<string>() is { Length: > 0 } text)
                    notes.Add(new MemoryNote(id, text, item["date"]?.GetValue<string>() ?? ""));
        return notes;
    }

    /// <summary>Adds a note word for word (nothing is extracted). False when the store already had it.</summary>
    public async Task<bool> AddAsync(string? speaker, string text, CancellationToken ct)
    {
        var answer = await CallAsync("add", speaker, new JsonObject { ["text"] = text }, ct).ConfigureAwait(false);
        return answer["added"]?.GetValue<bool>() ?? false;
    }

    /// <summary>Deletes a note of this store. False when the id is not in it.</summary>
    public async Task<bool> DeleteAsync(string? speaker, string id, CancellationToken ct)
    {
        var answer = await CallAsync("delete", speaker, new JsonObject { ["id"] = id }, ct).ConfigureAwait(false);
        return answer["deleted"]?.GetValue<bool>() ?? false;
    }
}
