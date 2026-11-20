using System.Buffers.Binary;
using PersonalAssistant.VoiceChat.Core.Audio;
using SherpaOnnx;

namespace PersonalAssistant.VoiceChat.Core.Speakers;

/// <summary>A voice print: an L2-normalised vector, and how much speech it was computed from.</summary>
public sealed record SpeakerEmbedding(float[] Vector, double SpeechMs);

/// <summary>Turns a 16 kHz mono WAV into a voice print. An interface so tests can use a fake.</summary>
public interface ISpeakerEmbedder
{
    /// <summary>Length of the vectors this embedder produces.</summary>
    int Dim { get; }
    /// <summary>File name of the model, stored in the profile file.</summary>
    string ModelName { get; }
    SpeakerEmbedding Embed(byte[] wav);
}

/// <summary>The audio handed to the model: silence trimmed, at most <see cref="MaxSpeechS"/> seconds.</summary>
public static class SpeakerAudio
{
    public const int SampleRate = Resampler.ModelSampleRate;
    public const double MaxSpeechS = 10;

    /// <summary>Samples of a 16-bit PCM mono WAV (the 44-byte header, or any RIFF layout with a data chunk).</summary>
    public static float[] Decode(byte[] wav)
    {
        var start = 44;
        for (var i = 12; i + 8 <= wav.Length;)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(i + 4));
            if (wav[i] == (byte)'d' && wav[i + 1] == (byte)'a' && wav[i + 2] == (byte)'t' && wav[i + 3] == (byte)'a')
            {
                start = i + 8;
                break;
            }
            if (size < 0) break;
            i += 8 + size + (size & 1);
        }
        var n = Math.Max(wav.Length - start, 0) / 2;
        var samples = new float[n];
        for (var i = 0; i < n; i++)
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(start + i * 2)) / 32768f;
        return samples;
    }

    /// <summary>Trims leading and trailing silence (the rule used by playback, with no margin) and keeps
    /// the first <see cref="MaxSpeechS"/> seconds. <c>SpeechMs</c> is the length after trimming and cutting;
    /// a recording that is all silence has 0.</summary>
    public static (float[] Samples, double SpeechMs) Prepare(byte[] wav)
    {
        var data = Decode(wav);
        var trimmed = AudioDsp.TrimSilence(data, SampleRate, startMarginS: 0, endMarginS: 0);
        // TrimSilence hands back an all-silent clip unchanged; for us that is no speech.
        if (trimmed.All(s => Math.Abs(s) < 0.01f)) trimmed = [];
        var max = (int)(MaxSpeechS * SampleRate);
        if (trimmed.Length > max) trimmed = trimmed[..max];
        return (trimmed, Math.Round(trimmed.Length * 1000.0 / SampleRate, 1));
    }
}

/// <summary>sherpa-onnx speaker-embedding model, run on the CPU. Loaded on first use. Safe to call from
/// several threads (calls are serialised).</summary>
public sealed class SpeakerEmbedder : ISpeakerEmbedder, IDisposable
{
    private readonly string _modelPath;
    private readonly object _lock = new();
    private SpeakerEmbeddingExtractor? _extractor;

    public SpeakerEmbedder(string modelPath)
    {
        _modelPath = modelPath;
        ModelName = Path.GetFileName(modelPath);
    }

    public string ModelName { get; }

    /// <summary>Loads the model now, so the first recording doesn't pay for it. Throws if it can't load.</summary>
    public void Load()
    {
        lock (_lock) Extractor();
    }

    public int Dim
    {
        get { lock (_lock) return Extractor().Dim; }
    }

    public SpeakerEmbedding Embed(byte[] wav)
    {
        var (samples, speechMs) = SpeakerAudio.Prepare(wav);
        if (samples.Length == 0) return new SpeakerEmbedding([], 0);
        lock (_lock)
        {
            var ex = Extractor();
            using var stream = ex.CreateStream();
            stream.AcceptWaveform(SpeakerAudio.SampleRate, samples);
            stream.InputFinished();
            return new SpeakerEmbedding(VectorMath.Normalize(ex.Compute(stream)), speechMs);
        }
    }

    private SpeakerEmbeddingExtractor Extractor()
    {
        if (_extractor is not null) return _extractor;
        if (!File.Exists(_modelPath)) throw new FileNotFoundException($"Speaker model not found: {_modelPath}", _modelPath);
        var config = new SpeakerEmbeddingExtractorConfig { Model = _modelPath, NumThreads = 1 };
        return _extractor = new SpeakerEmbeddingExtractor(config);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _extractor?.Dispose();
            _extractor = null;
        }
    }
}

public static class VectorMath
{
    public static float[] Normalize(float[] v)
    {
        double sum = 0;
        foreach (var x in v) sum += (double)x * x;
        var norm = Math.Sqrt(sum);
        if (norm == 0) return v;
        var result = new float[v.Length];
        for (var i = 0; i < v.Length; i++) result[i] = (float)(v[i] / norm);
        return result;
    }

    public static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return 0;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            na += (double)a[i] * a[i];
            nb += (double)b[i] * b[i];
        }
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }
}
