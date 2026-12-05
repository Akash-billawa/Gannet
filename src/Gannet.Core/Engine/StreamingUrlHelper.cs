using System;
using System.Text.RegularExpressions;

namespace Gannet.Core.Engine;

public static class StreamingUrlHelper
{
    public static bool IsYouTubeWatchUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        if (host == "youtu.be") return true;
        if (host.EndsWith("youtube.com"))
        {
            var path = uri.AbsolutePath.ToLowerInvariant();
            return path.StartsWith("/watch") || path.StartsWith("/shorts") || path.StartsWith("/live");
        }
        return false;
    }

    public static bool IsStreamingPlatformUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        return host.EndsWith("netflix.com")
            || host.EndsWith("youtube.com") || host == "youtu.be"
            || host.EndsWith("vimeo.com") || host.EndsWith("dailymotion.com")
            || host.EndsWith("tiktok.com") || host.EndsWith("twitch.tv")
            || host.EndsWith("twitter.com") || host.EndsWith("x.com")
            || host.EndsWith("instagram.com") || host.EndsWith("facebook.com");
    }

    public static string NormalizeStreamingUrl(string url, out bool isNetflix)
    {
        isNetflix = false;
        if (string.IsNullOrWhiteSpace(url)) return url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        var host = uri.Host.ToLowerInvariant();
        if (host.EndsWith("netflix.com"))
        {
            isNetflix = true;
            var match = Regex.Match(uri.AbsolutePath, @"/(?:watch|title)/(\d+)");
            if (match.Success)
            {
                var id = match.Groups[1].Value;
                return $"https://www.netflix.com/title/{id}";
            }
        }
        return url;
    }
}
