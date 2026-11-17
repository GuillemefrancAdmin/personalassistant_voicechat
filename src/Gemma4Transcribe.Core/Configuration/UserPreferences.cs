using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gemma4Transcribe.Core.Configuration;

/// <summary>How an answer is cut into Voice Studio requests.</summary>
public static class TtsChunking
{
    public const string Sentences = "sentences";
    public const string First = "first";
    public const string Block = "block";

    /// <summary>(id, label, help) in display order.</summary>
    public static readonly IReadOnlyList<(string Id, string Label, string Help)> All =
    [
        (Sentences, "Phrase par phrase", "Lecture morceau par morceau pendant que la réponse s'écrit : le son démarre le plus tôt, mais avec une coupure à chaque phrase."),
        (First, "1re phrase + reste", "La première phrase est lue dès qu'elle est écrite, puis tout le reste de la réponse est synthétisé d'un bloc : une seule coupure."),
        (Block, "Tout d'un coup", "Toute la réponse est synthétisée en une fois quand elle est complète : le rendu le plus naturel, mais le son démarre plus tard."),
    ];

    public static bool IsKnown(string? id) => id is Sentences or First or Block;
}

/// <summary>UI choices remembered between runs.</summary>
public sealed record UserPreferences
{
    public string? Voice { get; init; }
    public string Chunking { get; init; } = TtsChunking.Sentences;
    public bool Expressive { get; init; } = true;
    public bool Relay { get; init; }
    public bool HandsFree { get; init; }
    public bool LiveEnabled { get; init; } = true;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Gemma4Transcribe", "preferences.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Loads the file; a missing or unreadable file gives the defaults,
    /// and an unknown chunking value falls back to "sentences".</summary>
    public static UserPreferences Load(string path)
    {
        UserPreferences prefs;
        try
        {
            prefs = File.Exists(path)
                ? JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(path), Json) ?? new()
                : new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            prefs = new();
        }
        return TtsChunking.IsKnown(prefs.Chunking) ? prefs : prefs with { Chunking = TtsChunking.Sentences };
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
