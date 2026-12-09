using System.IO;
using PersonalAssistant.VoiceChat.App.Properties;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Projects;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

public partial class MainViewModel
{
    private sealed record ProjectFlowResult(string Message);
    internal sealed record ProjectOperation(ConversationProject Project, string ConversationId, string DocumentPath, bool DocumentSaved);
    private sealed class ProjectSetupFailedException(string folder, string reason) : IOException(reason)
    {
        public string Folder { get; } = folder;
    }

    private PendingProjectNaming? _pendingProjectName;

    internal bool ProjectNamePending => _pendingProjectName is not null;

    internal string? PendingProjectConversationId => _pendingProjectName?.ConversationId;

    internal ConversationProject? CurrentProject => _projectRegistry?.ForConversation(CurrentConversationId);

    private ProjectFlowResult? HandleProjectQuestion(string question, string conversationId)
    {
        if (_pendingProjectName is { } pending)
        {
            var reply = ProjectNaming.ClassifyReply(question);
            if (reply.Kind == ProjectNameReplyKind.Unrelated)
            {
                _pendingProjectName = null;
                Report("project_naming_cancelled", new { conversation_id = pending.ConversationId, reason = "unrelated_question" });
                if (!ProjectNaming.IsCreateRequest(question) && !ProjectNaming.IsAssociationRequest(question)) return null;
            }
            else if (reply.Kind == ProjectNameReplyKind.Cancel)
            {
                _pendingProjectName = null;
                Report("project_naming_cancelled", new { conversation_id = pending.ConversationId, reason = "user" });
                return new ProjectFlowResult(Strings.Projects_Cancelled);
            }
            else if (reply.Kind == ProjectNameReplyKind.Invalid)
            {
                ShowProblem(Strings.Projects_InvalidNameRetry);
                return new ProjectFlowResult(Strings.Projects_InvalidNameRetry);
            }
            else
                return CreateProject(pending, reply.Name!);
        }

        if (ProjectNaming.IsCreateRequest(question)) return BeginProjectNaming(conversationId);
        return ProjectNaming.IsAssociationRequest(question)
            ? AssociateCurrentConversation(question, conversationId)
            : null;
    }

    private ProjectFlowResult BeginProjectNaming(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(ProjectsRoot))
            return new ProjectFlowResult(Strings.Projects_RootNotSet);
        if (_projectRegistry is null || _projectTranscriptWriter is null)
            return new ProjectFlowResult(Strings.Projects_FeatureUnavailable);
        if (!Directory.Exists(ProjectsRoot))
            return new ProjectFlowResult(Strings.Projects_RootUnavailable);

