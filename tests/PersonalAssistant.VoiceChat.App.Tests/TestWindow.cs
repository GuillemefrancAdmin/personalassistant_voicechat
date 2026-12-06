using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Updates;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>A real <see cref="MainViewModel"/> on temporary folders, the harness the App command tests share. An empty
/// <c>.env</c> keeps the browser, the voice commands' model and the speaker model out; the waveform display keeps the 3D
/// head's model out; the releases' source is <see cref="Releases"/>; the HTTP client answers 503 without the internet;
/// the notebook opener records what it was asked to start instead of starting it. Every folder written to is under
/// <see cref="Root"/>, which goes away with the window. The microphone's start is replaced as well: the harness counts
/// how often the window asked for it and never captures anything, so <see cref="MainViewModel.Microphone"/>'s rate stays
/// the unset 48 000.</summary>
internal sealed class TestWindow : IDisposable
{
    public readonly FakeReleases Releases = new();
    public int GithubCalls = 0; // the only host the update path could reach
    public readonly List<ProcessStartInfo> NotebookStarts = []; // what a « 📓 Carnet » click would have started
    public int MicrophoneStarts = 0; // how often the window asked for the microphone; nothing is ever captured
    public bool MicrophoneUnavailable; // the microphone fails to start as on a PC with no capture device (can change mid-test)
    public string? ChromePath = null;
    /// <summary>Answers the proxy's NotebookLM calls (<c>/mcp-rest/tools/call</c>) with this tool JSON, given the tool's
    /// name; null keeps the 503 every other request gets.</summary>
    /// <summary>The proxy NotebookLM tools the window called, by name (while <see cref="NotebookTool"/> is set).</summary>
    public readonly List<string> ToolsCalled = [];
    public volatile Func<string, string?>? NotebookTool; // what the fake Chrome finder answers; null means "no Chrome on this PC"
    public readonly MainViewModel View;
    public readonly string Root;
    public readonly string PreferencesPath;
    public readonly string Updates;

    public TestWindow(bool withReleases = false, string? chromePath = null, bool microphoneUnavailable = false, string? sideView = null,
        NotebookSignIn? notebookSignIn = null, bool firstStart = false, string? root = null)
    {
        ChromePath = chromePath;
        MicrophoneUnavailable = microphoneUnavailable;
        // A given root is reused (a second start on the same computer: its preferences and crash reports).
        _ownsRoot = root is null;
        Root = root ?? Path.Combine(Path.GetTempPath(), "pa-vc-command-tests-" + Guid.NewGuid().ToString("N"));
        Updates = Path.Combine(Root, "updates");
        Directory.CreateDirectory(Root);
        PreferencesPath = Path.Combine(Root, "preferences.json");
        var preferencesPath = PreferencesPath;
        // A first start has no preferences file at all (« Mise en route » opens); otherwise the computer is set up.
        if (!firstStart && !File.Exists(preferencesPath)) File.WriteAllText(preferencesPath, sideView is null
            ? """{ "voiceDisplay": "waveform", "face": false }"""
            : $$"""{ "voiceDisplay": "waveform", "face": false, "sideView": "{{sideView}}" }""");
        var http = new HttpClient(new NeverUsedHandler(this));
        // The microphone is never opened for real: the harness counts the request, or answers the way a PC with no
        // capture device does.
        void StartCapture(MicrophoneCapture microphones)
        {
            if (MicrophoneUnavailable) throw new MicrophoneUnavailableException(new InvalidOperationException("no device"));
            MicrophoneStarts++;
        }
        View = new MainViewModel(AppSettings.FromValues(new Dictionary<string, string>()), http, http, preferencesPath,
            appDirectory: Path.Combine(Root, "app"), conversationsRoot: Path.Combine(Root, "conversations"),
            updateSource: withReleases ? Releases : null, updatesFolder: Updates,
            notebookOpener: new NotebookOpener(() => ChromePath, info => NotebookStarts.Add(info)),
            microphoneStarter: StartCapture, notebookSignIn: notebookSignIn, crashDirectory: Path.Combine(Root, "crashes"),
            docsDirectory: Path.Combine(Root, "app"));
    }

    private readonly bool _ownsRoot;

    public void Dispose()
    {
        View.Dispose();
        if (!_ownsRoot) return; // the caller's folder, for a later start
        try { Directory.Delete(Root, true); }
        catch (Exception) { } // a leftover temporary folder must not fail a test
    }

    /// <summary>A published release whose installer stays in memory: the bytes and their SHA-256, given the way GitHub's
    /// asset <c>digest</c> gives it. Nothing goes over the network.</summary>
    internal sealed class FakeReleases : IReleaseSource
    {
        private readonly byte[] installer = Encoding.ASCII.GetBytes("not a real installer");
        private ReleaseCheck latest = new(ReleaseStatus.NotFound, null, "aucune version publiée");

        public int Checks = 0;
        public int Downloads = 0;
        public string? DownloadedTo;
        public TaskCompletionSource<ReleaseCheck>? PendingCheck;

        public void Publish(string tag)
        {
            var name = $"PersonalAssistantVoiceChat-Setup-{tag[1..]}.exe";
            var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(installer));
            latest = new(ReleaseStatus.Ok, new GitHubRelease(tag, ReleaseVersion.FromTag(tag),
                new[] { new ReleaseAsset(1, name, installer.Length, digest) }), null);
        }

        public Task<ReleaseCheck> GetLatestAsync(CancellationToken ct)
        {
            Checks++;
            return PendingCheck?.Task ?? Task.FromResult(latest);
        }

        public async Task<DownloadOutcome> DownloadAsync(ReleaseAsset asset, string path, CancellationToken ct)
        {
            Downloads++;
            DownloadedTo = path;
            await File.WriteAllBytesAsync(path + ".partial", installer, ct).ConfigureAwait(false);
            File.Move(path + ".partial", path, overwrite: true);
            return new(ReleaseStatus.Ok, null);
        }

        public Task<string?> ReadTextAsync(ReleaseAsset asset, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    /// <summary>Answers every request with 503, never reaching the internet, and counts the requests to GitHub's API: the
    /// only host the update path could reach. The assistant's own warm-up probe of the local LLM goes through here as
    /// well, which is why the count is scoped to GitHub rather than to "any request at all".</summary>
    private sealed class NeverUsedHandler(TestWindow owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.Host == "api.github.com") owner.GithubCalls++;
            if (owner.NotebookTool is { } tool && request.RequestUri?.AbsolutePath.EndsWith("/mcp-rest/tools/call") == true && request.Content is not null)
            {
                var name = System.Text.Json.Nodes.JsonNode.Parse(request.Content.ReadAsStringAsync(ct).GetAwaiter().GetResult())?["name"]?.GetValue<string>() ?? "";
                lock (owner.ToolsCalled) owner.ToolsCalled.Add(name);
                if (tool(name) is { } json)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent($$"""{"structuredContent": {{json}}}""", Encoding.UTF8, "application/json"),
                    });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
