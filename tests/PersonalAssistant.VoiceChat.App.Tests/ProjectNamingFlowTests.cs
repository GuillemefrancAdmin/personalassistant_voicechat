using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.Core.Projects;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;

namespace PersonalAssistant.VoiceChat.App.Tests;

public class ProjectNamingFlowTests
{
    [Fact]
    public async Task Text_request_asks_for_name_then_creates_and_documents_the_originating_conversation()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "projects")).FullName;
        Assert.True(window.View.TrySetProjectsRoot(root));

        var prompt = await Ask(window, "Crée un projet Jardin");
        Assert.Contains("Quel nom", prompt.Answer);
        Assert.True(window.View.ProjectNamePending);

        var created = await Ask(window, "Jardin");

        Assert.Contains("Jardin", created.Answer);
        Assert.False(window.View.ProjectNamePending);
        using var projects = JsonDocument.Parse(File.ReadAllText(Path.Combine(window.Root, "projects.json")));
        var project = projects.RootElement.GetProperty("projects")[0];
        Assert.Equal("Jardin", project.GetProperty("name").GetString());
        var folder = project.GetProperty("folder").GetString()!;
        Assert.Single(Directory.GetFiles(Path.Combine(folder, ".personalassistant", "conversations"), "*.md"));
    }

    [Fact]
    public async Task Invalid_and_existing_names_keep_the_prompt_open_without_replacing_files()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "projects")).FullName;
        Directory.CreateDirectory(Path.Combine(root, "Jardin"));
        Assert.True(window.View.TrySetProjectsRoot(root));
        await Ask(window, "Crée un nouveau projet");

        var invalid = await Ask(window, "../escape");
        Assert.Contains("pas valide", invalid.Answer);
        Assert.True(window.View.ProjectNamePending);

        var collision = await Ask(window, "Jardin");
        Assert.Contains("n'a pas été créé", collision.Answer);
        Assert.True(window.View.ProjectNamePending);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root, "Jardin")));

        await Ask(window, "annule");
        Assert.False(window.View.ProjectNamePending);
        Assert.Equal(["Jardin"], Directory.GetDirectories(root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Unrelated_question_cancels_the_prompt_and_is_not_used_as_a_name()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "projects")).FullName;
        Assert.True(window.View.TrySetProjectsRoot(root));
        await Ask(window, "Crée un projet");

        await Ask(window, "Comment fonctionne le dossier racine ?");

        Assert.False(window.View.ProjectNamePending);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public async Task Name_reply_uses_the_root_captured_when_the_request_started()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var firstRoot = Directory.CreateDirectory(Path.Combine(window.Root, "first-projects")).FullName;
        var secondRoot = Directory.CreateDirectory(Path.Combine(window.Root, "second-projects")).FullName;
        Assert.True(window.View.TrySetProjectsRoot(firstRoot));
        await Ask(window, "Crée un projet");
        Assert.True(window.View.TrySetProjectsRoot(secondRoot));

        await Ask(window, "Jardin");

        Assert.True(Directory.Exists(Path.Combine(firstRoot, "Jardin")));
        Assert.Empty(Directory.GetFileSystemEntries(secondRoot));
    }

    [Fact]
    public async Task Unset_root_explains_the_setting_and_does_not_start_a_naming_prompt()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;

        var result = await Ask(window, "Crée un projet");

        Assert.Contains("dossier racine", result.Answer);
        Assert.False(window.View.ProjectNamePending);
        Assert.Empty(Directory.GetDirectories(window.Root, "Jardin", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Existing_search_confirmation_keeps_precedence_over_the_project_name_prompt()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "projects")).FullName;
        Assert.True(window.View.TrySetProjectsRoot(root));
        await Ask(window, "Crée un projet");
        var pendingSearch = new PendingSearch("Question initiale", "météo demain",
            DateTimeOffset.UtcNow.AddMinutes(5));
        typeof(MainViewModel).GetField("_pendingSearch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window.View, pendingSearch);

        await Ask(window, "Jardin");

        Assert.True(window.View.ProjectNamePending);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public async Task Explicit_association_adds_a_new_conversation_to_a_known_project()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "projects")).FullName;
        Assert.True(window.View.TrySetProjectsRoot(root));
        await Ask(window, "Crée un projet Jardin");
        await Ask(window, "Jardin");
        window.View.NewConversationCommand.Execute(null);

        var result = await Ask(window, "Ajoute cette conversation au projet Jardin");

        Assert.Contains("ajoutée au projet", result.Answer);
        using var projects = JsonDocument.Parse(File.ReadAllText(Path.Combine(window.Root, "projects.json")));
        Assert.Equal(2, projects.RootElement.GetProperty("associations").GetArrayLength());
        Assert.Equal(2, Directory.GetFiles(Path.Combine(root, "Jardin", ".personalassistant", "conversations"), "*.md").Length);
    }

    [Fact]
    public async Task Explicit_association_reports_unknown_and_already_associated_projects()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "projects")).FullName;
        Assert.True(window.View.TrySetProjectsRoot(root));
        await Ask(window, "Crée un projet Jardin");
        await Ask(window, "Jardin");

        var alreadyAssociated = await Ask(window, "Ajoute cette conversation au projet Jardin");
        Assert.Contains("appartient déjà au projet", alreadyAssociated.Answer);
        Assert.Single(Directory.GetFiles(Path.Combine(root, "Jardin", ".personalassistant", "conversations"), "*.md"));

        window.View.NewConversationCommand.Execute(null);
        var unknown = await Ask(window, "Ajoute cette conversation au projet Fantôme");
        Assert.Contains("Je ne trouve pas ce projet", unknown.Answer);
        Assert.Single(JsonDocument.Parse(File.ReadAllText(Path.Combine(window.Root, "projects.json")))
            .RootElement.GetProperty("associations").EnumerateArray());
    }

    [Fact]
    public async Task Does_not_create_a_project_if_the_originating_empty_conversation_is_no_longer_current()
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "projects")).FullName;
        Assert.True(window.View.TrySetProjectsRoot(root));
        await Ask(window, "Crée un projet");
        window.View.NewConversationCommand.Execute(null);

        var result = await Ask(window, "Jardin");

        Assert.Contains("conversation d'origine", result.Answer);
        Assert.False(window.View.ProjectNamePending);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public Task State_and_events_follow_user_and_agent_project_operations() => WpfHost.RunAsync(async () =>
    {
        using var window = new TestWindow();
        window.View.SpeakAnswers = false;
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "projects")).FullName;
        Assert.True(window.View.TrySetProjectsRoot(root));
        var events = new ControlEventLog();
        var adapter = new AssistantControlAdapter(window.View, Dispatcher.CurrentDispatcher, events);

        await Ask(window, "Crée un projet Jardin");
        var pending = await adapter.GetStateAsync(default);
        Assert.True(pending.ProjectNamePending);
        Assert.Equal(pending.ConversationId, pending.PendingProjectConversationId);

        await Ask(window, "Jardin");
        var userState = await adapter.GetStateAsync(default);
        var userProject = Assert.IsType<ProjectInfo>(userState.CurrentProject);
        Assert.False(userState.ProjectNamePending);
        Assert.Null(userState.PendingProjectConversationId);

        var userDocument = Directory.GetFiles(Path.Combine(userProject.Folder, ".personalassistant", "conversations"), "*.md").Single();
        File.AppendAllText(userDocument, "\nexternal edit");
        Assert.False(SaveProjectDocument(window.View, userState.ConversationId!));

        window.View.NewConversationCommand.Execute(null);
        var agentCreated = await adapter.CreateProjectAsync("AgentProject", default);
        var agentState = await adapter.GetStateAsync(default);
        Assert.Equal(agentCreated.Project.Id, agentState.CurrentProject?.Id);

        File.AppendAllText(agentCreated.DocumentPath, "\nexternal edit");
        Assert.False(SaveProjectDocument(window.View, agentCreated.ConversationId));

        window.View.NewConversationCommand.Execute(null);
        var agentAssociated = await adapter.AssociateConversationAsync(userProject.Id, default);
        var associatedState = await adapter.GetStateAsync(default);
        Assert.Equal(userProject.Id, associatedState.CurrentProject?.Id);

        var page = await events.ReadAsync(0, 0, 500, default);
        var userCreated = page.Events.Single(e => e.Type == "project_created"
            && Data(e).GetProperty("conversation_id").GetString() == userState.ConversationId);
        Assert.Equal(userState.ConversationId, Data(userCreated).GetProperty("conversation_id").GetString());
        var agentCreatedEvent = page.Events.Single(e => e.Type == "project_created"
            && Data(e).GetProperty("conversation_id").GetString() == agentCreated.ConversationId);
        Assert.Equal(agentCreated.Project.Id, Data(agentCreatedEvent).GetProperty("project_id").GetString());
        var userAssociated = page.Events.First(e => e.Type == "project_associated"
            && Data(e).GetProperty("conversation_id").GetString() == userState.ConversationId);
        Assert.Equal(userProject.Id, Data(userAssociated).GetProperty("project_id").GetString());
        var agentCreatedAssociationEvent = page.Events.First(e => e.Type == "project_associated"
            && Data(e).GetProperty("conversation_id").GetString() == agentCreated.ConversationId);
        Assert.Equal(agentCreated.Project.Id, Data(agentCreatedAssociationEvent).GetProperty("project_id").GetString());
        var agentAssociatedEvent = page.Events.First(e => e.Type == "project_associated"
            && Data(e).GetProperty("conversation_id").GetString() == agentAssociated.ConversationId);
        Assert.Equal(userProject.Id, Data(agentAssociatedEvent).GetProperty("project_id").GetString());
        Assert.Contains(page.Events, e => e.Type == "project_save_failed"
            && Data(e).GetProperty("conversation_id").GetString() == userState.ConversationId
            && Data(e).GetProperty("project_id").GetString() == userProject.Id);
        Assert.Contains(page.Events, e => e.Type == "project_save_failed"
            && Data(e).GetProperty("conversation_id").GetString() == agentCreated.ConversationId
            && Data(e).GetProperty("project_id").GetString() == agentCreated.Project.Id);

        static JsonElement Data(ControlEvent item) => JsonSerializer.SerializeToElement(item.Data);
        static bool SaveProjectDocument(MainViewModel view, string conversationId) =>
            (bool)typeof(MainViewModel).GetMethod("SaveProjectDocument", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(view, [conversationId])!;
    });

    [Fact]
    public Task Local_mcp_creates_lists_and_associates_projects_safely() => WpfHost.RunAsync(async () =>
    {
        using var window = new TestWindow();
        var root = Directory.CreateDirectory(Path.Combine(window.Root, "mcp-projects")).FullName;
        var events = new ControlEventLog();
        var adapter = new AssistantControlAdapter(window.View, Dispatcher.CurrentDispatcher, events);
        await using var server = await ControlServer.StartAsync(0, "test-token", adapter, events);
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = server.Endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer test-token" },
        }));

        var options = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["projects_root"] = root }));
        Assert.Equal(root, options.GetProperty("projectsRoot").GetString());

        var created = Json(await client.CallToolAsync("create_project", new Dictionary<string, object?> { ["name"] = "LiveProject" }));
        var project = created.GetProperty("project");
        var projectId = project.GetProperty("id").GetString()!;
        var firstConversation = created.GetProperty("conversationId").GetString()!;
        var firstDocument = created.GetProperty("documentPath").GetString()!;
        Assert.True(created.GetProperty("documentSaved").GetBoolean());
        Assert.True(File.Exists(firstDocument));
        Assert.NotEmpty(File.ReadAllText(firstDocument));

        var state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.Equal(projectId, state.GetProperty("currentProject").GetProperty("id").GetString());
        Assert.False(state.GetProperty("projectNamePending").GetBoolean());

        await client.CallToolAsync("new_conversation", new Dictionary<string, object?>());
        var listed = Json(await client.CallToolAsync("list_projects", new Dictionary<string, object?>()));
        Assert.Equal(projectId, listed[0].GetProperty("id").GetString());
        var associated = Json(await client.CallToolAsync("associate_conversation", new Dictionary<string, object?>
        {
            ["project_id"] = projectId,
        }));
        var secondConversation = associated.GetProperty("conversationId").GetString()!;
        var secondDocument = associated.GetProperty("documentPath").GetString()!;
        Assert.NotEqual(firstConversation, secondConversation);
        Assert.NotEqual(firstDocument, secondDocument);
        Assert.True(File.Exists(secondDocument));

        state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.Equal(projectId, state.GetProperty("currentProject").GetProperty("id").GetString());
        var eventsPage = Json(await client.CallToolAsync("get_events", new Dictionary<string, object?> { ["after_seq"] = 0 }));
        Assert.Contains(eventsPage.GetProperty("events").EnumerateArray(), item =>
            item.GetProperty("type").GetString() == "project_created"
            && item.GetProperty("data").GetProperty("conversation_id").GetString() == firstConversation);
        Assert.Contains(eventsPage.GetProperty("events").EnumerateArray(), item =>
            item.GetProperty("type").GetString() == "project_associated"
            && item.GetProperty("data").GetProperty("conversation_id").GetString() == secondConversation);

        await client.CallToolAsync("new_conversation", new Dictionary<string, object?>());
        var duplicate = await client.CallToolAsync("create_project", new Dictionary<string, object?> { ["name"] = "LiveProject" });
        Assert.True(duplicate.IsError);
        var afterDuplicate = Json(await client.CallToolAsync("get_events", new Dictionary<string, object?> { ["after_seq"] = 0 }));
        var refused = Assert.Single(afterDuplicate.GetProperty("events").EnumerateArray(), item =>
            item.GetProperty("type").GetString() == "project_creation_failed");
        Assert.Contains("existe déjà", refused.GetProperty("data").GetProperty("error").GetString());
        var stillOneProject = Json(await client.CallToolAsync("list_projects", new Dictionary<string, object?>()));
        Assert.Single(stillOneProject.EnumerateArray());

        static JsonElement Json(CallToolResult result) =>
            result.StructuredContent is { } content
                ? JsonSerializer.SerializeToElement(content)
                : JsonDocument.Parse(Assert.IsType<TextContentBlock>(result.Content[0]).Text).RootElement;
    });

    private static async Task<PersonalAssistant.VoiceChat.Control.QuestionResult> Ask(TestWindow window, string text)
    {
        var control = new ControlQuestion(Guid.NewGuid().ToString("N"));
        await window.View.ProcessTextAsync(text, control);
        return await control.Done.Task;
    }
}
