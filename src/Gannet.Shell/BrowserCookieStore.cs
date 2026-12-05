using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Engine;

namespace Gannet.Shell;

/// <summary>
/// Persistent domain-scoped browser cookie cache. When the browser extension
/// passes authenticated cookies for a capture, they are recorded here so that
/// future downloads or manually pasted stream links for the same domain
/// automatically inherit valid authorization without requiring re-authentication.
/// </summary>
public static class BrowserCookieStore
{
    private static readonly object _gate = new();
    private static readonly Dictionary<string, List<BrowserCookie>> _domainCookies = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loaded;

    private static string StorePath => Path.Combine(ProfileRoot.Root, "cookie-cache.json");

    public static void SaveCookies(IEnumerable<BrowserCookie>? cookies)
    {
        if (cookies is null) return;
        lock (_gate)
        {
            EnsureLoaded();
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var changed = false;
            foreach (var cookie in cookies)
            {
                if (string.IsNullOrWhiteSpace(cookie.Domain) || string.IsNullOrWhiteSpace(cookie.Name)) continue;
                if (cookie.ExpirationDate is { } exp && exp < now) continue;

                var domain = NormalizeDomain(cookie.Domain);
                if (!_domainCookies.TryGetValue(domain, out var list))
                {
                    list = new List<BrowserCookie>();
                    _domainCookies[domain] = list;
                }
                var existing = list.FindIndex(c => string.Equals(c.Name, cookie.Name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(c.Path, cookie.Path, StringComparison.OrdinalIgnoreCase));
                if (existing >= 0)
                {
                    list[existing] = cookie;
                }
                else
                {
                    list.Add(cookie);
                }
                changed = true;
            }
            if (changed) Persist();
        }
    }

    public static IReadOnlyList<BrowserCookie> GetCookiesForHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return Array.Empty<BrowserCookie>();
        lock (_gate)
        {
            EnsureLoaded();
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var result = new List<BrowserCookie>();
            var normalizedHost = NormalizeDomain(host);

            foreach (var (domain, list) in _domainCookies)
            {
                if (normalizedHost.Equals(domain, StringComparison.OrdinalIgnoreCase)
                    || normalizedHost.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)
                    || domain.EndsWith("." + normalizedHost, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var c in list)
                    {
                        if (c.ExpirationDate is { } exp && exp < now) continue;
                        if (!result.Any(r => string.Equals(r.Name, c.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            result.Add(c);
                        }
                    }
                }
            }
            return result;
        }
    }

    private static string NormalizeDomain(string raw) => raw.Trim().TrimStart('.').ToLowerInvariant();

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (File.Exists(StorePath))
            {
                var text = File.ReadAllText(StorePath);
                var items = JsonSerializer.Deserialize<List<BrowserCookie>>(text);
                if (items is not null)
                {
                    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    foreach (var c in items)
                    {
                        if (c.ExpirationDate is { } exp && exp < now) continue;
                        var domain = NormalizeDomain(c.Domain);
                        if (!_domainCookies.TryGetValue(domain, out var list))
                        {
                            list = new List<BrowserCookie>();
                            _domainCookies[domain] = list;
                        }
                        list.Add(c);
                    }
                }
            }
        }
        catch { }
    }

    private static void Persist()
    {
        try
        {
            var all = _domainCookies.Values.SelectMany(x => x).ToList();
            var json = JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(StorePath, json);
        }
        catch { }
    }
}
