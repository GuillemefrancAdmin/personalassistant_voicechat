namespace PersonalAssistant.VoiceChat.Core.Updates;

/// <summary>An installer downloaded and verified, ready to run.</summary>
public sealed record ReadyUpdate(string Version, string Tag, string InstallerPath);

/// <summary>Gets a release's installer into the updates folder and checks it: the <c>.exe</c> asset, verified against the
/// release's <c>&lt;exe&gt;.sha256</c> or else GitHub's <c>digest</c>. An installer already there with the right hash is
/// reused; a mismatch is deleted; once one is ready the other installers in the folder are deleted.</summary>
public static class UpdateFetcher
{
    public const string InstallerPrefix = "PersonalAssistantVoiceChat-Setup";

    public static async Task<(ReadyUpdate? Ready, string? Error)> FetchAsync(
        IReleaseSource source, GitHubRelease release, string folder, CancellationToken ct, Action<string>? log = null)
    {
        if (release.Version is null) return (null, $"étiquette illisible « {release.Tag} »");
        var version = ReleaseVersion.Text(release.Version);
        var exe = Installer(release.Assets);
        if (exe is null) return (null, $"aucun installateur dans la version {release.Tag}");

        string? expected = null;
        var sum = release.Assets.FirstOrDefault(a => a.Name.Equals(exe.Name + ".sha256", StringComparison.OrdinalIgnoreCase))
                  ?? release.Assets.SingleOrDefault(a => a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase));
        if (sum is not null) expected = Sha256File.FromSumFile(await source.ReadTextAsync(sum, ct).ConfigureAwait(false));
        expected ??= Sha256File.FromDigest(exe.Digest);
        if (expected is null) return (null, $"aucune somme SHA-256 pour {exe.Name} : rien n'est proposé");

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Path.GetFileName(exe.Name));
        if (File.Exists(path))
        {
            if (await Sha256File.VerifyOrDeleteAsync(path, expected, ct).ConfigureAwait(false))
            {
                log?.Invoke($"update: {exe.Name} already downloaded and verified");
                CleanOthers(folder, path);
                return (new ReadyUpdate(version, release.Tag, path), null);
            }
            log?.Invoke($"update: {exe.Name} found with another SHA-256, downloaded again");
        }

        log?.Invoke($"update: downloading {exe.Name} ({exe.Size / 1_000_000.0:0.#} MB)");
        var download = await source.DownloadAsync(exe, path, ct).ConfigureAwait(false);
        if (download.Status != ReleaseStatus.Ok) return (null, $"téléchargement de {exe.Name} impossible : {download.Error}");
        if (!await Sha256File.VerifyOrDeleteAsync(path, expected, ct).ConfigureAwait(false))
            return (null, $"SHA-256 de {exe.Name} différente de celle de la version : fichier supprimé");

        CleanOthers(folder, path);
        return (new ReadyUpdate(version, release.Tag, path), null);
    }

    /// <summary>The release's installer: an <c>.exe</c> named like ours, else the only <c>.exe</c>.</summary>
    internal static ReleaseAsset? Installer(IReadOnlyList<ReleaseAsset> assets)
    {
        var exes = assets.Where(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToList();
        return exes.FirstOrDefault(a => a.Name.StartsWith(InstallerPrefix, StringComparison.OrdinalIgnoreCase))
               ?? (exes.Count == 1 ? exes[0] : null);
    }

    /// <summary>Deletes the installers and partial downloads in the folder, except <paramref name="keep"/>.</summary>
    public static void CleanOthers(string folder, string? keep)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            if (keep is not null && string.Equals(Path.GetFullPath(file), Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
            if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
                Sha256File.TryDelete(file);
        }
    }
}
