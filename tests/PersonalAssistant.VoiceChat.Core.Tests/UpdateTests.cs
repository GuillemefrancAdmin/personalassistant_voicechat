using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using PersonalAssistant.VoiceChat.Core.Updates;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ReleaseVersionTests
{
    [Theory]
    [InlineData("v0.1.46", "0.1.45+abc123", true)]
    [InlineData("v0.1.45", "0.1.45+abc123", false)]
    [InlineData("v0.1.44", "0.1.45", false)]
    [InlineData("0.2.0", "0.1.45", true)]
    [InlineData("v0.1.10", "0.1.9", true)]
    public void Newer_equal_and_older_releases(string tag, string running, bool newer)
    {
        Assert.Equal(newer, ReleaseVersion.IsNewer(ReleaseVersion.FromTag(tag)!, ReleaseVersion.FromAppVersion(running)!));
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("v")]
    [InlineData("")]
    [InlineData("release-1")]
    public void Unparsable_tag_gives_null(string tag) => Assert.Null(ReleaseVersion.FromTag(tag));

    [Fact]
    public void Text_is_three_parts() => Assert.Equal("0.2.0", ReleaseVersion.Text(ReleaseVersion.FromTag("v0.2")!));
}

public class GitHubReleaseClientTests
{
    private const string Repo = "owner/repo";

    internal static string ReleaseJson(string tag, string? digest = null, bool withSum = true) => JsonSerializer.Serialize(new
    {
        tag_name = tag,
        draft = false,
        assets = withSum
            ? new object[]
            {
                new { id = 11, name = $"PersonalAssistantVoiceChat-Setup-{tag[1..]}.exe", size = 5, digest },
                new { id = 12, name = $"PersonalAssistantVoiceChat-Setup-{tag[1..]}.exe.sha256", size = 80, digest = (string?)null },
            }
            : [new { id = 11, name = $"PersonalAssistantVoiceChat-Setup-{tag[1..]}.exe", size = 5, digest }],
    });

    private static GitHubReleaseClient Client(FakeHandler handler) => new(new HttpClient(handler), Repo, "tok");

    [Fact]
    public async Task Latest_release_is_read_with_the_token()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.Json(HttpStatusCode.OK, ReleaseJson("v0.1.46", "sha256:" + new string('a', 64)))));
        var check = await Client(handler).GetLatestAsync(default);
        Assert.Equal(ReleaseStatus.Ok, check.Status);
        Assert.Equal(new Version(0, 1, 46), check.Release!.Version);
        Assert.Equal(2, check.Release.Assets.Count);
        Assert.Equal("sha256:" + new string('a', 64), check.Release.Assets[0].Digest);
        var req = Assert.Single(handler.Requests);
        Assert.Equal("https://api.github.com/repos/owner/repo/releases/latest", req.Uri.ToString());
        Assert.Equal("Bearer tok", req.Authorization);
        Assert.Contains("application/vnd.github+json", req.Header("Accept"));
        Assert.NotNull(req.Header("User-Agent"));
    }

    [Fact]
    public async Task Unparsable_tag_is_kept_without_a_version()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.Json(HttpStatusCode.OK, "{\"tag_name\":\"nightly\",\"assets\":[]}")));
        var check = await Client(handler).GetLatestAsync(default);
        Assert.Equal(ReleaseStatus.Ok, check.Status);
        Assert.Null(check.Release!.Version);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ReleaseStatus.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound, ReleaseStatus.NotFound)]
    [InlineData(HttpStatusCode.BadGateway, ReleaseStatus.Error)]
    public async Task Http_failures_are_outcomes(HttpStatusCode code, ReleaseStatus expected)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.Json(code, "{\"message\":\"Bad credentials\"}")));
        var check = await Client(handler).GetLatestAsync(default);
        Assert.Equal(expected, check.Status);
        Assert.Null(check.Release);
        Assert.NotNull(check.Error);
    }

    [Fact]
    public async Task Network_failure_is_an_outcome()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("no route"));
        var check = await Client(handler).GetLatestAsync(default);
        Assert.Equal(ReleaseStatus.Network, check.Status);
        Assert.Contains("no route", check.Error);
    }

    [Fact]
    public async Task Download_follows_the_redirect_without_the_token_and_goes_through_partial()
    {
        var handler = new FakeHandler((r, _) =>
        {
            if (r.Uri.Host == "api.github.com")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://objects.githubusercontent.com/signed/file?sig=1");
                return Task.FromResult(redirect);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes("setup")) });
        });
        var dir = Path.Combine(Path.GetTempPath(), "pavc-upd-" + Guid.NewGuid());
        var path = Path.Combine(dir, "Setup.exe");
        var outcome = await Client(handler).DownloadAsync(new ReleaseAsset(11, "Setup.exe", 5, null), path, default);
        Assert.Equal(ReleaseStatus.Ok, outcome.Status);
        Assert.Equal("setup", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".partial"));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("https://api.github.com/repos/owner/repo/releases/assets/11", handler.Requests[0].Uri.ToString());
        Assert.Equal("Bearer tok", handler.Requests[0].Authorization);
        Assert.Contains("application/octet-stream", handler.Requests[0].Header("Accept"));
        Assert.Null(handler.Requests[1].Authorization);
    }

    [Fact]
    public async Task Download_401_leaves_no_file()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.Json(HttpStatusCode.Unauthorized, "{}")));
        var path = Path.Combine(Path.GetTempPath(), "pavc-upd-" + Guid.NewGuid(), "Setup.exe");
        var outcome = await Client(handler).DownloadAsync(new ReleaseAsset(11, "Setup.exe", 5, null), path, default);
        Assert.Equal(ReleaseStatus.Unauthorized, outcome.Status);
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".partial"));
    }
}

