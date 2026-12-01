using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PersonalAssistant.VoiceChat.Core.Updates;

/// <summary>How a call to GitHub ended.</summary>
public enum ReleaseStatus { Ok, Unauthorized, NotFound, Network, Timeout, Error }

/// <summary>A file attached to a release.</summary>
public sealed record ReleaseAsset(long Id, string Name, long Size, string? Digest);

/// <summary>A published release: its tag, the tag's version (null when it doesn't parse) and its files.</summary>
public sealed record GitHubRelease(string Tag, Version? Version, IReadOnlyList<ReleaseAsset> Assets);

/// <summary>The latest release, or the reason there is none.</summary>
public sealed record ReleaseCheck(ReleaseStatus Status, GitHubRelease? Release, string? Error);

/// <summary>How a download ended; the file exists at the requested path only when <see cref="Status"/> is Ok.</summary>
public sealed record DownloadOutcome(ReleaseStatus Status, string? Error);

/// <summary>Where releases come from (GitHub, or a fake in tests).</summary>
public interface IReleaseSource
{
    Task<ReleaseCheck> GetLatestAsync(CancellationToken ct);
    /// <summary>Downloads the asset to <paramref name="path"/> through <c>&lt;path&gt;.partial</c>, renamed once complete.</summary>
    Task<DownloadOutcome> DownloadAsync(ReleaseAsset asset, string path, CancellationToken ct);
    /// <summary>A small text asset (a <c>.sha256</c>), or null when it can't be read.</summary>
    Task<string?> ReadTextAsync(ReleaseAsset asset, CancellationToken ct);
}

/// <summary>GitHub Releases of one repo, read with a (read-only, fine-grained) token. Assets are fetched from the API, which
/// redirects to signed storage: redirects are followed here, and the token is not sent to the redirect's address.
/// Never throws except on cancellation by the caller's token. Give it an <see cref="HttpClient"/> that does not follow
/// redirects itself (<c>AllowAutoRedirect = false</c>).</summary>
public sealed class GitHubReleaseClient(HttpClient http, string repo, string token, string apiBase = "https://api.github.com") : IReleaseSource
{
    public static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);
    private const int MaxRedirects = 5;
    private const string UserAgent = "PersonalAssistantVoiceChat-Updater";

    private string Api => apiBase.TrimEnd('/');

    public async Task<ReleaseCheck> GetLatestAsync(CancellationToken ct)
    {
        var (status, error, body) = await GetStringAsync(new Uri($"{Api}/repos/{repo}/releases/latest"), "application/vnd.github+json", ApiTimeout, ct).ConfigureAwait(false);
        if (status != ReleaseStatus.Ok) return new(status, null, error);
        try
        {
            var json = JsonNode.Parse(body!)?.AsObject() ?? throw new JsonException("empty");
            var tag = json["tag_name"]?.GetValue<string>() ?? throw new JsonException("no tag_name");
            var assets = new List<ReleaseAsset>();
            if (json["assets"] is JsonArray array)
                foreach (var a in array.OfType<JsonObject>())
                {
                    if (a["id"] is not JsonValue idv || !idv.TryGetValue<long>(out var id)) continue;
                    var name = a["name"]?.GetValue<string>() ?? "";
                    var size = a["size"] is JsonValue sv && sv.TryGetValue<long>(out var s) ? s : 0;
                    var digest = a["digest"] is JsonValue dv && dv.TryGetValue<string>(out var d) ? d : null;
                    assets.Add(new ReleaseAsset(id, name, size, digest));
                }
            return new(ReleaseStatus.Ok, new GitHubRelease(tag, ReleaseVersion.FromTag(tag), assets), null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return new(ReleaseStatus.Error, null, "réponse de GitHub illisible : " + e.Message);
        }
    }

    public async Task<string?> ReadTextAsync(ReleaseAsset asset, CancellationToken ct)
    {
        var (status, _, body) = await GetStringAsync(AssetUri(asset), "application/octet-stream", ApiTimeout, ct).ConfigureAwait(false);
        return status == ReleaseStatus.Ok ? body : null;
    }

    public async Task<DownloadOutcome> DownloadAsync(ReleaseAsset asset, string path, CancellationToken ct)
    {
        var partial = path + ".partial";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DownloadTimeout);
        try
        {
            using var response = await SendAsync(AssetUri(asset), "application/octet-stream", timeout.Token).ConfigureAwait(false);
            if (Failure(response) is { } failure) return new(failure.Status, failure.Error);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                await response.Content.CopyToAsync(file, timeout.Token).ConfigureAwait(false);
            File.Move(partial, path, overwrite: true);
            return new(ReleaseStatus.Ok, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Sha256File.TryDelete(partial);
            return new(ReleaseStatus.Timeout, "délai dépassé");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            Sha256File.TryDelete(partial);
            return new(e is HttpRequestException ? ReleaseStatus.Network : ReleaseStatus.Error, e.Message);
        }
        catch (OperationCanceledException)
        {
            Sha256File.TryDelete(partial);
            throw;
        }
    }

    private Uri AssetUri(ReleaseAsset asset) => new($"{Api}/repos/{repo}/releases/assets/{asset.Id}");

    private async Task<(ReleaseStatus Status, string? Error, string? Body)> GetStringAsync(Uri uri, string accept, TimeSpan limit, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        try
        {
            using var response = await SendAsync(uri, accept, timeout.Token).ConfigureAwait(false);
            if (Failure(response) is { } failure) return (failure.Status, failure.Error, null);
            return (ReleaseStatus.Ok, null, await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (ReleaseStatus.Timeout, "délai dépassé", null);
        }
        catch (HttpRequestException e)
        {
            return (ReleaseStatus.Network, e.Message, null);
        }
    }

    /// <summary>Sends a GET, following redirects: the token goes only to the API's own host.</summary>
    private async Task<HttpResponseMessage> SendAsync(Uri uri, string accept, CancellationToken ct)
    {
        var apiHost = new Uri(Api).Host;
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd(accept);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            if (token.Length > 0 && string.Equals(uri.Host, apiHost, StringComparison.OrdinalIgnoreCase))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (code is < 300 or >= 400 || response.Headers.Location is not { } location || hop >= MaxRedirects) return response;
            response.Dispose();
            uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
        }
    }

    private static (ReleaseStatus Status, string Error)? Failure(HttpResponseMessage response) => response.StatusCode switch
    {
        HttpStatusCode.OK => null,
        HttpStatusCode.Unauthorized => (ReleaseStatus.Unauthorized, "jeton refusé (401)"),
        HttpStatusCode.Forbidden => (ReleaseStatus.Unauthorized, "accès refusé (403)"),
        HttpStatusCode.NotFound => (ReleaseStatus.NotFound, "dépôt ou version introuvable (404)"),
        var s => (ReleaseStatus.Error, $"réponse {(int)s} de GitHub"),
    };
}
