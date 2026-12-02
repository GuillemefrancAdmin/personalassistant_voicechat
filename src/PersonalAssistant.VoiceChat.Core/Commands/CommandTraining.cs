using System.Text.Json;
using System.Text.Json.Serialization;

namespace PersonalAssistant.VoiceChat.Core.Commands;

/// <summary>What training learned about the user's voice: a confidence threshold per command (no audio is kept).
/// Saved as <c>voice-commands.json</c> next to the preferences.</summary>
public sealed class CommandTraining
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public Dictionary<string, double> Thresholds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTimeOffset? Trained { get; set; }

    public static string DefaultPath(string preferencesPath) =>
        Path.Combine(Path.GetDirectoryName(preferencesPath) ?? ".", "voice-commands.json");

    /// <summary>The saved training, or an empty one (a missing or unreadable file means no training).</summary>
    public static CommandTraining Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            var t = JsonSerializer.Deserialize<CommandTraining>(File.ReadAllText(path), Json) ?? new();
            var known = t.Thresholds
                .Where(kv => VoiceCommands.ByName(kv.Key) is not null && kv.Value is >= 0.6 and <= 0.9)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            return new CommandTraining { Thresholds = known, Trained = t.Trained };
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>One sample's outcome: what was heard, whether it was this command, and its lowest word confidence.</summary>
    public sealed record Sample(string Heard, bool Recognized, double Confidence);

    /// <summary>The result of training one command from its samples.</summary>
    public sealed record Result(VoiceCommand Command, IReadOnlyList<Sample> Samples, double? Threshold)
    {
        public bool Ok => Threshold is not null;
        /// <summary>The other phrases of the command, to try when it was not recognized.</summary>
        public IReadOnlyList<string> Suggestions => Ok ? [] : Command.Phrases.Skip(1).ToList();
    }

    /// <summary>Trains <paramref name="command"/> from what the recognizer heard in each sample: recognized every time
    /// (as this command, no unknown word, any confidence) keeps <see cref="VoiceCommands.TrainedThreshold"/>; otherwise
    /// the command keeps its current threshold.</summary>
    public Result Train(VoiceCommand command, IEnumerable<IReadOnlyList<RecognizedWord>> heard)
    {
        var samples = heard.Select(words =>
        {
            var text = string.Join(' ', words.Select(w => w.Word));
            var match = VoiceCommands.Match(words, new Dictionary<string, double> { [command.Name] = 0 });
            return new Sample(text, match == command, words.Count == 0 ? 0 : words.Min(w => w.Confidence));
        }).ToList();
        double? threshold = samples.Count > 0 && samples.All(s => s.Recognized)
            ? VoiceCommands.TrainedThreshold(samples.Select(s => s.Confidence))
            : null;
        if (threshold is { } t)
        {
            Thresholds[command.Name] = t;
            // Stored as UTC, like every other timestamp the app writes (SpeakerProfile.Created).
            Trained = DateTimeOffset.UtcNow;
        }
        return new Result(command, samples, threshold);
    }
}
