using System.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Projects;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ProjectFoldersTests
{
    [Theory]
    [InlineData("../other")]
    [InlineData("..")]
    [InlineData("dir\\child")]
    [InlineData("CON.txt")]
    [InlineData("lpt1")]
    [InlineData("COM¹")]
    [InlineData("name.")]
    [InlineData("name ")]
    public void Invalid_windows_names_are_refused(string name)
    {
        using var root = new TempDir();
        Assert.Throws<ArgumentException>(() => ProjectFolders.Create(root.Path, name));
        Assert.Empty(Directory.GetFileSystemEntries(root.Path));
    }

    [Fact]
    public void Existing_file_or_folder_and_missing_root_are_refused()
    {
        using var root = new TempDir();
        File.WriteAllText(root.File("file"), "keep");
        Directory.CreateDirectory(root.File("folder"));
        Assert.Throws<IOException>(() => ProjectFolders.Create(root.Path, "file"));
        Assert.Throws<IOException>(() => ProjectFolders.Create(root.Path, "folder"));
        Assert.Throws<DirectoryNotFoundException>(() => ProjectFolders.Create(root.File("missing"), "project"));
        Assert.Equal("keep", File.ReadAllText(root.File("file")));
    }

    [Fact]
    public async Task Only_one_concurrent_creation_succeeds()
    {
        using var root = new TempDir();
        async Task<bool> Create() => await Task.Run(() =>
        {
            try { ProjectFolders.Create(root.Path, "same"); return true; }
            catch (IOException) { return false; }
        });
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Create()));
        Assert.Equal(1, results.Count(x => x));
    }

    [Fact]
    public void Existing_junction_is_not_followed_or_replaced()
    {
        using var root = new TempDir();
        using var outside = new TempDir();
        var link = root.File("junction");
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("$ErrorActionPreference = 'Stop'; New-Item -ItemType Junction -Path $env:PAVC_TEST_LINK -Target $env:PAVC_TEST_TARGET | Out-Null");
        start.Environment["PAVC_TEST_LINK"] = link;
        start.Environment["PAVC_TEST_TARGET"] = outside.Path;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("PowerShell did not start.");
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        try
        {
            Assert.True((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0);
            Assert.Throws<IOException>(() => ProjectFolders.Create(root.Path, "junction"));
            Assert.Empty(Directory.GetFileSystemEntries(outside.Path));
        }
        finally { Directory.Delete(link); }
    }
}
