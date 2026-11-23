using System.Diagnostics;
using System.Text.Json;
using Vosk;

namespace PersonalAssistant.VoiceChat.Core.Commands;

/// <summary>Recognizes the command phrases with Vosk's small French model, restricted to a grammar of those phrases plus
/// "[unk]": out-of-grammar speech comes back as "[unk]" instead of the closest command. The model loads once in the
/// background (about 1 s); each recording gets its own recognizer (about 20–100 ms for 3 s of audio).</summary>
public sealed class VoskCommandRecognizer : ICommandRecognizer, IDisposable
{
    public const int SampleRate = 16000;
    private readonly Lazy<(Model? Model, string? Error)> _model;
    private readonly string _grammar;

    public VoskCommandRecognizer(string modelPath, IEnumerable<string>? phrases = null)
    {
        _grammar = JsonSerializer.Serialize((phrases ?? VoiceCommands.GrammarPhrases).Append(VoiceCommands.Unknown).ToArray());
        _model = new(() => Load(modelPath), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Loads the model now (startup, in the background); returns why it cannot be used, or null.</summary>
    public string? Warm() => _model.Value.Error;

    public string? Unavailable => _model.Value.Error;

    private static (Model?, string?) Load(string path)
    {
        if (!Directory.Exists(Path.Combine(path, "am")))
            return (null, $@"modèle de commandes introuvable ({path}) : lance deploy\command-model\download.ps1");
        try
        {
            Vosk.Vosk.SetLogLevel(-1);
            return (new Model(path), null);
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or IOException or InvalidOperationException
                                       or ArgumentException or EntryPointNotFoundException)
        {
            Trace.WriteLine($"[commands] model load failed: {e}");
            return (null, $"modèle de commandes illisible : {e.Message}");
        }
    }

    public IReadOnlyList<RecognizedWord> Recognize(ReadOnlySpan<float> samples16k)
    {
        if (_model.Value.Model is not { } model || samples16k.Length == 0) return [];
        var pcm = new short[samples16k.Length];
        for (var i = 0; i < pcm.Length; i++) pcm[i] = (short)Math.Clamp(samples16k[i] * 32767f, short.MinValue, short.MaxValue);
        using var rec = new VoskRecognizer(model, SampleRate, _grammar);
        rec.SetWords(true);
        rec.AcceptWaveform(pcm, pcm.Length);
        return Parse(rec.FinalResult());
    }

    /// <summary>Vosk's final result: {"result":[{"word":"pause","conf":0.97,...}],"text":"pause"}.</summary>
    internal static IReadOnlyList<RecognizedWord> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array) return [];
        var words = new List<RecognizedWord>();
        foreach (var w in result.EnumerateArray())
            if (w.TryGetProperty("word", out var word) && word.GetString() is { Length: > 0 } text)
                words.Add(new RecognizedWord(text, w.TryGetProperty("conf", out var c) && c.TryGetDouble(out var conf) ? conf : 0));
        return words;
    }

    public void Dispose()
    {
        if (_model.IsValueCreated) _model.Value.Model?.Dispose();
    }
}
