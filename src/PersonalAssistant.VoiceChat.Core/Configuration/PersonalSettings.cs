using System.Text.Json;
using System.Text.Json.Serialization;
using PersonalAssistant.VoiceChat.Core.Face;

namespace PersonalAssistant.VoiceChat.Core.Configuration;

/// <summary>The remembered settings that belong to each person: the assistant's behaviour, not the window's layout.
/// The guest's copy lives in <see cref="UserPreferences"/>; each recognised voice has its own in
/// <see cref="ProfileSettingsStore"/>.</summary>
public sealed record PersonalSettings
{
    public string? Voice { get; init; }
    public string Chunking { get; init; } = TtsChunking.Sentences;
    public string Reactivity { get; init; } = Reactif.Equilibre;
    public bool Expressive { get; init; } = true;
    /// <summary>« Émotion de la voix »: the model chooses the conversation's tone and the voice follows it.</summary>
    public bool VoiceEmotion { get; init; } = true;
    public bool Relay { get; init; } = true;
    public bool WebSearch { get; init; } = true;
    public bool BrowsePages { get; init; } = true;
    public bool AutoSearch { get; init; } = true;
    public bool CiteMemory { get; init; } = true;
    public bool Conversation { get; init; }
    public bool Acknowledge { get; init; } = true;
    public string Transcriber { get; init; } = "whisper";
    /// <summary>Kept equal to <c>VoiceDisplay == "face"</c> (what profiles saved before display styles say).</summary>
    public bool Face { get; init; } = true;
    /// <summary>« Affichage de la voix »; null in settings saved before styles existed (see <see cref="Sanitized"/>).</summary>
    public string? VoiceDisplay { get; init; }
    public string VoiceDisplayColor { get; init; } = VoiceDisplayColors.Auto;
    public string? FaceModelPath { get; init; }
    public string FaceBuiltIn { get; init; } = "male";
    /// <summary>The assistant's name, sex, character and « tu » / « vous » for this person; null: the computer's value
    /// (<c>ASSISTANT_NAME</c>, <c>ASSISTANT_SEX</c>, <c>ASSISTANT_CHARACTER_PROMPT</c>, <c>ASSISTANT_TUTOIEMENT</c>).</summary>
    public string? AssistantName { get; init; }
    public string? AssistantSex { get; init; }
    public string? AssistantCharacter { get; init; }
    public bool? AssistantTutoiement { get; init; }
    /// <summary>The person's own sex (« homme » or « femme »), or null when they did not say.</summary>
    public string? Sex { get; init; }
    /// <summary>The profile card (« À propos »): what the person said about themselves.</summary>
    public string? About { get; init; }
    /// <summary>The steps of the onboarding done and whether it was paused, stopped or refused; null: never started.</summary>
    public Onboarding.OnboardingProgress? Onboarding { get; init; }

    /// <summary>These settings as a new person starts with them: the behaviour settings are copied, but the assistant's
    /// identity, the person's sex and their card belong to one person and are not.</summary>
    public PersonalSettings ForNewPerson() => this with
    {
        AssistantName = null, AssistantSex = null, AssistantCharacter = null, AssistantTutoiement = null, Sex = null, About = null, Onboarding = null,
    };

    public static PersonalSettings From(UserPreferences p) => new()
    {
        Voice = p.Voice, Chunking = p.Chunking, Reactivity = p.Reactivity, Expressive = p.Expressive, VoiceEmotion = p.VoiceEmotion, Relay = p.Relay,
        WebSearch = p.WebSearch, BrowsePages = p.BrowsePages, AutoSearch = p.AutoSearch, CiteMemory = p.CiteMemory,
        Conversation = p.Conversation, Acknowledge = p.Acknowledge, Transcriber = p.Transcriber, Face = p.Face,
        VoiceDisplay = p.VoiceDisplay, VoiceDisplayColor = p.VoiceDisplayColor,
        FaceModelPath = p.FaceModelPath, FaceBuiltIn = p.FaceBuiltIn,
        AssistantName = p.AssistantName, AssistantSex = p.AssistantSex, AssistantCharacter = p.AssistantCharacter,
        AssistantTutoiement = p.AssistantTutoiement,
    };

