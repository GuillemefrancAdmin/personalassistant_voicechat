using System.Security.Cryptography;

namespace PersonalAssistant.VoiceChat.Core.Updates;

/// <summary>SHA-256 of a downloaded installer, and the expected value read from a release.</summary>
public static class Sha256File
{
    /// <summary>The file's SHA-256 as 64 lower-case hex digits.</summary>
    public static async Task<string> ComputeAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>The hash in a <c>.sha256</c> file (<c>&lt;hex&gt;  &lt;file name&gt;</c>): its first token when it is 64 hex
    /// digits, lower-cased; otherwise null.</summary>
    public static string? FromSumFile(string? text)
    {
        var first = (text ?? "").TrimStart('﻿').Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return IsHex(first) ? first!.ToLowerInvariant() : null;
    }

    /// <summary>The hash in GitHub's asset <c>digest</c> (<c>sha256:&lt;hex&gt;</c>); null for another algorithm or none.</summary>
    public static string? FromDigest(string? digest)
    {
        const string prefix = "sha256:";
        var d = digest?.Trim() ?? "";
        if (!d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var hex = d[prefix.Length..];
        return IsHex(hex) ? hex.ToLowerInvariant() : null;
    }

    /// <summary>True when the file's hash is <paramref name="expected"/>. Otherwise the file is deleted and false returned.</summary>
    public static async Task<bool> VerifyOrDeleteAsync(string path, string expected, CancellationToken ct)
    {
        var actual = await ComputeAsync(path, ct).ConfigureAwait(false);
        if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return true;
        TryDelete(path);
        return false;
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsHex(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);
}
