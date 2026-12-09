using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PersonalAssistant.VoiceChat.Core.History;

namespace PersonalAssistant.VoiceChat.Core.Projects;

public sealed class ProjectDocumentConflictException(string message) : IOException(message);

public sealed class ProjectTranscriptWriter
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private sealed record DocumentState(string ProjectId, string Path, string? Fingerprint, string? PendingFingerprint);
    private sealed record WriterState(Dictionary<string, DocumentState> Documents);

    private readonly string _statePath;
    private readonly object _gate = new();
    private WriterState _state;

    public ProjectTranscriptWriter(string statePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(statePath);
        _statePath = Path.GetFullPath(statePath);
        _state = File.Exists(_statePath)
            ? JsonSerializer.Deserialize<WriterState>(File.ReadAllText(_statePath), Json)
                ?? throw new InvalidDataException("Le registre des documents de projet est vide.")
            : new WriterState(new Dictionary<string, DocumentState>(StringComparer.Ordinal));
        if (_state.Documents is null || _state.Documents.Any(pair => string.IsNullOrWhiteSpace(pair.Key)
            || pair.Value is null || string.IsNullOrWhiteSpace(pair.Value.ProjectId)
            || string.IsNullOrWhiteSpace(pair.Value.Path)))
            throw new InvalidDataException("Le registre des documents de projet est invalide.");
    }

    public string Write(ConversationProject project, SavedConversation conversation)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(conversation);
        if (!Directory.Exists(project.Folder))
            throw new DirectoryNotFoundException($"Dossier du projet introuvable : {project.Folder}");

        var target = DocumentPath(project, conversation.Id);
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(ProjectTranscript.Render(conversation));
        var fingerprint = Fingerprint(bytes);
        lock (_gate)
        {
            var documents = new Dictionary<string, DocumentState>(_state.Documents, StringComparer.Ordinal);
            documents.TryGetValue(conversation.Id, out var saved);
            if (saved is not null)
            {
                if (saved.ProjectId != project.Id || !PathEquals(saved.Path, target))
                    throw new ProjectDocumentConflictException("Le document de cette conversation appartient déjà à un autre projet.");
                saved = Recover(conversation.Id, saved, documents);
            }

            var directory = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(directory);
            var exists = File.Exists(target);
            var currentFingerprint = exists ? Fingerprint(File.ReadAllBytes(target)) : null;
            if (saved is null && exists)
                throw new ProjectDocumentConflictException($"Le document existe déjà et n'a pas été créé par l'application : {target}");
            if (saved is not null && currentFingerprint != saved.Fingerprint)
                throw new ProjectDocumentConflictException($"Le document a été modifié ou supprimé à l'extérieur de l'application : {target}");
            if (saved is not null && currentFingerprint == fingerprint)
                return target;

            var pending = new DocumentState(project.Id, target, saved?.Fingerprint, fingerprint);
            documents[conversation.Id] = pending;
            Commit(documents);

            var temporary = Path.Combine(directory, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }

                var latest = File.Exists(target) ? Fingerprint(File.ReadAllBytes(target)) : null;
                if (latest != saved?.Fingerprint)
                    throw new ProjectDocumentConflictException($"Le document a changé pendant sa mise à jour : {target}");

                File.Move(temporary, target, overwrite: saved is not null);
                documents[conversation.Id] = pending with { Fingerprint = fingerprint, PendingFingerprint = null };
                Commit(documents);
                return target;
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }

    public void Reconcile(IEnumerable<(ConversationProject Project, SavedConversation Conversation)> conversations)
    {
        foreach (var (project, conversation) in conversations)
            Write(project, conversation);
    }

    public static string DocumentPath(ConversationProject project, string conversationId)
    {
        var idHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(conversationId)))[..24].ToLowerInvariant();
        return Path.Combine(project.Folder, ".personalassistant", "conversations", $"conversation-{idHash}.md");
    }

    private DocumentState Recover(string conversationId, DocumentState saved, Dictionary<string, DocumentState> documents)
    {
        if (saved.PendingFingerprint is null) return saved;
        var current = File.Exists(saved.Path) ? Fingerprint(File.ReadAllBytes(saved.Path)) : null;
        if (current == saved.PendingFingerprint)
            saved = saved with { Fingerprint = current, PendingFingerprint = null };
        else if (current == saved.Fingerprint)
            saved = saved with { PendingFingerprint = null };
        else
            throw new ProjectDocumentConflictException($"Le document a changé pendant la récupération : {saved.Path}");
        documents[conversationId] = saved;
        Commit(documents);
        return saved;
    }

    private void Commit(Dictionary<string, DocumentState> documents)
    {
        var parent = Path.GetDirectoryName(_statePath)!;
        Directory.CreateDirectory(parent);
        var temporary = _statePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, new WriterState(documents), Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, _statePath, overwrite: File.Exists(_statePath));
            _state = new WriterState(documents);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static string Fingerprint(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool PathEquals(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
}
