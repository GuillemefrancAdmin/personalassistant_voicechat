using System.Diagnostics;

namespace PersonalAssistant.VoiceChat.Core.Speakers;

/// <summary>Outcome of identifying a recording. <c>Id</c>/<c>Name</c> are set only when the best score reached
/// the threshold. <c>Score</c> is the best similarity, even when it was too low. <c>Skipped</c> is "short" or
/// "no-profiles" when no identification ran; <c>Error</c> says why recognition is unavailable or failed.</summary>
public sealed record SpeakerResult(string? Id, string? Name, double? Score, double Ms, string? Skipped = null, string? Error = null)
{
    public bool Known => Id is not null;

    /// <summary>The recording's voice print, when one was computed. Kept in memory only: never in stats, logs or the
    /// control point.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public float[]? Embedding { get; init; }

    /// <summary>The speech the print was computed from, in ms (0 when none was).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double SpeechMs { get; init; }
}

/// <summary>What recognition runs on: the model, the profiles, or why neither is usable.</summary>
public readonly record struct SpeakerComponents(ISpeakerEmbedder? Embedder, SpeakerProfileStore? Store, string? Unavailable);

/// <summary>Result of an enrolment: the new profile, or the (1-based) numbers of the recordings that held
/// too little speech, in which case nothing was saved.</summary>
public sealed record EnrollResult(SpeakerProfile? Profile, IReadOnlyList<int> TooShort);

/// <summary>Compares a recording with the profiles (cosine similarity) and enrols new voices.</summary>
public sealed class SpeakerIdentifier : IDisposable
{
    public const int EnrollmentRecordings = 3;
    public const int EnrollmentMinSpeechMs = 2000;

    /// <summary>Speech needed, in all, to make a profile from what the person said in the conversation.</summary>
    public const int ConversationMinSpeechMs = 3000;
    /// <summary>A conversation profile is refined only from a recognition this far above the threshold…</summary>
    public const double RefineMargin = 0.2;
    /// <summary>…holding at least this much speech…</summary>
    public const int RefineMinSpeechMs = 2000;
    /// <summary>…until its print counts this many recordings.</summary>
    public const int RefineMaxSamples = 10;

    private readonly Lazy<SpeakerComponents> _loaded;

    /// <param name="embedder">Null when the model could not be loaded.</param>
    /// <param name="store">Null when the profile file could not be opened.</param>
    /// <param name="unavailable">Why recognition is unavailable, shown in the stats.</param>
    public SpeakerIdentifier(ISpeakerEmbedder? embedder, SpeakerProfileStore? store, double threshold, int minAudioMs,
        string? unavailable = null)
        : this(() => new SpeakerComponents(embedder, store, unavailable), threshold, minAudioMs)
    {
    }

    /// <summary>The model and the profile file are loaded by <paramref name="loader"/> on first use (or by
    /// <see cref="Preload"/>), once. The loader must not throw (see <see cref="SpeakerRecognition.Load"/>).</summary>
    public SpeakerIdentifier(Func<SpeakerComponents> loader, double threshold, int minAudioMs)
    {
        _loaded = new Lazy<SpeakerComponents>(loader, LazyThreadSafetyMode.ExecutionAndPublication);
        Threshold = threshold;
        MinAudioMs = minAudioMs;
    }

    private ISpeakerEmbedder? Embedder => _loaded.Value.Embedder;
    private string? UnavailableText => _loaded.Value.Unavailable;

    public double Threshold { get; }
    public int MinAudioMs { get; }
    public bool Available => Embedder is not null && Store is not null;
    public SpeakerProfileStore? Store => _loaded.Value.Store;

    /// <summary>Why recognition is unavailable (model missing or failing to load), or null.</summary>
    public string? UnavailableReason => Available ? null : UnavailableText ?? "indisponible";

    /// <summary>Frees the speaker model (onnxruntime allows one at a time per process).</summary>
    public void Dispose()
    {
        if (_loaded.IsValueCreated && _loaded.Value.Embedder is IDisposable embedder) embedder.Dispose();
    }

    /// <summary>Loads the model and the profile file now, so the first recording doesn't pay for it.</summary>
    public void Preload() => _ = _loaded.Value;

    /// <summary>True when there is something to identify against.</summary>
    public bool HasProfiles => Store is { Profiles.Count: > 0 };

    public SpeakerResult Identify(byte[] wav)
    {
        var t0 = Stopwatch.GetTimestamp();
        double Ms() => Math.Round(Stopwatch.GetElapsedTime(t0).TotalMilliseconds, 1);
        var embedderInUse = Embedder;
        var store = Store;
        if (embedderInUse is null || store is null)
            return new SpeakerResult(null, null, null, Ms(), Error: UnavailableReason);
        if (store.IgnoredReason is { } reason)
            return new SpeakerResult(null, null, null, Ms(), Error: reason);
        var profiles = store.Profiles;
        if (profiles.Count == 0) return new SpeakerResult(null, null, null, Ms(), Skipped: "no-profiles");
        try
        {
            if (SpeakerAudio.Prepare(wav).SpeechMs < MinAudioMs)
                return new SpeakerResult(null, null, null, Ms(), Skipped: "short");
            var embedding = embedderInUse.Embed(wav);
            if (embedding.Vector.Length == 0) return new SpeakerResult(null, null, null, Ms(), Skipped: "short");
            SpeakerProfile? best = null;
            var bestScore = double.NegativeInfinity;
            foreach (var p in profiles)
            {
                var score = VectorMath.Cosine(embedding.Vector, p.Embedding);
                if (score > bestScore) (best, bestScore) = (p, score);
            }
            var rounded = Math.Round(bestScore, 3);
            return (bestScore >= Threshold
                ? new SpeakerResult(best!.Id, best.Name, rounded, Ms())
                : new SpeakerResult(null, null, rounded, Ms())) with { Embedding = embedding.Vector, SpeechMs = embedding.SpeechMs };
        }
        catch (Exception e)
        {
            return new SpeakerResult(null, null, null, Ms(), Error: e.Message);
        }
    }

