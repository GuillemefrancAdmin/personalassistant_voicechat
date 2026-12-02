using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pavc-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

public class SpeakerProfileStoreTests
{
    private const string Model = "m.onnx";
    private static float[] Vec(params float[] v) => v;

    [Fact]
    public void An_injected_clock_stamps_the_created_date_of_a_new_profile()
    {
        using var dir = new TempDir();
        var path = dir.File("speakers.json");
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(
            new DateTimeOffset(2026, 11, 22, 15, 0, 0, TimeSpan.Zero));
        var store = new SpeakerProfileStore(path, Model, 3, clock);
        var added = store.Add("François", Vec(1, 0, 0));
        Assert.Equal(new DateTimeOffset(2026, 11, 22, 15, 0, 0, TimeSpan.Zero), added.Created);

        // The default stays the system clock: an omitted provider is not a frozen one.
        var wall = new SpeakerProfileStore(dir.File("wall.json"), Model, 3).Add("Marie", Vec(0, 1, 0));
        Assert.True(wall.Created < DateTimeOffset.UtcNow);
    }

    [Fact]
    public void Two_profiles_round_trip_through_the_file()
    {
        using var dir = new TempDir();
        var path = dir.File("speakers.json");
        var store = new SpeakerProfileStore(path, Model, 3);
        var a = store.Add("François", Vec(1, 0, 0));
        store.Add("Marie", Vec(0, 1, 0), samples: 2);

        var reloaded = new SpeakerProfileStore(path, Model, 3);
        Assert.Equal(["François", "Marie"], reloaded.Profiles.Select(p => p.Name));
        Assert.Equal(a.Id, reloaded.Profiles[0].Id);
        Assert.Equal(Vec(0, 1, 0), reloaded.Profiles[1].Embedding);
        Assert.Equal(2, reloaded.Profiles[1].Samples);
        Assert.Null(reloaded.IgnoredReason);
    }

    [Fact]
    public void File_has_the_shared_layout_and_no_audio()
    {
        using var dir = new TempDir();
        var path = dir.File("speakers.json");
        new SpeakerProfileStore(path, Model, 3).Add("François", Vec(1, 0, 0));
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal(Model, root.GetProperty("model").GetString());
        Assert.Equal(3, root.GetProperty("dim").GetInt32());
        var p = root.GetProperty("profiles")[0];
        Assert.Equal(["id", "name", "embedding", "samples", "created"], p.EnumerateObject().Select(x => x.Name));
    }

    [Theory]
    [InlineData("francois")]
    [InlineData("FRANÇOIS")]
    [InlineData("  François ")]
    public void Duplicate_names_are_refused_ignoring_case_and_accents(string again)
    {
        using var dir = new TempDir();
        var store = new SpeakerProfileStore(dir.File("s.json"), Model, 3);
        store.Add("François", Vec(1, 0, 0));
        var e = Assert.Throws<SpeakerProfileException>(() => store.Add(again, Vec(0, 1, 0)));
        Assert.Equal(ProfileError.DuplicateName, e.Error);
        Assert.Single(store.Profiles);
    }

    [Fact]
    public void Empty_and_too_long_names_are_refused()
    {
        using var dir = new TempDir();
        var store = new SpeakerProfileStore(dir.File("s.json"), Model, 3);
        Assert.Equal(ProfileError.EmptyName, Assert.Throws<SpeakerProfileException>(() => store.Add("   ", Vec(1, 0, 0))).Error);
        Assert.Equal(ProfileError.NameTooLong, Assert.Throws<SpeakerProfileException>(() => store.Add(new string('a', 41), Vec(1, 0, 0))).Error);
        store.Add(new string('a', 40), Vec(1, 0, 0));
        Assert.Single(store.Profiles);
    }

    [Fact]
    public void Rename_keeps_the_voice_print_and_checks_duplicates()
    {
        using var dir = new TempDir();
        var path = dir.File("s.json");
        var store = new SpeakerProfileStore(path, Model, 3);
        var a = store.Add("François", Vec(1, 0, 0));
        store.Add("Marie", Vec(0, 1, 0));
        store.Rename(a.Id, "Frank");
        Assert.Equal("Frank", new SpeakerProfileStore(path, Model, 3).Profiles[0].Name);
        Assert.Equal(Vec(1, 0, 0), store.Profiles[0].Embedding);
        Assert.Equal(ProfileError.DuplicateName, Assert.Throws<SpeakerProfileException>(() => store.Rename(a.Id, "marie")).Error);
        store.Rename(a.Id, "frank"); // same profile, only case changes
        Assert.Equal(ProfileError.NotFound, Assert.Throws<SpeakerProfileException>(() => store.Rename("nope", "X")).Error);
    }