public class Sha256FileTests
{
    [Fact]
    public void Hash_is_read_from_a_sum_file_and_from_a_digest()
    {
        var hex = new string('A', 64);
        Assert.Equal(hex.ToLowerInvariant(), Sha256File.FromSumFile($"{hex}  Setup.exe\n"));
        Assert.Equal(hex.ToLowerInvariant(), Sha256File.FromDigest("sha256:" + hex));
        Assert.Null(Sha256File.FromSumFile("not a hash"));
        Assert.Null(Sha256File.FromDigest("sha512:" + hex));
        Assert.Null(Sha256File.FromDigest(null));
    }

    [Fact]
    public async Task Mismatch_deletes_the_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "pavc-sha-" + Guid.NewGuid());
        File.WriteAllText(path, "setup");
        Assert.False(await Sha256File.VerifyOrDeleteAsync(path, new string('0', 64), default));
        Assert.False(File.Exists(path));
    }
}

/// <summary>Releases served from memory: the installer's bytes and how its hash is published.</summary>
internal sealed class FakeReleaseSource : IReleaseSource
{
    public ReleaseCheck Latest = new(ReleaseStatus.Ok, null, null);
    public byte[] Installer = Encoding.ASCII.GetBytes("setup-bytes");
    public string? SumText;
    public int Checks, Downloads;

    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>A release <paramref name="tag"/> whose installer's hash is in a .sha256 (or only in the digest).</summary>
    public void Publish(string tag, bool sumFile = true, string? hashOverride = null)
    {
        var name = $"PersonalAssistantVoiceChat-Setup-{tag[1..]}.exe";
        var hash = hashOverride ?? Hash(Installer);
        var assets = new List<ReleaseAsset> { new(1, name, Installer.Length, sumFile ? null : "sha256:" + hash) };
        if (sumFile) assets.Add(new ReleaseAsset(2, name + ".sha256", 80, null));
        SumText = sumFile ? $"{hash}  {name}\n" : null;
        Latest = new(ReleaseStatus.Ok, new GitHubRelease(tag, ReleaseVersion.FromTag(tag), assets), null);
    }

    public Task<ReleaseCheck> GetLatestAsync(CancellationToken ct) { Checks++; return Task.FromResult(Latest); }

    public async Task<DownloadOutcome> DownloadAsync(ReleaseAsset asset, string path, CancellationToken ct)
    {
        Downloads++;
        await File.WriteAllBytesAsync(path + ".partial", Installer, ct);
        File.Move(path + ".partial", path, true);
        return new(ReleaseStatus.Ok, null);
    }

