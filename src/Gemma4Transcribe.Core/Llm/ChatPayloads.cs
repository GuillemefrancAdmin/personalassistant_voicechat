using System.Text.Json.Nodes;

namespace Gemma4Transcribe.Core.Llm;

/// <summary>Chat-completions request bodies, identical to the former Python server's.</summary>
public static class ChatPayloads
{
    public const int AudioMaxTokens = 500;
    public const int TextMaxTokens = 2000; // room for a long story
    public const int OpenerMaxTokens = 100; // the opener is one or two sentences
    public const int ContinuationMaxTokens = 3000; // thinking + a possibly long answer
    public const string ContinueUserMessage = "Continue ta réponse là où elle s'arrête.";

    /// <summary>Audio + prompt in one user message (transcription, or answer from the audio).
    /// <paramref name="temperature"/> is sent for transcriptions only (null = not sent).</summary>
    public static JsonObject Audio(string model, string wavBase64, string prompt, bool stream, double? temperature = null)
    {
        var p = new JsonObject
        {
            ["model"] = model,
            ["stream"] = stream,
            ["max_tokens"] = AudioMaxTokens,
        };
        if (temperature is { } t) p["temperature"] = t;
        p["messages"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["content"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "input_audio",
                    ["input_audio"] = new JsonObject { ["data"] = wavBase64, ["format"] = "wav" },
                },
                new JsonObject { ["type"] = "text", ["text"] = prompt }),
        });
        return p;
    }

    /// <summary>System prompt + the transcribed question as the user message.</summary>
    public static JsonObject Text(string model, string system, string text, bool stream, int maxTokens = TextMaxTokens) => new()
    {
        ["model"] = model,
        ["stream"] = stream,
        ["max_tokens"] = maxTokens,
        ["messages"] = new JsonArray(
            new JsonObject { ["role"] = "system", ["content"] = system },
            new JsonObject { ["role"] = "user", ["content"] = text }),
    };

    /// <summary>Relay: the stronger model continues the spoken opener.</summary>
    public static JsonObject Continuation(string model, string system, string question, string opener, string reasoningEffort)
    {
        var p = new JsonObject
        {
            ["model"] = model,
            ["stream"] = true,
            ["max_tokens"] = ContinuationMaxTokens,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = question },
                new JsonObject { ["role"] = "assistant", ["content"] = opener },
                new JsonObject { ["role"] = "user", ["content"] = ContinueUserMessage }),
        };
        if (reasoningEffort.Length > 0) p["reasoning_effort"] = reasoningEffort;
        return p;
    }

    /// <summary>Asks for token counts in the last stream chunk.</summary>
    public static JsonObject WithUsage(JsonObject payload)
    {
        payload["stream_options"] = new JsonObject { ["include_usage"] = true };
        return payload;
    }
}
