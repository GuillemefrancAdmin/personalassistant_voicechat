using PersonalAssistant.VoiceChat.Core.Projects;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ProjectRegistryTests
{
    [Fact]
    public void Projects_and_associations_survive_restart_and_root_changes()
    {
        using var dir = new TempDir();
        var firstRoot = Directory.CreateDirectory(dir.File("first")).FullName;
        var secondRoot = Directory.CreateDirectory(dir.File("second")).FullName;
        var path = dir.File("projects.json");
        var registry = new ProjectRegistry(path);
        var first = registry.Register("Jardin", firstRoot);
        registry.Associate("conversation-1", first.Id);
        var second = registry.Register("Maison", secondRoot);
        registry.Associate("conversation-2", second.Id);

        var reopened = new ProjectRegistry(path);
        Assert.Equal(first, reopened.ForConversation("conversation-1"));
        Assert.Equal(second, reopened.ForConversation("conversation-2"));
        Assert.Equal(firstRoot, reopened.Projects[0].Folder);
    }

    [Fact]
    public void Duplicate_association_and_missing_project_folder_are_refused()
    {
        using var dir = new TempDir();
        var folder = Directory.CreateDirectory(dir.File("project")).FullName;
        var path = dir.File("projects.json");
        var registry = new ProjectRegistry(path);
        var project = registry.Register("Jardin", folder);
        registry.Associate("conversation-1", project.Id);
        Assert.Throws<InvalidOperationException>(() => registry.Associate("conversation-1", project.Id));
        Directory.Delete(folder);
        Assert.Throws<DirectoryNotFoundException>(() => registry.Associate("conversation-2", project.Id));
        Assert.Null(new ProjectRegistry(path).ForConversation("conversation-2"));
    }

    [Fact]
    public void Invalid_registry_is_reported_without_discarding_it()
    {
        using var dir = new TempDir();
        var path = dir.File("projects.json");
        File.WriteAllText(path, "{\"projects\": [], \"associations\": [{\"conversationId\":\"c\",\"projectId\":\"missing\"}]}");
        Assert.Throws<InvalidDataException>(() => new ProjectRegistry(path));
        Assert.True(File.Exists(path));
    }
}
