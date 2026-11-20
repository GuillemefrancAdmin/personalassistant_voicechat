using System.Diagnostics;

namespace PersonalAssistant.VoiceChat.Core.Speakers;

/// <summary>Outcome of identifying a recording. <c>Id</c>/<c>Name</c> are set only when the best score reached
/// the threshold. <c>Score</c> is the best similarity, even when it was too low. <c>Skipped</c> is "short" or
/// "no-profiles" when no identification ran; <c>Error</c> says why recognition is unavailable or failed.</summary>
public sealed record SpeakerResult(string? Id, string? Name, double? Score, double Ms, string? Skipped = null, string? Error = null)
{
    public bool Known => Id is not null;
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
            return bestScore >= Threshold
                ? new SpeakerResult(best!.Id, best.Name, rounded, Ms())
                : new SpeakerResult(null, null, rounded, Ms());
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
}
