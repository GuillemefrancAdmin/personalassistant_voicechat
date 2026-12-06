using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace PersonalAssistant.VoiceChat.Control;

/// <summary>The local control point: an MCP server (Streamable HTTP) at <c>/mcp</c> on 127.0.0.1 only,
/// where every request must carry the bearer token.</summary>
public sealed class ControlServer : IAsyncDisposable
{
    public const string Path = "/mcp";

    private readonly WebApplication _app;

    private ControlServer(WebApplication app, Uri endpoint)
    {
        _app = app;
        Endpoint = endpoint;
    }

    /// <summary>The address agents connect to, for example <c>http://127.0.0.1:8765/mcp</c>.</summary>
    public Uri Endpoint { get; }

    /// <summary>Starts listening. Port 0 picks a free port (tests). Throws when the port is taken.</summary>
    public static async Task<ControlServer> StartAsync(
        int port, string token, IAssistantController controller, ControlEventLog events,
        Action<string>? log = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        // No configuration file is read, so nothing is watched: by default the host reloads appsettings.json on change with
        // a watcher on the working directory, and a rename there (a build in the folder the app was started from) could
        // end the app with an ArgumentOutOfRangeException inside PhysicalFilesWatcher.
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            Args = ["--hostBuilder:reloadConfigOnChange=false"],
        });
        builder.Logging.ClearProviders(); // a desktop app has no console; calls are logged by the tools
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, port));
        builder.Services.AddSingleton(controller);
        builder.Services.AddSingleton(events);
        builder.Services.AddSingleton(new ControlLog(log ?? (_ => { })));
        builder.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "personalassistant-voicechat", Version = "1.0" })
            .WithHttpTransport(o => o.Stateless = true) // no sessions: each tool call stands alone
            .WithTools<ControlTools>();

        var app = builder.Build();
        var expected = Encoding.UTF8.GetBytes("Bearer " + token);
        app.Use(async (context, next) =>
        {
            var given = Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString());
            if (!CryptographicOperations.FixedTimeEquals(given, expected))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            await next(context).ConfigureAwait(false);
        });
        app.MapMcp(Path);
        await app.StartAsync(ct).ConfigureAwait(false);

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var bound = new Uri(address).Port;
        return new ControlServer(app, new Uri($"http://127.0.0.1:{bound}{Path}"));
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>Where the tools write one line per call (the app log).</summary>
public sealed record ControlLog(Action<string> Write);
