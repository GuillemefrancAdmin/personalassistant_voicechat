using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace PersonalAssistant.VoiceChat.Core.Network;

/// <summary>Translates HttpClient exceptions into user-facing error messages for network failures.
/// 
/// Example error messages:
/// - DNS failure: "LiteLLM unreachable: could not resolve hostname 'localaitools'. For remote access via Tailscale, use IP address (100.x.x.x) instead."
/// - Timeout: "Whisper unreachable: request timed out"
/// - Connection refused: "LiteLLM unreachable: connection refused"
/// - HTTP error: "LiteLLM unreachable: HTTP 401"
/// </summary>
public static class NetworkErrorHelper
{
    /// <summary>Describes a network error with specific failure type (DNS, timeout, HTTP status).
    /// For DNS failures, includes a suggestion to use Tailscale IP addresses.
    /// Format: "{serviceName} unreachable: {details}" for consistency with existing error patterns.</summary>
    /// <param name="ex">The exception caught from HttpClient operations</param>
    /// <param name="endpoint">The URL being contacted (e.g. "http://localaitools:4000/v1")</param>
    /// <param name="serviceName">The service name for the error message (e.g. "LiteLLM", "Whisper")</param>
    /// <returns>A user-facing error message describing the specific failure</returns>
    public static string DescribeNetworkError(Exception ex, string endpoint, string serviceName)
    {
        // Extract hostname for DNS-specific messages
        var hostname = ExtractHostname(endpoint);

        // Check if this is an HttpRequestException with specific inner exceptions
        if (ex is HttpRequestException httpEx)
        {
            // DNS resolution failure (hostname not found)
            if (httpEx.InnerException is SocketException { SocketErrorCode: SocketError.HostNotFound })
                return $"{serviceName} unreachable: could not resolve hostname '{hostname}'. " +
                       $"For remote access via Tailscale, use IP address (100.x.x.x) instead.";

            // Other socket errors (connection refused, network unreachable, etc.)
            if (httpEx.InnerException is SocketException sockEx)
                return $"{serviceName} unreachable: {DescribeSocketError(sockEx.SocketErrorCode)}";

            // HTTP error responses
            if (httpEx.StatusCode.HasValue)
                return $"{serviceName} unreachable: HTTP {(int)httpEx.StatusCode}";

            // Generic HTTP request failure - preserve the original message
            return $"{serviceName} unreachable: {ex.Message}";
        }

        // Connection timeout
        if (ex is TaskCanceledException && ex is not OperationCanceledException)
            return $"{serviceName} unreachable: request timed out";

        // Fallback for unexpected exception types
        return $"{serviceName} unreachable: {ex.Message}";
    }

    /// <summary>Extracts the hostname from a URL for display in error messages.</summary>
    private static string ExtractHostname(string endpoint)
    {
        try
        {
            if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
                return uri.Host;
        }
        catch { }
        return endpoint;
    }

    /// <summary>Describes a socket error code in user-friendly terms.</summary>
    private static string DescribeSocketError(SocketError errorCode) => errorCode switch
    {
        SocketError.ConnectionRefused => "connection refused",
        SocketError.NetworkUnreachable => "network unreachable",
        SocketError.TimedOut => "connection timed out",
        SocketError.HostUnreachable => "host unreachable",
        _ => $"network error ({errorCode})"
    };
}
