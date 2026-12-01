namespace PersonalAssistant.VoiceChat.Core.Updates;

public enum UpdateCheckKind { UpToDate, Ready, Failed, NotConfigured }

/// <summary>The outcome of one check: its kind, the text Réglages and <c>get_state</c> show, and the update ready (if any).</summary>
public sealed record UpdateCheckResult(UpdateCheckKind Kind, string Status, ReadyUpdate? Ready);

/// <summary>Finds new versions: a check 1 minute after <see cref="Start"/>, then every <c>interval</c> (none when it is zero),
/// each only while the option is on and a source (a token) exists; and a check at once on <see cref="CheckNowAsync"/>. A newer
/// release is downloaded and verified (<see cref="UpdateFetcher"/>) and kept as <see cref="Ready"/>. Failures are logged and
/// kept as <see cref="LastStatus"/>; the next interval tries again. Never throws except on cancellation.</summary>
public sealed class UpdateChecker(
    IReleaseSource? source, Version running, string folder, TimeProvider time, Func<bool> enabled, TimeSpan interval,
    Action<string>? log = null) : IDisposable
{
    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(1);
    public const string MissingTokenText = "GITHUB_UPDATE_TOKEN manque dans .env";
    public const string UpToDateText = "À jour";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private ITimer? _timer;
    private readonly object _lock = new();

    public string RunningVersion { get; } = ReleaseVersion.Text(running);
    /// <summary>A token is set: checks can run.</summary>
    public bool Configured => source is not null;
    public DateTimeOffset? LastCheck { get; private set; }
    /// <summary>« À jour », « Version x.y.z prête », the error of the last check, or null before the first.</summary>
    public string? LastStatus { get; private set; }
    public ReadyUpdate? Ready { get; private set; }
    /// <summary>The last check started by the timer (tests await it).</summary>
    public Task? ScheduledCheck { get; private set; }

    /// <summary>A newer installer is ready (once per version).</summary>
    public event Action<ReadyUpdate>? UpdateReady;
    /// <summary>Any check ended (the state above changed).</summary>
    public event Action? StateChanged;

    public static string ReadyText(string version) => $"Version {version} prête";

    public void Start()
    {
        lock (_lock)
        {
            if (_timer is not null || interval <= TimeSpan.Zero) return;
            _timer = time.CreateTimer(_ => OnTimer(), null, FirstCheckDelay, interval);
        }
    }

    private void OnTimer()
    {
        if (source is null || !enabled()) return;
        ScheduledCheck = Task.Run(async () =>
        {
            try { await CheckAsync(CancellationToken.None).ConfigureAwait(false); }
            catch (Exception e) { log?.Invoke("update: check failed: " + e.Message); }
        });
    }

    /// <summary>« Vérifier maintenant »: a check at once, option on or off.</summary>
    public Task<UpdateCheckResult> CheckNowAsync(CancellationToken ct) => CheckAsync(ct);

    private async Task<UpdateCheckResult> CheckAsync(CancellationToken ct)
    {
        if (source is null) return new(UpdateCheckKind.NotConfigured, MissingTokenText, Ready);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = await RunAsync(source, ct).ConfigureAwait(false);
            LastCheck = time.GetUtcNow();
            LastStatus = result.Status;
            log?.Invoke($"update: {result.Status}");
            StateChanged?.Invoke();
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<UpdateCheckResult> RunAsync(IReleaseSource src, CancellationToken ct)
    {
        var latest = await src.GetLatestAsync(ct).ConfigureAwait(false);
        if (latest.Status != ReleaseStatus.Ok || latest.Release is null)
            return Failed(latest.Status switch
            {
                ReleaseStatus.Unauthorized => $"Jeton GitHub refusé : {latest.Error}",
                ReleaseStatus.NotFound => $"Aucune version trouvée : {latest.Error}",
                ReleaseStatus.Network => $"GitHub injoignable : {latest.Error}",
                ReleaseStatus.Timeout => "GitHub ne répond pas (délai dépassé)",
                _ => $"Vérification impossible : {latest.Error}",
            });
        var release = latest.Release;
        if (release.Version is null) return Failed($"Étiquette de version illisible : « {release.Tag} »");
        var version = ReleaseVersion.Text(release.Version);
        if (!ReleaseVersion.IsNewer(release.Version, running))
        {
            UpdateFetcher.CleanOthers(folder, Ready?.InstallerPath);
            return new(UpdateCheckKind.UpToDate, UpToDateText, Ready);
        }
        if (Ready is { } ready && ready.Version == version && File.Exists(ready.InstallerPath))
            return new(UpdateCheckKind.Ready, ReadyText(version), ready);

        var (fetched, error) = await UpdateFetcher.FetchAsync(src, release, folder, ct, log).ConfigureAwait(false);
        if (fetched is null) return Failed($"Mise à jour {version} non prête : {error}");
        Ready = fetched;
        UpdateReady?.Invoke(fetched);
        return new(UpdateCheckKind.Ready, ReadyText(version), fetched);
    }

    private UpdateCheckResult Failed(string status) => new(UpdateCheckKind.Failed, status, Ready);

    public void Dispose()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
