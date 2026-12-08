using System.Net;
using System.Net.Sockets;
using PersonalAssistant.VoiceChat.Core.Checks;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Network;

namespace PersonalAssistant.VoiceChat.Core.Tests.Network;

public class RemoteAccessTests
{
    [Fact]
    public void NetworkErrorHelper_DnsFailure_IncludesSuggestion()
    {
        // DNS failure should include Tailscale IP suggestion
        var socketEx = new SocketException((int)SocketError.HostNotFound);
        var httpEx = new HttpRequestException("Name or service not known", socketEx);
        
        var message = NetworkErrorHelper.DescribeNetworkError(httpEx, "http://localaitools:4000/v1", "LiteLLM");
        
        Assert.Contains("unreachable", message);
        Assert.Contains("localaitools", message);
        Assert.Contains("Tailscale", message);
        Assert.Contains("100.", message); // Tailscale IP format
    }

    [Fact]
    public void NetworkErrorHelper_Timeout_IncludesServiceName()
    {
        // Timeout should show the service name and "unreachable"
        var timeoutEx = new TaskCanceledException("The request timed out");
        
        var message = NetworkErrorHelper.DescribeNetworkError(timeoutEx, "http://whisper.local:8000", "Whisper");
        
        Assert.Contains("unreachable", message);
        Assert.Contains("timed out", message.ToLowerInvariant());
    }

    [Fact]
    public void NetworkErrorHelper_HttpError_ShowsStatus()
    {
        // HTTP error should show status code and unreachable
        var httpEx = new HttpRequestException("Bad Request", null, HttpStatusCode.BadRequest);
        
        var message = NetworkErrorHelper.DescribeNetworkError(httpEx, "http://localhost:4000/v1", "LiteLLM");
        
        Assert.Contains("unreachable", message);
        Assert.Contains("400", message);
    }

    [Fact]
    public void AppSettings_LocalHostname_LogsWarning()
    {
        // Local hostname (no dots) should trigger validation warning but not block startup
        var values = new Dictionary<string, string>
        {
            ["LITELLM_BASE_URL"] = "http://localaitools:4000/v1"
        };
        
        // AppSettings should not throw, just log warning via Trace
        var settings = AppSettings.FromValues(values);
        
        // Settings should load successfully
        Assert.NotNull(settings);
        Assert.Equal("http://localaitools:4000/v1", settings.LiteLlmBaseUrl);
        Assert.Empty(settings.Errors);
    }

    [Fact]
    public void AppSettings_TailscaleIp_NoWarning()
    {
        // Tailscale IP address (100.x.x.x) should not trigger warning
        var values = new Dictionary<string, string>
        {
            ["LITELLM_BASE_URL"] = "http://100.80.123.45:4000/v1"
        };
        
        var settings = AppSettings.FromValues(values);
        
        Assert.NotNull(settings);
        Assert.Equal("http://100.80.123.45:4000/v1", settings.LiteLlmBaseUrl);
        Assert.Empty(settings.Errors);
    }

    [Fact]
    public void NetworkConnectivityCheck_UnreachableEndpoint_ReturnsFailure()
    {
        // Unreachable endpoint should return failure with appropriate error message
        var check = new NetworkConnectivityCheck();
        
        // Use a port that's unlikely to be open
        var result = check.TestEndpoint("http://127.0.0.1:12345", "TestService", TimeSpan.FromSeconds(1));
        
        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
        Assert.Contains("TestService", result.Name, StringComparison.OrdinalIgnoreCase);
    }
}
