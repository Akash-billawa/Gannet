using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Models;

namespace Gannet.Shell;

/// <summary>
/// Legacy domain-scoped browser cookie cache reader. Plaintext cookie values
/// discovered on disk are migrated in place to DPAPI-protected values on first
/// read while returning clear values to callers.
/// </summary>
public static class BrowserCookieStore
{
    private static readonly object _gate = new();
    private static readonly Dictionary<string, List<BrowserCookie>> _domainCookies = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loaded;

    private static string StorePath => Path.Combine(ProfileRoot.Root, "cookie-cache.json");

    internal static void ResetForTesting()
    {
        lock (_gate)
        {
            _domainCookies.Clear();
            _loaded = false;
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
            if (!File.Exists(StorePath)) return;
            var text = File.ReadAllText(StorePath);
            var items = JsonSerializer.Deserialize<List<BrowserCookie>>(text);
            if (items is null) return;

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var toPersist = new List<BrowserCookie>(items.Count);
            var hadPlaintext = false;
            var protectFailed = false;

            foreach (var c in items)
            {
                if (c is null) continue;
                var rawValue = c.Value ?? "";
                var persistedValue = rawValue;
                if (!string.IsNullOrEmpty(rawValue) && !SecretProtector.IsProtected(rawValue))
                {
                    hadPlaintext = true;
                    var protectedValue = SecretProtector.Protect(rawValue);
                    if (SecretProtector.IsProtected(protectedValue))
                    {
                        persistedValue = protectedValue;
                    }
                    else
                    {
                        protectFailed = true;
                    }
                }

                toPersist.Add(new BrowserCookie
                {
                    Name = c.Name,
                    Value = persistedValue,
                    Domain = c.Domain,
                    Path = c.Path,
                    Secure = c.Secure,
                    HttpOnly = c.HttpOnly,
                    ExpirationDate = c.ExpirationDate
                });

                if (c.ExpirationDate is { } exp && exp < now) continue;
                if (string.IsNullOrWhiteSpace(c.Domain)) continue;

                var runtimeValue = rawValue;
                if (SecretProtector.IsProtected(rawValue))
                {
                    var clear = SecretProtector.Unprotect(rawValue);
                    if (string.IsNullOrEmpty(clear))
                    {
                        // Corrupt or foreign-user blob: drop from memory only,
                        // leaving the file entry untouched.
                        continue;
                    }
                    runtimeValue = clear;
                }

                c.Value = runtimeValue;
                var domain = NormalizeDomain(c.Domain);
                if (!_domainCookies.TryGetValue(domain, out var list))
                {
                    list = new List<BrowserCookie>();
                    _domainCookies[domain] = list;
                }
                list.Add(c);
            }

            if (hadPlaintext)
            {
                if (protectFailed)
                {
                    DownloadStore.Audit("migrated-cookie-cache-failed:ProtectUnavailable");
                }
                else
                {
                    string? tempPath = null;
                    try
                    {
                        var json = JsonSerializer.Serialize(toPersist, new JsonSerializerOptions { WriteIndented = true });
                        tempPath = StorePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                        File.WriteAllText(tempPath, json);
                        File.Move(tempPath, StorePath, overwrite: true);
                        DownloadStore.Audit("migrated-cookie-cache");
                    }
                    catch (Exception ex)
                    {
                        DownloadStore.Audit("migrated-cookie-cache-failed:" + ex.GetType().Name);
                    }
                    finally
                    {
                        if (tempPath is not null)
                        {
                            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                        }
                    }
                }
            }
        }
        catch { }
    }
}