        _pendingProjectName = new PendingProjectNaming(conversationId, ProjectsRoot);
        Report("project_naming_started", new { conversation_id = conversationId });
        return new ProjectFlowResult(Strings.Projects_NamePrompt);
    }

    private ProjectFlowResult CreateProject(PendingProjectNaming pending, string name)
    {
        if (_library.Find(pending.ConversationId) is null && _library.Current.Id != pending.ConversationId)
        {
            _pendingProjectName = null;
            Report("project_naming_cancelled", new { conversation_id = pending.ConversationId, reason = "conversation_unavailable" });
            return new ProjectFlowResult(Strings.Projects_OriginUnavailable);
        }
        try
        {
            var operation = CreateProjectForConversation(pending.Root, name, pending.ConversationId);
            _pendingProjectName = null;
            return new ProjectFlowResult(operation.DocumentSaved
                ? string.Format(Strings.Projects_Created, operation.Project.Name, operation.Project.Folder)
                : string.Format(Strings.Projects_CreatedNoTranscript, operation.Project.Name, operation.Project.Folder));
        }
        catch (ProjectSetupFailedException e)
        {
            _pendingProjectName = null;
            AppLog.Write($"projects: folder created but project setup failed at {e.Folder}: {e.Message}");
            ShowProblem(string.Format(Strings.Projects_CreatedButFailed, e.Folder, e.Message), e.Message);
            return new ProjectFlowResult(string.Format(Strings.Projects_CreatedButFailed, e.Folder, e.Message));
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            ShowProblem(string.Format(Strings.Projects_CreateFailedRetry, e.Message), e.Message);
            return new ProjectFlowResult(string.Format(Strings.Projects_CreateFailedRetry, e.Message));
        }
    }

    private ProjectOperation CreateProjectForConversation(string root, string name, string conversationId)
    {
        string? folder = null;
        string? projectId = null;
        try
        {
            if (string.IsNullOrWhiteSpace(root))
                throw new InvalidOperationException("Configure projects_root before creating a project.");
            if (_projectRegistry is null || _projectTranscriptWriter is null)
                throw new InvalidOperationException("Project storage is unavailable.");
            if (_projectRegistry.ForConversation(conversationId) is { } current)
                throw new InvalidOperationException($"This conversation already belongs to project \"{current.Name}\".");
            var conversation = _library.Find(conversationId);
            if (conversation is null && _library.Current.Id == conversationId)
                conversation = _library.Current;
            if (conversation is null)
                throw new InvalidOperationException("The originating conversation is no longer available.");

            folder = ProjectFolders.Create(root, name);
            var project = _projectRegistry.Register(name, folder);
            projectId = project.Id;
            _projectRegistry.Associate(conversationId, project.Id);
            RefreshConversations();
            Report("project_created", new { conversation_id = conversationId, project_id = project.Id, name = project.Name, folder = project.Folder });
            Report("project_associated", new { conversation_id = conversationId, project_id = project.Id });
            var documentSaved = SaveProjectDocument(conversationId);
            return new ProjectOperation(project, conversationId, ProjectTranscriptWriter.DocumentPath(project, conversationId), documentSaved);
        }
        catch (Exception e) when (folder is not null
            && e is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            Report("project_creation_failed", new { conversation_id = conversationId, project_id = projectId, name, folder, error = e.Message });
            AppLog.Write($"projects: project creation failed for conversation {conversationId}: {e.Message}");
            throw new ProjectSetupFailedException(folder, e.Message);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            Report("project_creation_failed", new { conversation_id = conversationId, project_id = projectId, name, folder, error = e.Message });
            AppLog.Write($"projects: project creation failed for conversation {conversationId}: {e.Message}");
            throw;
        }
    }

    private ProjectOperation AssociateProjectForConversation(string projectId, string conversationId)
    {
        try
        {
            if (_projectRegistry is null || _projectTranscriptWriter is null)
                throw new InvalidOperationException("Project storage is unavailable.");
            var project = _projectRegistry.Projects.FirstOrDefault(item => item.Id == projectId)
                ?? throw new InvalidOperationException($"Project \"{projectId}\" is not known: use list_projects.");
            if (_projectRegistry.ForConversation(conversationId) is { } current)
                throw new InvalidOperationException($"This conversation already belongs to project \"{current.Name}\".");
            _projectRegistry.Associate(conversationId, project.Id);
            RefreshConversations();
            Report("project_associated", new { conversation_id = conversationId, project_id = project.Id });
            var documentSaved = SaveProjectDocument(conversationId);
            return new ProjectOperation(project, conversationId, ProjectTranscriptWriter.DocumentPath(project, conversationId), documentSaved);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            Report("project_association_failed", new { conversation_id = conversationId, project_id = projectId, error = e.Message });
            AppLog.Write($"projects: could not associate conversation {conversationId} with {projectId}: {e.Message}");
            throw;
        }
    }

    internal IReadOnlyList<ConversationProject> ControlListProjects() =>
        _projectRegistry?.Projects ?? throw new InvalidOperationException("Project storage is unavailable.");

    internal ProjectOperation ControlCreateProject(string name)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(ProjectsRoot))
                throw new InvalidOperationException("projects_root is not configured.");
            return CreateProjectForConversation(ProjectsRoot, name, _library.Current.Id);
        }
        catch (ProjectSetupFailedException e)
        {
            throw new ControlException($"Project folder \"{e.Folder}\" was created, but registering or saving its conversation failed: {e.Message}");
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            throw new ControlException(e.Message);
        }
    }

    internal ProjectOperation ControlAssociateProject(string projectId)
    {
        try
        {
            return AssociateProjectForConversation(projectId, _library.Current.Id);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            throw new ControlException(e.Message);
        }
    }

    private ProjectFlowResult AssociateCurrentConversation(string question, string conversationId)
    {
        if (_projectRegistry is null || _projectTranscriptWriter is null)
            return new ProjectFlowResult(Strings.Projects_FeatureUnavailable);
        var projects = _projectRegistry.Projects;
        var project = ProjectNaming.FindRequestedProject(question, projects);
        if (project is null)
        {
            var known = projects.Count == 0 ? "aucun" : string.Join(", ", projects.Select(item => item.Name));
            return new ProjectFlowResult(string.Format(Strings.Projects_ProjectNotFound, known));
        }
        if (_projectRegistry.ForConversation(conversationId) is { } current)
        {
            var error = $"This conversation already belongs to project \"{current.Name}\".";
            Report("project_association_failed", new { conversation_id = conversationId, project_id = project.Id, current_project_id = current.Id, error });
            AppLog.Write($"projects: could not associate conversation {conversationId} with {project.Id}: {error}");
            return new ProjectFlowResult(string.Format(Strings.Projects_AlreadyAssociated, current.Name));
        }
        try
        {
            var operation = AssociateProjectForConversation(project.Id, conversationId);
            return new ProjectFlowResult(operation.DocumentSaved
                ? string.Format(Strings.Projects_Associated, operation.Project.Name)
                : string.Format(Strings.Projects_AssociatedNoTranscript, operation.Project.Name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            return new ProjectFlowResult(string.Format(Strings.Projects_AssociationFailed, e.Message));
        }
    }

    private bool SaveProjectDocument(string conversationId)
    {
        var project = _projectRegistry?.ForConversation(conversationId);
        var conversation = _library.Find(conversationId);
        if (conversation is null && _library.Current.Id == conversationId)
            conversation = _library.Current;
        if (project is null || _projectTranscriptWriter is null || conversation is null)
            return true;
        try
        {
            _projectTranscriptWriter.Write(project, conversation);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLog.Write($"projects: transcript update failed for conversation {conversationId}: {e.Message}");
            Report("project_save_failed", new { conversation_id = conversationId, project_id = project.Id, error = e.Message });
            ShowProblem("Impossible d'enregistrer le document de cette conversation dans le projet.", e.Message);
            return false;
        }
    }

    private void ReconcileProjectDocuments()
    {
        if (_projectRegistry is null || _projectTranscriptWriter is null) return;
        foreach (var association in _projectRegistry.Associations)
            SaveProjectDocument(association.ConversationId);
    }

    private void RemoveProjectAssociation(string conversationId)
    {
        try { _projectRegistry?.RemoveAssociation(conversationId); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"projects: could not remove association for deleted conversation {conversationId}: {e.Message}");
            ShowProblem("Le document du projet est conservé, mais son association n'a pas pu être retirée.", e.Message);
        }
    }
}
