namespace PersonalAssistant.VoiceChat.Core.Updates;

/// <summary>Versions compared on <c>x.y.z</c>: a release tag (<c>v0.1.46</c>) and the running app's informational version
/// (<c>0.1.45+&lt;commit&gt;</c>).</summary>
public static class ReleaseVersion
{
    /// <summary>The version of a tag such as <c>v0.1.46</c> (or <c>0.1.46</c>); null when it doesn't parse.</summary>
    public static Version? FromTag(string? tag)
    {
        var t = tag?.Trim() ?? "";
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        return Parse(t);
    }

    /// <summary>The version of <c>AppVersion</c> without its <c>+commit</c> (or <c>-pre</c>) suffix; null when it doesn't parse.</summary>
    public static Version? FromAppVersion(string? appVersion)
    {
        var t = appVersion?.Trim() ?? "";
        var cut = t.IndexOfAny(['+', '-', ' ']);
        if (cut >= 0) t = t[..cut];
        return Parse(t);
    }

    /// <summary>The release is newer than the running version.</summary>
    public static bool IsNewer(Version release, Version running) => Normalize(release) > Normalize(running);

    /// <summary><c>x.y.z</c> as text (a missing <c>z</c> reads 0).</summary>
    public static string Text(Version v) => Normalize(v).ToString(3);

    private static Version? Parse(string text)
    {
        if (text.Length == 0 || !Version.TryParse(text, out var v)) return null;
        return Normalize(v);
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