    public Task<string?> ReadTextAsync(ReleaseAsset asset, CancellationToken ct) => Task.FromResult(SumText);
}

public class UpdateFetcherTests
{
    private static string Folder() => Path.Combine(Path.GetTempPath(), "pavc-updates-" + Guid.NewGuid());

    [Fact]
    public async Task Hash_from_the_sum_file_makes_it_ready_and_older_installers_are_deleted()
    {
        var folder = Folder();
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "PersonalAssistantVoiceChat-Setup-0.1.44.exe"), "old");
        var src = new FakeReleaseSource();
        src.Publish("v0.1.46");
        var (ready, error) = await UpdateFetcher.FetchAsync(src, src.Latest.Release!, folder, default);
        Assert.Null(error);
        Assert.Equal("0.1.46", ready!.Version);
        Assert.True(File.Exists(ready.InstallerPath));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Hash_from_the_digest_when_there_is_no_sum_file()
    {
        var src = new FakeReleaseSource();
        src.Publish("v0.1.46", sumFile: false);
        var (ready, error) = await UpdateFetcher.FetchAsync(src, src.Latest.Release!, Folder(), default);
        Assert.Null(error);
        Assert.NotNull(ready);
    }

    [Fact]
    public async Task Mismatch_deletes_the_download_and_offers_nothing()
    {
        var folder = Folder();
        var src = new FakeReleaseSource();
        src.Publish("v0.1.46", hashOverride: new string('0', 64));
        var (ready, error) = await UpdateFetcher.FetchAsync(src, src.Latest.Release!, folder, default);
        Assert.Null(ready);
        Assert.Contains("SHA-256", error);
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task No_hash_at_all_offers_nothing()
    {
        var src = new FakeReleaseSource();
        src.Publish("v0.1.46", sumFile: false);
        var release = src.Latest.Release! with { Assets = [src.Latest.Release!.Assets[0] with { Digest = null }] };
        var (ready, error) = await UpdateFetcher.FetchAsync(src, release, Folder(), default);
        Assert.Null(ready);
        Assert.Equal(0, src.Downloads);
        Assert.Contains("SHA-256", error);
    }
}

public class UpdateCheckerTests
{
    private static readonly Version Running = new(0, 1, 45);
    private static string Folder() => Path.Combine(Path.GetTempPath(), "pavc-checker-" + Guid.NewGuid());

