using System.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Network;

namespace PersonalAssistant.VoiceChat.Core.Checks;

/// <summary>Synchronous test for endpoint reachability, used in diagnostics checks.</summary>
public class NetworkConnectivityCheck
{
    private readonly HttpClient _httpClient;
    
    public NetworkConnectivityCheck(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient();
    }

    /// <summary>Tests if an endpoint is reachable by attempting to open a connection.
    /// Runs synchronously with a 2-second timeout. Never throws; failures are returned as CheckStep with error message.</summary>
    /// <param name="endpoint">The URL to test (e.g. "http://localhost:4000/v1")</param>
    /// <param name="serviceName">The service name for display (e.g. "LiteLLM", "Whisper")</param>
    /// <param name="timeout">Connection timeout; default 2 seconds</param>
    /// <returns>A CheckStep with success status and error message if applicable</returns>
    public CheckStep TestEndpoint(string endpoint, string serviceName, TimeSpan? timeout = null)
    {
        var timeoutMs = timeout?.TotalMilliseconds ?? 2000;
        var t0 = Stopwatch.GetTimestamp();
        
        try
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
                return new CheckStep($"{serviceName.ToLowerInvariant()}-connectivity", $"{serviceName} connectivity", false, 
                    Stopwatch.GetElapsedTime(t0).TotalMilliseconds, 
                    $"Invalid endpoint URL: {endpoint}");

            // Create a request with a very short timeout just to test connectivity
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(timeoutMs));
            using var request = new HttpRequestMessage(HttpMethod.Head, uri);
            
            // Send the request and check the response
            var response = _httpClient.Send(request, cts.Token);
            response.Dispose();
            
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            return new CheckStep($"{serviceName.ToLowerInvariant()}-connectivity", 
                $"{serviceName}: reachable ({ms:F0}ms)", true, ms);
        }
        catch (OperationCanceledException)
        {
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            return new CheckStep($"{serviceName.ToLowerInvariant()}-connectivity", $"{serviceName} connectivity", false,
                ms, NetworkErrorHelper.DescribeNetworkError(
                    new TaskCanceledException("Connection timeout"), endpoint, serviceName));
        }
        catch (HttpRequestException ex)
        {
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            var errorMessage = NetworkErrorHelper.DescribeNetworkError(ex, endpoint, serviceName);
            return new CheckStep($"{serviceName.ToLowerInvariant()}-connectivity", $"{serviceName} connectivity", false,
                ms, errorMessage);
        }
        catch (Exception ex)
        {
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            return new CheckStep($"{serviceName.ToLowerInvariant()}-connectivity", $"{serviceName} connectivity", false,
                ms, $"{serviceName}: {ex.Message}");
        }
    }
}
