using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PersonalAssistant.VoiceChat.Core.Speakers;

/// <summary>One recognised person: a first name and a voice print (no audio).</summary>
public sealed record SpeakerProfile(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("embedding")] float[] Embedding,
    [property: JsonPropertyName("samples")] int Samples,
    [property: JsonPropertyName("created")] DateTimeOffset Created,
    [property: JsonPropertyName("source")] [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Source = null)
{
    /// <summary><see cref="Source"/> of a profile made from what the person said in the conversation (its print is
    /// refined by later recognitions). Null: made from the three enrolment sentences.</summary>
    public const string ConversationSource = "conversation";
}

public enum ProfileError { EmptyName, NameTooLong, DuplicateName, NotFound, ModelMismatch }

public sealed class SpeakerProfileException(ProfileError error, string message) : Exception(message)
{
    public ProfileError Error { get; } = error;
}

/// <summary>The profile file shared by both apps (design decision 2): a JSON document with the model's
/// file name, the vector length and the profiles. Writes are atomic. Safe to call from several threads.</summary>
public sealed class SpeakerProfileStore
{
    public const int MaxNameLength = 40;
    private const int FileVersion = 1;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _path;
    private readonly string _modelName;
    private readonly int _dim;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private List<SpeakerProfile> _profiles = [];
    private List<SpeakerProfile> _foreign = [];

    /// <param name="path">The profile file.</param>
    /// <param name="modelName">File name of the model in use.</param>
    /// <param name="dim">Length of its vectors.</param>
    /// <param name="time">Clock for a profile's creation stamp; null means the system clock.</param>
    public SpeakerProfileStore(string path, string modelName, int dim, TimeProvider? time = null)
    {
        _path = path;
        _modelName = modelName;
        _dim = dim;
        _time = time ?? TimeProvider.System;
        Load();
    }

    /// <summary>The profiles that can be used (made with the current model).</summary>
    public IReadOnlyList<SpeakerProfile> Profiles
    {
        get { lock (_lock) return _profiles.ToList(); }
    }

    /// <summary>Why the file's profiles are not used (made with another model), or null.</summary>
    public string? IgnoredReason { get; private set; }

    /// <summary>Set when the file could not be read and was set aside.</summary>
    public string? BrokenFileMovedTo { get; private set; }

    private sealed class FileModel
    {
        [JsonPropertyName("version")] public int Version { get; set; } = FileVersion;
        [JsonPropertyName("model")] public string Model { get; set; } = "";
        [JsonPropertyName("dim")] public int Dim { get; set; }
        [JsonPropertyName("profiles")] public List<SpeakerProfile> Profiles { get; set; } = [];
    }

    private void Load()
    {
        if (!File.Exists(_path)) return;
        FileModel? file;
        try
        {
            file = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path));
            if (file is null || file.Profiles is null || file.Profiles.Any(p => p is null || p.Embedding is null || p.Name is null))
                throw new JsonException("not a profile file");
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            var moved = $"{_path}.bad-{DateTime.Now:yyyyMMdd-HHmmss}";
            try { File.Move(_path, moved); BrokenFileMovedTo = moved; } catch (IOException) { }
            return;
        }
        if (file.Model != _modelName || file.Dim != _dim)
        {
            _foreign = file.Profiles;
            IgnoredReason = $"profils faits avec un autre modèle ({file.Model}, {file.Dim})";
            return;
        }
        _profiles = file.Profiles;
    }

    private void Save()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(_path))!;
        Directory.CreateDirectory(dir);
        var file = new FileModel { Model = _modelName, Dim = _dim, Profiles = _profiles };
        var tmp = Path.Combine(dir, $"{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(tmp, JsonSerializer.Serialize(file, Json));
        // Antivirus or the search indexer can hold the file for a moment after it was written
        // ("Unable to remove the file to be replaced"): retry briefly before giving up.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(_path)) File.Replace(tmp, _path, null);
                else File.Move(tmp, _path);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(20 * attempt);
            }
            catch
            {
                File.Delete(tmp);
                throw;
            }
        }
    }

    /// <summary>Name with surrounding spaces removed, checked for length. Throws when empty or too long.</summary>
    public static string CleanName(string? name)
    {
        var clean = (name ?? "").Trim();
        if (clean.Length == 0) throw new SpeakerProfileException(ProfileError.EmptyName, "Le prénom est vide.");
        if (clean.Length > MaxNameLength)
            throw new SpeakerProfileException(ProfileError.NameTooLong, $"Le prénom dépasse {MaxNameLength} caractères.");
        return clean;
    }

    /// <summary>Name compared without case or accents.</summary>
    public static string NameKey(string name)
    {
        var decomposed = name.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    public SpeakerProfile Add(string name, float[] embedding, int samples = 3, string? source = null)
    {
        lock (_lock)
        {
            EnsureUsable();
            var clean = CleanName(name);
            if (_profiles.Any(p => NameKey(p.Name) == NameKey(clean)))
                throw new SpeakerProfileException(ProfileError.DuplicateName, $"Le prénom « {clean} » est déjà utilisé.");
            var profile = new SpeakerProfile(Guid.NewGuid().ToString("N"), clean, embedding, samples, _time.GetUtcNow(), source);
            _profiles.Add(profile);
            Save();
            return profile;
        }
    }

    public SpeakerProfile Rename(string id, string name)
    {
        lock (_lock)
        {
            EnsureUsable();
            var index = IndexOf(id);
            var clean = CleanName(name);
            if (_profiles.Any(p => p.Id != id && NameKey(p.Name) == NameKey(clean)))
                throw new SpeakerProfileException(ProfileError.DuplicateName, $"Le prénom « {clean} » est déjà utilisé.");
            var renamed = _profiles[index] with { Name = clean };
            _profiles[index] = renamed;
            Save();
            return renamed;
        }
    }

    /// <summary>Adds one recording's print to a profile's: the running mean of <c>samples</c> prints, normalised, with
    /// <c>samples</c> raised by one, up to <paramref name="maxSamples"/> (then nothing changes).</summary>
    public SpeakerProfile Refine(string id, float[] embedding, int maxSamples)
    {
        lock (_lock)
        {
            EnsureUsable();
            var index = IndexOf(id);
            var p = _profiles[index];
            if (p.Samples >= maxSamples || embedding.Length != p.Embedding.Length) return p;
            var n = Math.Max(1, p.Samples);
            var mean = new float[embedding.Length];
            for (var i = 0; i < mean.Length; i++) mean[i] = (p.Embedding[i] * n + embedding[i]) / (n + 1);
            var refined = p with { Embedding = VectorMath.Normalize(mean), Samples = n + 1 };
            _profiles[index] = refined;
            Save();
            return refined;
        }
    }

    public void Delete(string id)
    {
        lock (_lock)
        {
            EnsureUsable();
            _profiles.RemoveAt(IndexOf(id));
            Save();
        }
    }

    /// <summary>Drops the profiles made with another model, so the file can be used with this one.</summary>
    public void ResetForeignProfiles()
    {
        lock (_lock)
        {
            _foreign = [];
            IgnoredReason = null;
            Save();
        }
    }

    private int IndexOf(string id)
    {
        var index = _profiles.FindIndex(p => p.Id == id);
        if (index < 0) throw new SpeakerProfileException(ProfileError.NotFound, "Profil introuvable.");
        return index;
    }

    private void EnsureUsable()
    {
        if (IgnoredReason is not null)
            throw new SpeakerProfileException(ProfileError.ModelMismatch, IgnoredReason);
    }
}
