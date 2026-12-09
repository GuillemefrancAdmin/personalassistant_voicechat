using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Projects;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ProjectTranscriptTests
{
    [Fact]
    public void Renders_transcripts_and_exchanges_in_chronological_order()
    {
        var conversation = SavedConversation.New(DateTimeOffset.UnixEpoch) with
        {
            TitleOverride = "Projet",
            Entries =
            [
                new SavedEntry { Number = 2, Kind = SavedEntry.TranscriptKind, Text = "Texte dicté", Time = DateTimeOffset.UnixEpoch.AddMinutes(1) },
                new SavedEntry { Number = 1, Kind = SavedEntry.ExchangeKind, Question = "Question ?", Answer = "Réponse.", Time = DateTimeOffset.UnixEpoch },
            ],
        };
        var result = ProjectTranscript.Render(conversation);
        Assert.Contains(conversation.Id, result);
        Assert.Contains("Question ?", result);
        Assert.Contains("Réponse.", result);
        Assert.Contains("Texte dicté", result);
        Assert.True(result.IndexOf("Question ?", StringComparison.Ordinal) < result.IndexOf("Texte dicté", StringComparison.Ordinal));
    }

    [Fact]
    public void Writes_utf8_document_and_updates_it_after_completed_exchanges()
    {
        using var dir = new TempDir();
        var project = new ConversationProject("project-id", "Jardin", Directory.CreateDirectory(dir.File("Jardin")).FullName);
        var conversation = SavedConversation.New(DateTimeOffset.UnixEpoch) with
        {
            Entries = [new SavedEntry { Number = 1, Kind = SavedEntry.ExchangeKind, Question = "Question ?", Answer = "Réponse.", Time = DateTimeOffset.UnixEpoch }],
        };
        var statePath = dir.File("documents.json");
        var writer = new ProjectTranscriptWriter(statePath);
        var path = writer.Write(project, conversation);
        var first = File.ReadAllText(path, System.Text.Encoding.UTF8);
        Assert.Contains("Question ?", first);
        Assert.Contains("Réponse.", first);

        var updated = conversation with
        {
            Entries = [.. conversation.Entries, new SavedEntry
            {
                Number = 2,
                Kind = SavedEntry.TranscriptKind,
                Text = "Texte dicté",
                Time = DateTimeOffset.UnixEpoch.AddMinutes(1),
            }],
        };
        new ProjectTranscriptWriter(statePath).Write(project, updated);
        var second = File.ReadAllText(path, System.Text.Encoding.UTF8);
        Assert.Contains("Texte dicté", second);
        Assert.True(second.IndexOf("Question ?", StringComparison.Ordinal) < second.IndexOf("Texte dicté", StringComparison.Ordinal));
    }

    [Fact]
    public void Writes_distinct_documents_for_distinct_conversations()
    {
        using var dir = new TempDir();
        var project = new ConversationProject("project-id", "Jardin", Directory.CreateDirectory(dir.File("Jardin")).FullName);
        var writer = new ProjectTranscriptWriter(dir.File("documents.json"));
        var first = SavedConversation.New(DateTimeOffset.UnixEpoch) with { Id = "conversation-one" };
        var second = SavedConversation.New(DateTimeOffset.UnixEpoch) with { Id = "conversation-two" };

        var firstPath = writer.Write(project, first);
        var secondPath = writer.Write(project, second);

        Assert.NotEqual(firstPath, secondPath);
        Assert.True(File.Exists(firstPath));
        Assert.True(File.Exists(secondPath));
    }

    [Fact]
    public void Does_not_overwrite_an_externally_edited_document()
    {
        using var dir = new TempDir();
        var project = new ConversationProject("project-id", "Jardin", Directory.CreateDirectory(dir.File("Jardin")).FullName);
        var conversation = SavedConversation.New(DateTimeOffset.UnixEpoch);
        var statePath = dir.File("documents.json");
        var writer = new ProjectTranscriptWriter(statePath);
        var path = writer.Write(project, conversation);
        File.WriteAllText(path, "Modification externe");

        Assert.Throws<ProjectDocumentConflictException>(() =>
            new ProjectTranscriptWriter(statePath).Write(project, conversation with { LastUsed = DateTimeOffset.UnixEpoch.AddDays(1) }));
        Assert.Equal("Modification externe", File.ReadAllText(path));
    }

    [Fact]
    public void Exports_the_conversation_captured_when_an_in_flight_question_started()
    {
        using var dir = new TempDir();
        using var store = new ConversationStore(dir.File("library"));
        var library = new ConversationLibrary(store);
        var ask = library.BeginQuestion(useTurns: false);
        library.StartNew();
        library.AddEntry(ask, new SavedEntry
        {
            Kind = SavedEntry.ExchangeKind,
            Question = "Question commencée avant le changement",
            Answer = "Réponse",
        }, turn: null, conversationOn: false);
        var projectFolder = Directory.CreateDirectory(dir.File("project")).FullName;
        var registry = new ProjectRegistry(dir.File("projects.json"));
        var project = registry.Register("Jardin", projectFolder);
        registry.Associate(ask.ConversationId, project.Id);

        var path = new ProjectTranscriptWriter(dir.File("documents.json"))
            .Write(project, library.Find(ask.ConversationId)!);

        Assert.Contains("Question commencée avant le changement", File.ReadAllText(path));
        Assert.NotEqual(library.Current.Id, ask.ConversationId);
    }

    [Fact]
    public void Recovers_a_document_replaced_before_the_writer_state_was_committed()
    {
        using var dir = new TempDir();
        var project = new ConversationProject("project-id", "Jardin", Directory.CreateDirectory(dir.File("Jardin")).FullName);
        var conversation = SavedConversation.New(DateTimeOffset.UnixEpoch);
        var updated = conversation with
        {
            Entries = [new SavedEntry { Number = 1, Kind = SavedEntry.ExchangeKind, Question = "Nouvelle question", Answer = "Réponse", Time = DateTimeOffset.UnixEpoch }],
        };
        var statePath = dir.File("documents.json");
        var writer = new ProjectTranscriptWriter(statePath);
        var path = writer.Write(project, conversation);
        var state = JsonNode.Parse(File.ReadAllText(statePath))!;
        var documentState = state["documents"]![conversation.Id]!;
        var priorFingerprint = documentState["fingerprint"]!.GetValue<string>();
        var newBytes = new UTF8Encoding(false).GetBytes(ProjectTranscript.Render(updated));
        var pendingFingerprint = Convert.ToHexString(SHA256.HashData(newBytes));
        documentState["pendingFingerprint"] = pendingFingerprint;
        File.WriteAllText(statePath, state.ToJsonString());
        File.WriteAllBytes(path, newBytes);

        var recoveredPath = new ProjectTranscriptWriter(statePath).Write(project, updated);

        Assert.Equal(path, recoveredPath);
        Assert.Equal(ProjectTranscript.Render(updated), File.ReadAllText(path));
        Assert.NotEqual(priorFingerprint, pendingFingerprint);
    }

    [Fact]
    public void Serializes_concurrent_writes_for_one_conversation()
    {
        using var dir = new TempDir();
        var project = new ConversationProject("project-id", "Jardin", Directory.CreateDirectory(dir.File("Jardin")).FullName);
        var writer = new ProjectTranscriptWriter(dir.File("documents.json"));
        var snapshots = Enumerable.Range(1, 12).Select(number => SavedConversation.New(DateTimeOffset.UnixEpoch) with
        {
            Id = "same-conversation",
            Entries = [new SavedEntry
            {
                Number = 1,
                Kind = SavedEntry.ExchangeKind,
                Question = $"Question {number}",
                Answer = $"Réponse {number}",
                Time = DateTimeOffset.UnixEpoch,
            }],
        }).ToArray();
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        Parallel.ForEach(snapshots, snapshot =>
        {
            try { writer.Write(project, snapshot); }
            catch (Exception e) { failures.Enqueue(e); }
        });

        Assert.Empty(failures);
        var content = File.ReadAllText(ProjectTranscriptWriter.DocumentPath(project, "same-conversation"));
        Assert.Contains(snapshots.Select(ProjectTranscript.Render), expected => expected == content);
    }

    [Fact]
    public void A_locked_export_remains_unchanged_when_an_update_fails()
    {
        using var dir = new TempDir();
        var project = new ConversationProject("project-id", "Jardin", Directory.CreateDirectory(dir.File("Jardin")).FullName);
        var conversation = SavedConversation.New(DateTimeOffset.UnixEpoch);
        var statePath = dir.File("documents.json");
        var writer = new ProjectTranscriptWriter(statePath);
        var path = writer.Write(project, conversation);
        var lastSuccessfulDocument = File.ReadAllText(path);
        var updated = conversation with { TitleOverride = "Titre modifié" };
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(() => writer.Write(project, updated));

        Assert.Equal(lastSuccessfulDocument, File.ReadAllText(path));
        Assert.Equal(path, new ProjectTranscriptWriter(statePath).Write(project, conversation));
    }

    [Fact]
    public async Task Retains_export_when_the_conversation_is_deleted_from_the_library()
    {
        using var dir = new TempDir();
        using var store = new ConversationStore(dir.File("library"));
        var library = new ConversationLibrary(store);
        var ask = library.BeginQuestion(useTurns: false);
        library.AddEntry(ask, new SavedEntry { Kind = SavedEntry.ExchangeKind, Question = "Question", Answer = "Réponse" },
            turn: null, conversationOn: false);
        var project = new ConversationProject("project-id", "Jardin", Directory.CreateDirectory(dir.File("Jardin")).FullName);
        var registry = new ProjectRegistry(dir.File("projects.json"));
        var registered = registry.Register(project.Name, project.Folder);
        registry.Associate(ask.ConversationId, registered.Id);
        var path = new ProjectTranscriptWriter(dir.File("documents.json")).Write(registered, library.Find(ask.ConversationId)!);

        registry.RemoveAssociation(ask.ConversationId);
        Assert.True(await library.DeleteAsync(ask.ConversationId));

        Assert.True(File.Exists(path));
        Assert.Contains("Réponse", File.ReadAllText(path));
    }
}