    [Fact]
    public void Delete_removes_the_vector_from_the_file()
    {
        using var dir = new TempDir();
        var path = dir.File("s.json");
        var store = new SpeakerProfileStore(path, Model, 3);
        store.Add("François", Vec(1, 0, 0));
        // -0.8125 cannot occur in the file's timestamps (a plain "0.75" did, now and then: …10.7532617…).
        var marie = store.Add("Marie", Vec(0.25f, 0.5f, -0.8125f));
        Assert.Contains("-0.8125", File.ReadAllText(path));
        store.Delete(marie.Id);
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("Marie", text);
        Assert.DoesNotContain("-0.8125", text);
        Assert.Single(new SpeakerProfileStore(path, Model, 3).Profiles);
    }

    [Fact]
    public void Broken_file_is_set_aside_and_treated_as_empty()
    {
        using var dir = new TempDir();
        var path = dir.File("s.json");
        File.WriteAllText(path, "{ not json");
        var store = new SpeakerProfileStore(path, Model, 3);
        Assert.Empty(store.Profiles);
        Assert.NotNull(store.BrokenFileMovedTo);
        Assert.True(File.Exists(store.BrokenFileMovedTo));
        Assert.False(File.Exists(path));
        store.Add("François", Vec(1, 0, 0)); // the app keeps working
        Assert.Single(new SpeakerProfileStore(path, Model, 3).Profiles);
    }

    [Theory]
    [InlineData("other.onnx", 3)]
    [InlineData(Model, 4)]
    public void Profiles_from_another_model_are_ignored_with_a_reason_and_kept_on_disk(string model, int dim)
    {
        using var dir = new TempDir();
        var path = dir.File("s.json");
        new SpeakerProfileStore(path, model, dim).Add("François", new float[dim]);
        var before = File.ReadAllText(path);

        var store = new SpeakerProfileStore(path, Model, 3);
        Assert.Empty(store.Profiles);
        Assert.Contains("autre modèle", store.IgnoredReason);
        Assert.Equal(ProfileError.ModelMismatch, Assert.Throws<SpeakerProfileException>(() => store.Add("Marie", Vec(0, 1, 0))).Error);
        Assert.Equal(before, File.ReadAllText(path));

        store.ResetForeignProfiles();
        store.Add("Marie", Vec(0, 1, 0));
        Assert.Equal(["Marie"], new SpeakerProfileStore(path, Model, 3).Profiles.Select(p => p.Name));
    }

    [Fact]
    public void Missing_file_means_no_profiles_and_creates_the_folder_on_first_save()
    {
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "sub", "s.json");
        var store = new SpeakerProfileStore(path, Model, 3);
        Assert.Empty(store.Profiles);
        store.Add("François", Vec(1, 0, 0));
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(System.IO.Path.GetDirectoryName(path)!, "*.tmp"));
    }

    private static string Fixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = System.IO.Path.Combine(dir.FullName, "tests", "PersonalAssistant.VoiceChat.Core.Tests", "Fixtures", name);
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException(name);
    }

    [Fact]
    public void Reads_a_file_written_by_the_former_web_app()
    {
        // Fixtures/speakers_python.json was written by the former Python web app (speakers.py): profiles
        // enrolled there still load after the cut-over.
        using var dir = new TempDir();
        var copy = dir.File("s.json");
        File.Copy(Fixture("speakers_python.json"), copy);
        var store = new SpeakerProfileStore(copy, Model, 3);
        Assert.Null(store.IgnoredReason);
        Assert.Equal(["François", "Marie"], store.Profiles.Select(p => p.Name));
        Assert.Equal([3, 2], store.Profiles.Select(p => p.Samples));
        Assert.Equal([0.6f, 0.8f, 0f], store.Profiles[0].Embedding);
        Assert.Matches("^[0-9a-f]{32}$", store.Profiles[1].Id);
        store.Add("Luc", Vec(1, 0, 0)); // and can write on top of it
        Assert.Equal(3, new SpeakerProfileStore(copy, Model, 3).Profiles.Count);
    }

    [Fact]
    public void The_dotnet_fixture_still_matches_what_this_store_writes()
    {
        // Fixtures/speakers_dotnet.json was written by this store; check the layout hasn't drifted.
        using var dir = new TempDir();
        var path = dir.File("s.json");
        var store = new SpeakerProfileStore(path, Model, 3);
        store.Add("François", Vec(0.6f, 0.8f, 0f));
        store.Add("Marie", Vec(0f, 0f, 1f), samples: 2);
        using var written = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        using var fixture = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Fixture("speakers_dotnet.json")));
        string Shape(System.Text.Json.JsonElement e) => string.Join(",", e.EnumerateObject().Select(x => x.Name))
            + "|" + string.Join(",", e.GetProperty("profiles")[0].EnumerateObject().Select(x => x.Name));
        Assert.Equal(Shape(fixture.RootElement), Shape(written.RootElement));
        Assert.Equal(fixture.RootElement.GetProperty("model").GetString(), written.RootElement.GetProperty("model").GetString());
    }
}