    /// <summary>The preferences with these values in place of their per-person part.</summary>
    public UserPreferences ApplyTo(UserPreferences p) => p with
    {
        Voice = Voice, Chunking = Chunking, Reactivity = Reactivity, Expressive = Expressive, VoiceEmotion = VoiceEmotion, Relay = Relay,
        WebSearch = WebSearch, BrowsePages = BrowsePages, AutoSearch = AutoSearch, CiteMemory = CiteMemory,
        Conversation = Conversation, Acknowledge = Acknowledge, Transcriber = Transcriber, Face = VoiceDisplays.Resolve(VoiceDisplay, Face) == VoiceDisplays.Face,
        VoiceDisplay = VoiceDisplays.Resolve(VoiceDisplay, Face), VoiceDisplayColor = VoiceDisplayColors.Resolve(VoiceDisplayColor),
        FaceModelPath = FaceModelPath, FaceBuiltIn = FaceBuiltIn,
        AssistantName = AssistantName, AssistantSex = AssistantSex, AssistantCharacter = AssistantCharacter,
        AssistantTutoiement = AssistantTutoiement,
    };

    /// <summary>Unknown chunking, reactivity, display style or colour fall back to their defaults, as
    /// <see cref="UserPreferences.Load"/> does; a missing style comes from <see cref="Face"/> (settings saved before styles
    /// existed keep their look).</summary>
    public PersonalSettings Sanitized()
    {
        var display = VoiceDisplays.Resolve(VoiceDisplay, Face);
        return this with
        {
            Chunking = TtsChunking.IsKnown(Chunking) ? Chunking : TtsChunking.Sentences,
            Reactivity = Reactif.IsKnown(Reactivity) ? Reactivity : Reactif.Equilibre,
            VoiceDisplay = display,
            Face = display == VoiceDisplays.Face,
            VoiceDisplayColor = VoiceDisplayColors.Resolve(VoiceDisplayColor),
        };
    }
}

/// <summary>Each recognised voice's <see cref="PersonalSettings"/>, in <c>profiles.json</c> next to the preferences, keyed
/// by the voice profile's id (never its name, so a rename keeps them). Writes are atomic; a file that cannot be read is
/// set aside and every profile starts from a copy of the guest's settings. Safe to call from several threads.</summary>
public sealed class ProfileSettingsStore
{
    public const string FileName = "profiles.json";
    private const int FileVersion = 1;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;
    private readonly object _lock = new();
    private Dictionary<string, PersonalSettings> _byId = new(StringComparer.Ordinal);

    public ProfileSettingsStore(string path)
    {
        _path = path;
        Load();
    }

    /// <summary>The store that sits next to the preferences file.</summary>
    public static string PathNextTo(string preferencesPath) =>
        Path.Combine(Path.GetDirectoryName(preferencesPath) ?? "", FileName);

    /// <summary>Set when the file could not be read and was set aside.</summary>
    public string? BrokenFileMovedTo { get; private set; }

    private sealed class FileModel
    {
        public int Version { get; set; } = FileVersion;
        public Dictionary<string, PersonalSettings> Profiles { get; set; } = [];
    }

    private void Load()
    {
        if (!File.Exists(_path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path), Json);
            if (file?.Profiles is null) throw new JsonException("not a profile settings file");
            _byId = file.Profiles
                .Where(kv => kv.Value is not null)
                .ToDictionary(kv => kv.Key, kv => kv.Value.Sanitized(), StringComparer.Ordinal);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try
            {
                var moved = $"{_path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(_path, moved, overwrite: true);
                BrokenFileMovedTo = moved;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public bool Has(string id)
    {
        lock (_lock) return _byId.ContainsKey(id);
    }

    public PersonalSettings? Get(string id)
    {
        lock (_lock) return _byId.GetValueOrDefault(id);
    }

    /// <summary>The person's settings; a person who has none yet gets a copy of <paramref name="guest"/>, saved at once.</summary>
    public PersonalSettings GetOrCopy(string id, PersonalSettings guest)
    {
        lock (_lock)
        {
            if (_byId.TryGetValue(id, out var found)) return found;
            var copy = guest.ForNewPerson();
            _byId[id] = copy;
            Save();
            return copy;
        }
    }

    public void Set(string id, PersonalSettings settings)
    {
        lock (_lock)
        {
            if (_byId.TryGetValue(id, out var old) && old == settings) return;
            _byId[id] = settings;
            Save();
        }
    }

    public void Remove(string id)
    {
        lock (_lock)
        {
            if (_byId.Remove(id)) Save();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileModel { Profiles = _byId }, Json));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"[profiles] {e.Message}");
        }
    }
}