    private static (UpdateChecker Checker, FakeTimeProvider Time) Make(FakeReleaseSource? src, Func<bool>? enabled = null, double hours = 6, string? folder = null)
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-01T12:00:00Z"));
        var checker = new UpdateChecker(src, Running, folder ?? Folder(), time, enabled ?? (() => true), TimeSpan.FromHours(hours));
        checker.Start();
        return (checker, time);
    }

    private static async Task Tick(UpdateChecker c, FakeTimeProvider time, TimeSpan by)
    {
        var before = c.ScheduledCheck;
        time.Advance(by);
        if (c.ScheduledCheck is { } t && t != before) await t;
    }

    [Fact]
    public async Task First_check_one_minute_after_start_then_every_interval()
    {
        var src = new FakeReleaseSource();
        src.Publish("v0.1.45");
        var (c, time) = Make(src);
        await Tick(c, time, TimeSpan.FromSeconds(59));
        Assert.Equal(0, src.Checks);
        await Tick(c, time, TimeSpan.FromSeconds(1));
        Assert.Equal(1, src.Checks);
        Assert.Equal(UpdateChecker.UpToDateText, c.LastStatus);
        await Tick(c, time, TimeSpan.FromHours(6));
        Assert.Equal(2, src.Checks);
    }

    [Fact]
    public async Task No_check_without_token_or_with_the_option_off()
    {
        var (noToken, t1) = Make(null);
        await Tick(noToken, t1, TimeSpan.FromHours(7));
        Assert.Null(noToken.LastCheck);
        Assert.Equal(UpdateCheckKind.NotConfigured, (await noToken.CheckNowAsync(default)).Kind);
        Assert.Equal(UpdateChecker.MissingTokenText, (await noToken.CheckNowAsync(default)).Status);

        var src = new FakeReleaseSource();
        src.Publish("v0.1.46");
        var on = false;
        var (off, t2) = Make(src, () => on);
        await Tick(off, t2, TimeSpan.FromHours(7));
        Assert.Equal(0, src.Checks);
        on = true;
        await Tick(off, t2, TimeSpan.FromHours(6));
        Assert.Equal(1, src.Checks);
    }

    [Fact]
    public async Task Zero_hours_never_checks_on_its_own_but_check_now_works()
    {
        var src = new FakeReleaseSource();
        src.Publish("v0.1.46");
        var (c, time) = Make(src, hours: 0);
        await Tick(c, time, TimeSpan.FromDays(2));
        Assert.Equal(0, src.Checks);
        var result = await c.CheckNowAsync(default);
        Assert.Equal(UpdateCheckKind.Ready, result.Kind);
        Assert.Equal("Version 0.1.46 prête", result.Status);
    }

    [Fact]
    public async Task Failure_is_kept_and_retried_at_the_next_interval()
    {
        var src = new FakeReleaseSource { Latest = new(ReleaseStatus.Unauthorized, null, "jeton refusé (401)") };
        var (c, time) = Make(src);
        await Tick(c, time, TimeSpan.FromMinutes(1));
        Assert.Contains("401", c.LastStatus);
        Assert.Null(c.Ready);
        src.Publish("v0.1.46");
        await Tick(c, time, TimeSpan.FromHours(6));
        Assert.Equal(2, src.Checks);
        Assert.Equal("0.1.46", c.Ready!.Version);
    }

    [Fact]
    public async Task Newer_release_is_ready_once_and_a_verified_download_is_reused()
    {
        var folder = Folder();
        var src = new FakeReleaseSource();
        src.Publish("v0.1.46");
        var (c, _) = Make(src, folder: folder);
        var events = new List<string>();
        c.UpdateReady += u => events.Add(u.Version);
        await c.CheckNowAsync(default);
        await c.CheckNowAsync(default);
        Assert.Equal(["0.1.46"], events);
        Assert.Equal(1, src.Downloads);

        // A restart: a new checker finds the installer already downloaded and verified.
        var (again, _) = Make(src, folder: folder);
        var result = await again.CheckNowAsync(default);
        Assert.Equal(UpdateCheckKind.Ready, result.Kind);
        Assert.Equal(1, src.Downloads);
    }

    [Fact]
    public async Task Equal_release_downloads_nothing()
    {
        var src = new FakeReleaseSource();
        src.Publish("v0.1.45");
        var (c, _) = Make(src);
        var result = await c.CheckNowAsync(default);
        Assert.Equal(UpdateCheckKind.UpToDate, result.Kind);
        Assert.Equal(0, src.Downloads);
        Assert.Null(c.Ready);
    }
}

public class UpdateBannerTests
{
    [Fact]
    public void Nothing_ready_shows_nothing()
    {
        Assert.False(new UpdateBanner().Shows(null, installing: false));
    }

    [Fact]
    public void A_ready_version_shows_until_plus_tard()
    {
        var banner = new UpdateBanner();
        Assert.True(banner.Shows("0.1.47", installing: false));
        banner.Dismiss("0.1.47"); // « Plus tard »
        Assert.False(banner.Shows("0.1.47", installing: false));
        Assert.Equal("0.1.47", banner.Dismissed);
    }

    [Fact]
    public void A_newer_version_shows_again_after_plus_tard()
    {
        var banner = new UpdateBanner();
        banner.Dismiss("0.1.47");
        Assert.True(banner.Shows("0.1.48", installing: false));
    }

    [Fact]
    public void Starting_again_shows_the_banner_again()
    {
        var before = new UpdateBanner();
        before.Dismiss("0.1.47");
        // A restart is a new object: the choice is not kept.
        Assert.True(new UpdateBanner().Shows("0.1.47", installing: false));
    }

    [Fact]
    public void An_install_in_progress_keeps_the_banner_visible()
    {
        var banner = new UpdateBanner();
        banner.Dismiss("0.1.47");
        Assert.True(banner.Shows("0.1.47", installing: true));
    }
}
