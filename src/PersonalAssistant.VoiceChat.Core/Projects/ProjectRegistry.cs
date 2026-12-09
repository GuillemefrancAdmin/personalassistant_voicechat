using System.Text.Json;

namespace PersonalAssistant.VoiceChat.Core.Projects;

public sealed record ConversationProject(string Id, string Name, string Folder);

public sealed record ProjectAssociation(string ConversationId, string ProjectId);

/// <summary>Projects and their conversation associations, stored independently of the projects root.</summary>
public sealed class ProjectRegistry
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private sealed record RegistryData(List<ConversationProject> Projects, List<ProjectAssociation> Associations);

    private readonly string _path;
    private readonly object _gate = new();
    private RegistryData _data;

    public ProjectRegistry(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        _data = File.Exists(_path)
            ? JsonSerializer.Deserialize<RegistryData>(File.ReadAllText(_path), Json)
                ?? throw new InvalidDataException("Le registre des projets est vide.")
            : new RegistryData([], []);
        Validate(_data);
    }

    public IReadOnlyList<ConversationProject> Projects
    {
        get { lock (_gate) return [.. _data.Projects]; }
    }

    public IReadOnlyList<ProjectAssociation> Associations
    {
        get { lock (_gate) return [.. _data.Associations]; }
    }

    public ConversationProject? ForConversation(string conversationId)
    {
        lock (_gate)
        {
            var association = _data.Associations.Find(a => a.ConversationId == conversationId);
            return association is null ? null : _data.Projects.Find(p => p.Id == association.ProjectId);
        }
    }

    public ConversationProject Register(string name, string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Le dossier doit être un chemin absolu.", nameof(folder));
        var fullPath = Path.GetFullPath(folder);
        if (!Directory.Exists(fullPath)) throw new DirectoryNotFoundException($"Dossier du projet introuvable : {fullPath}");

        lock (_gate)
        {
            if (_data.Projects.Any(p => string.Equals(p.Folder, fullPath, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Ce dossier est déjà enregistré comme projet.");
            var project = new ConversationProject(Guid.NewGuid().ToString("N"), name, fullPath);
            Commit(_data with { Projects = [.. _data.Projects, project] });
            return project;
        }
    }

    public void Associate(string conversationId, string projectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        lock (_gate)
        {
            var project = _data.Projects.Find(p => p.Id == projectId)
                ?? throw new InvalidOperationException("Projet introuvable.");
            if (!Directory.Exists(project.Folder))
                throw new DirectoryNotFoundException($"Dossier du projet introuvable : {project.Folder}");
            var existing = _data.Associations.Find(a => a.ConversationId == conversationId);
            if (existing is not null)
                throw new InvalidOperationException($"Cette conversation appartient déjà au projet {ForConversation(conversationId)!.Name}.");
            Commit(_data with { Associations = [.. _data.Associations, new(conversationId, projectId)] });
        }
    }

    public void RemoveAssociation(string conversationId)
    {
        lock (_gate)
        {
            var associations = _data.Associations.Where(a => a.ConversationId != conversationId).ToList();
            if (associations.Count != _data.Associations.Count) Commit(_data with { Associations = associations });
        }
    }

    private void Commit(RegistryData next)
    {
        var parent = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, $".projects-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(next, Json));
            File.Move(temporary, _path, overwrite: true);
            _data = next;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void Validate(RegistryData data)
    {
        if (data.Projects is null || data.Associations is null
            || data.Projects.Any(p => p is null || string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Name)
                || string.IsNullOrWhiteSpace(p.Folder) || !Path.IsPathFullyQualified(p.Folder))
            || data.Projects.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != data.Projects.Count
            || data.Projects.Select(p => p.Folder).Distinct(StringComparer.OrdinalIgnoreCase).Count() != data.Projects.Count
            || data.Associations.Any(a => a is null || string.IsNullOrWhiteSpace(a.ConversationId)
                || !data.Projects.Any(p => p.Id == a.ProjectId))
            || data.Associations.Select(a => a.ConversationId).Distinct(StringComparer.Ordinal).Count() != data.Associations.Count)
            throw new InvalidDataException("Le registre des projets est invalide.");
    }
}