    /// <summary>Makes a profile from three recordings of the person. Each needs at least
    /// <see cref="EnrollmentMinSpeechMs"/> of speech, otherwise nothing is saved and the numbers of those
    /// recordings (starting at 1) are returned. The voice print is the normalised mean of the three vectors.</summary>
    public EnrollResult Enroll(string name, IReadOnlyList<byte[]> recordings)
    {
        var embedderInUse = Embedder;
        var store = Store;
        if (embedderInUse is null || store is null)
            throw new InvalidOperationException(UnavailableReason ?? "La reconnaissance vocale n'est pas disponible.");
        if (recordings.Count != EnrollmentRecordings)
            throw new ArgumentException($"{EnrollmentRecordings} recordings are needed.", nameof(recordings));
        var clean = SpeakerProfileStore.CleanName(name);
        if (store.Profiles.Any(p => SpeakerProfileStore.NameKey(p.Name) == SpeakerProfileStore.NameKey(clean)))
            throw new SpeakerProfileException(ProfileError.DuplicateName, $"Le prénom « {clean} » est déjà utilisé.");

        var tooShort = new List<int>();
        for (var i = 0; i < recordings.Count; i++)
            if (SpeakerAudio.Prepare(recordings[i]).SpeechMs < EnrollmentMinSpeechMs) tooShort.Add(i + 1);
        if (tooShort.Count > 0) return new EnrollResult(null, tooShort);

        var vectors = recordings.Select(r => embedderInUse.Embed(r).Vector).ToList();
        var mean = new float[vectors[0].Length];
        foreach (var v in vectors)
            for (var i = 0; i < mean.Length; i++) mean[i] += v[i] / vectors.Count;
        return new EnrollResult(store.Add(clean, VectorMath.Normalize(mean), recordings.Count), []);
    }

    /// <summary>The voice print of a recording, or null when recognition is unavailable or the recording holds less
    /// speech than <paramref name="minSpeechMs"/> (default: <see cref="MinAudioMs"/>). Never throws.</summary>
    public SpeakerEmbedding? Embed(byte[] wav, double? minSpeechMs = null)
    {
        var embedderInUse = Embedder;
        if (embedderInUse is null) return null;
        try
        {
            if (SpeakerAudio.Prepare(wav).SpeechMs < (minSpeechMs ?? MinAudioMs)) return null;
            var e = embedderInUse.Embed(wav);
            return e.Vector.Length == 0 ? null : e;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Makes a profile from voice prints of what the person said in the conversation (any number, any
    /// length). The print is their speech-weighted, normalised mean, and the profile is marked as made from the
    /// conversation, so later recognitions refine it. Throws <see cref="SpeakerProfileException"/> for a name the
    /// profiles refuse, <see cref="InvalidOperationException"/> when there is less than
    /// <paramref name="minTotalSpeechMs"/> of speech in all or recognition is unavailable.</summary>
    public SpeakerProfile EnrollFrom(string name, IReadOnlyList<SpeakerEmbedding> prints, int minTotalSpeechMs = ConversationMinSpeechMs)
    {
        var store = Store ?? throw new InvalidOperationException(UnavailableReason ?? "La reconnaissance vocale n'est pas disponible.");
        var clean = SpeakerProfileStore.CleanName(name);
        if (store.Profiles.Any(p => SpeakerProfileStore.NameKey(p.Name) == SpeakerProfileStore.NameKey(clean)))
            throw new SpeakerProfileException(ProfileError.DuplicateName, $"Le prénom « {clean} » est déjà utilisé.");
        var total = prints.Sum(p => p.SpeechMs);
        if (prints.Count == 0 || total < minTotalSpeechMs)
            throw new InvalidOperationException($"Pas assez de parole ({total / 1000:0.0} s sur {minTotalSpeechMs / 1000.0:0.0} s).");
        var mean = new float[prints[0].Vector.Length];
        foreach (var p in prints)
            for (var i = 0; i < mean.Length; i++) mean[i] += (float)(p.Vector[i] * p.SpeechMs / total);
        return store.Add(clean, VectorMath.Normalize(mean), prints.Count, SpeakerProfile.ConversationSource);
    }

    /// <summary>Whether a recognition should refine the recognised profile: it was made from the conversation, the
    /// match is clear, the recording long enough, and the print not yet full.</summary>
    public bool ShouldRefine(SpeakerResult result)
    {
        if (!result.Known || result.Embedding is null || result.Score is not { } score) return false;
        if (score < Threshold + RefineMargin || result.SpeechMs < RefineMinSpeechMs) return false;
        var profile = Store?.Profiles.FirstOrDefault(p => p.Id == result.Id);
        return profile is { Source: SpeakerProfile.ConversationSource } && profile.Samples < RefineMaxSamples;
    }

    /// <summary>Refines the recognised profile with this recording's print when <see cref="ShouldRefine"/> allows it.
    /// Returns the updated profile, or null when nothing changed.</summary>
    public SpeakerProfile? Refine(SpeakerResult result) =>
        ShouldRefine(result) ? Store!.Refine(result.Id!, result.Embedding!, RefineMaxSamples) : null;
}
