namespace Gannet.Core.Engine;

public static class YouTubeErrorTranslator
{
    private static readonly (string[] Patterns, string Guidance)[] Rules =
    [
        (["members-only", "join this channel"],
            "This video is members-only. Join the channel (or sign in with an account that has channel membership) in your browser, then re-capture the link in Gannet and retry."),
        (["age-restricted", "confirm your age"],
            "This video is age-restricted. Sign in to YouTube in your browser, then re-capture the link in Gannet and retry."),
        (["private video", "this video is private"],
            "This video is private."),
        (["video unavailable", "has been removed", "no longer available"],
            "This video is no longer available."),
        (["not available in your country", "blocked it in your country"],
            "This video isn't available in your region."),
        (["cookies are no longer valid"],
            "YouTube sign-in has expired. Re-capture the link from your browser, then retry."),
        (["requested format is not available"],
            "YouTube didn't offer a downloadable format for this video. Try again or choose a different quality."),
        (["drm", "widevine"],
            "This video is DRM-protected and can't be downloaded."),
        (["confirm you're not a bot", "sign in to confirm"],
            "YouTube requires a sign-in check. Open the video in your browser, complete the check, then retry."),
        (["unsupported url"],
            "This YouTube link isn't supported."),
        (["http error 403", "403 forbidden"],
            "YouTube refused the download request. Re-capture the link from your browser, then retry.")
    ];

    public static string Translate(string? rawError, string fallback = "YouTube download failed. Please try again.")
    {
        if (string.IsNullOrWhiteSpace(rawError))
        {
            return fallback;
        }

        var raw = rawError.Trim();
        var lastLine = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.Trim())
            .LastOrDefault(static line => !string.IsNullOrEmpty(line)) ?? string.Empty;

        var lower = raw.ToLowerInvariant();
        string? guidance = null;
        foreach (var (patterns, message) in Rules)
        {
            if (Array.Exists(patterns, pattern => lower.Contains(pattern, StringComparison.OrdinalIgnoreCase)))
            {
                guidance = message;
                break;
            }
        }

        if (guidance is null)
        {
            return string.IsNullOrEmpty(lastLine) ? fallback : lastLine;
        }

        return $"{guidance}{Environment.NewLine}Details: {lastLine}";
    }
}
