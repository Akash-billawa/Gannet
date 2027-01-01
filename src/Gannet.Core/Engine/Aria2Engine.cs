using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gannet.Core.Processes;

namespace Gannet.Core.Engine;

public sealed class Aria2EngineException(string message) : Exception(message);

public sealed record Aria2VersionInfo(string Version, IReadOnlyList<string> EnabledFeatures);

public sealed class Aria2EngineOptions
{
    public required string ExecutablePath { get; init; }

    // 0 asks the engine to choose a free loopback port at engine creation.
    public int RpcListenPort { get; init; }

    // Randomly generated per session by default. Callers never log it.
    public string? RpcSecret { get; init; }

    // Extra arguments, such as session persistence flags. These are passed to
    // ProcessStartInfo as an argument array and are validated by the caller.
    public IEnumerable<string>? ExtraArguments { get; init; }

    // TASK 0.57 (Feature F16 / C1, spec - "Separate Torrent Engine Process",
    // Page 20/24): which managed lane this engine represents. The Shell slot
    // manager uses this to tag audit lines (engine-role=torrent /
    // engine-role=http) and to keep the two engine families isolated.
    public Aria2EngineRole Role { get; init; } = Aria2EngineRole.Torrent;
}

// Authenticated, loopback-only aria2 client. It owns its child process and
// never treats options as a shell string. Every call is structured JSON-RPC.
public sealed class Aria2Engine : IAsyncDisposable
{
    private static readonly HttpClient Client = new();

    private readonly Process _process;
    private readonly string _endpoint;
    private readonly string _secret;
    private readonly Aria2EngineRole _role;
    private bool _disposed;

    private Aria2Engine(Process process, string endpoint, string secret, Aria2EngineRole role)
    {
        _process = process;
        _endpoint = endpoint;
        _secret = secret;
        _role = role;
    }

    public string Endpoint => _endpoint;
    public string Secret => _secret;
    public Aria2EngineRole Role => _role;
    public bool IsRunning => !_process.HasExited;
    public int ProcessId => _process.Id;
    // Engine process start in UTC ticks; used to defeat pid reuse across
    // sessions (a recycled pid will not match the recorded start tick).
    public long ProcessStartUtcTicks
    {
        get
        {
            try { return _process.StartTime.ToUniversalTime().Ticks; }
            catch { return 0; }
        }
    }

    public static async Task<Aria2Engine> StartAsync(Aria2EngineOptions options, CancellationToken ct = default)
    {
        if (!File.Exists(options.ExecutablePath))
        {
            throw new FileNotFoundException("Bundled aria2c.exe was not found.", options.ExecutablePath);
        }

        var secret = options.RpcSecret ?? Guid.NewGuid().ToString("N");
        var port = options.RpcListenPort;
        if (port == 0)
        {
            port = FindFreePort();
        }

        var args = new List<string>
        {
            "--enable-rpc=true",
            $"--rpc-listen-port={port}",
            "--rpc-listen-all=false",
            "--rpc-secret=" + secret,
            "--rpc-allow-origin-all=false",
            "--daemon=false",
            "--quiet=true"
        };
        if (options.ExtraArguments is not null)
        {
            foreach (var extra in options.ExtraArguments)
            {
                if (!string.IsNullOrWhiteSpace(extra)) args.Add(extra);
            }
        }

        var startInfo = SafeChildWorkingDirectory.Apply(new ProcessStartInfo
        {
            FileName = options.ExecutablePath,
            Arguments = string.Join(" ", args.Select(QuoteArg)),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        });

        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("aria2c failed to start.");
        try
        {
            ProcessExtensions.DrainAsync(process);
            var endpoint = $"http://127.0.0.1:{port}/jsonrpc";
            var engine = new Aria2Engine(process, endpoint, secret, options.Role);
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            Exception? last = null;
            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (process.HasExited)
                {
                    throw new InvalidOperationException(
                        $"aria2 engine exited during startup with code {process.ExitCode}.");
                }
                try
                {
                    var version = await engine.GetVersionAsync(ct).ConfigureAwait(false);
                    return engine;
                }
                catch (Exception ex) when (ex is not InvalidOperationException)
                {
                    last = ex;
                    await Task.Delay(60, ct).ConfigureAwait(false);
                }
            }
            throw new InvalidOperationException(
                $"aria2 engine did not become ready within 10 seconds. Last error: {last?.Message}");
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(true); } catch { }
            throw;
        }
    }

    public async Task<JsonNode?> RpcAsync(string method, params object?[]? args)
    {
        var normalized = new List<object?>(capacity: (args?.Length ?? 0) + 1) { "token:" + _secret };
        if (args is not null) foreach (var a in args) normalized.Add(a);
        var payload = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Guid.NewGuid().ToString("N"),
            ["method"] = method,
            ["params"] = normalized
        };
        var http = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        HttpResponseMessage response;
        JsonNode? root;
        try
        {
            response = await Client.SendAsync(http).ConfigureAwait(false);
            using var _ = response;
            response.EnsureSuccessStatusCode();
            root = JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            throw new Aria2EngineException($"aria2 RPC call '{method}' failed: {ex.Message}");
        }

        var error = root?["error"];
        if (error is not null)
        {
            var code = error["code"]?.ToString() ?? "unknown";
            var message = error["message"]?.ToString() ?? "unknown error";
            throw new Aria2EngineException($"aria2 RPC call '{method}' returned error {code}: {message}");
        }

        return root?["result"];
    }

    public async Task<Aria2VersionInfo> GetVersionAsync(CancellationToken ct = default)
    {
        var result = await RpcAsync("aria2.getVersion").ConfigureAwait(false);
        var version = result?["version"]?.ToString() ?? "unknown";
        var features = result?["enabledFeatures"]?.AsArray() ?? new JsonArray();
        return new Aria2VersionInfo(
            version,
            features.Select(node => node?.ToString() ?? string.Empty).Where(text => text.Length > 0).ToArray());
    }

    public async Task<string> AddUriAsync(IReadOnlyList<string> uris, IReadOnlyDictionary<string, string>? options = null)
    {
        if (uris.Count == 0) throw new ArgumentException("At least one URI is required.", nameof(uris));
        var result = await RpcAsync("aria2.addUri", uris.ToArray(), options ?? new Dictionary<string, string>()).ConfigureAwait(false);
        return result?.ToString() ?? throw new Aria2EngineException("aria2.addUri returned no GID.");
    }

    public async Task<string> AddTorrentAsync(byte[] torrent, string torrentUriOrPath, IReadOnlyDictionary<string, string>? options = null)
    {
        // D-029: the engine session persists the submitted uris. The payload
        // job needs no tracker in the magnet - the metadata itself carries
        // the announce list - so submit a credential-clean copy. The metadata
        // probe (AddUriAsync) keeps the full magnet, because the swarm only
        // reveals metadata to trackers the magnet points at.
        var clean = Gannet.Core.Models.TrackerSecret.RemoveSecretParameters(torrentUriOrPath);
        var encoded = Convert.ToBase64String(torrent);
        var result = await RpcAsync("aria2.addTorrent", encoded, new string[] { clean }, options ?? new Dictionary<string, string>()).ConfigureAwait(false);
        return result?.ToString() ?? throw new Aria2EngineException("aria2.addTorrent returned no GID.");
    }

    public async Task<JsonNode?> SaveSessionAsync()
    {
        return await RpcAsync("aria2.saveSession").ConfigureAwait(false);
    }

    public async Task<JsonNode?> PauseAsync(string gid)
    {
        return await RpcAsync("aria2.pause", gid).ConfigureAwait(false);
    }

    public async Task<JsonNode?> UnpauseAsync(string gid)
    {
        return await RpcAsync("aria2.unpause", gid).ConfigureAwait(false);
    }

    public async Task<JsonNode?> TellStatusAsync(string gid)
    {
        return await RpcAsync("aria2.tellStatus", gid).ConfigureAwait(false);
    }

    // TASK 0.58 (Feature F17 / C2, spec - "Peer and Tracker Inspector UI"):
    // live peer list for an attached gid (aria2.getPeers). Callers
    // destructure the returned array; never throws (RPC failure surfaces as
    // the usual Aria2EngineException to the caller).
    public async Task<JsonNode?> GetPeersAsync(string gid, CancellationToken ct = default)
    {
        return await RpcAsync("aria2.getPeers", gid).ConfigureAwait(false);
    }

    public async Task<JsonArray?> GetFilesAsync(string gid)
    {
        return (await RpcAsync("aria2.getFiles", gid).ConfigureAwait(false))?.AsArray();
    }

    public async Task<JsonArray?> TellActiveAsync()
    {
        return (await RpcAsync("aria2.tellActive").ConfigureAwait(false))?.AsArray();
    }

    public async Task<JsonArray?> TellWaitingAsync(int offset = 0, int num = 100)
    {
        return (await RpcAsync("aria2.tellWaiting", offset, num).ConfigureAwait(false))?.AsArray();
    }

    public async Task<JsonArray?> TellStoppedAsync(int offset = 0, int num = 100)
    {
        return (await RpcAsync("aria2.tellStopped", offset, num).ConfigureAwait(false))?.AsArray();
    }

    public async Task<JsonNode?> ChangeGlobalOptionAsync(IReadOnlyDictionary<string, string> options)
    {
        return await RpcAsync("aria2.changeGlobalOption", new Dictionary<string, string>(options)).ConfigureAwait(false);
    }

    // TASK 0.78 (F7 / R1): global option read-back on Settings open. Missing
    // key = unset (the engine omits a key rather than returning a default).
    public async Task<JsonNode?> GetGlobalOptionAsync()
    {
        return await RpcAsync("aria2.getGlobalOption").ConfigureAwait(false);
    }

    public async Task<JsonNode?> ChangeOptionAsync(string gid, IReadOnlyDictionary<string, string> options)
    {
        return await RpcAsync("aria2.changeOption", gid, new Dictionary<string, string>(options)).ConfigureAwait(false);
    }

    public async Task<JsonNode?> GetOptionsAsync(string gid)
    {
        return await RpcAsync("aria2.getOption", gid).ConfigureAwait(false);
    }

    // TASK 0.77: queue position mutation. POS_SET = absolute position.
    public async Task<JsonNode?> ChangePositionAsync(string gid, int position, string how = "POS_SET")
    {
        return await RpcAsync("aria2.changePosition", gid, position, how).ConfigureAwait(false);
    }

    public async Task<JsonNode?> ForceRemoveAsync(string gid)
    {
        return await RpcAsync("aria2.forceRemove", gid).ConfigureAwait(false);
    }

    public async Task<JsonNode?> RemoveAsync(string gid)
    {
        return await RpcAsync("aria2.remove", gid).ConfigureAwait(false);
    }

    // aria2.remove only moves a job to the stopped list. The stopped result
    // keeps its info-hash registered, so re-adding the same torrent before
    // this call fails with errorCode 12 ("InfoHash ... is already
    // registered"). removeDownloadResult clears that stopped record.
    public async Task<JsonNode?> RemoveDownloadResultAsync(string gid)
    {
        return await RpcAsync("aria2.removeDownloadResult", gid).ConfigureAwait(false);
    }

    public static string RedactForLog(string value, string? secret = null)
    {
        var text = value;
        if (!string.IsNullOrEmpty(secret))
        {
            text = text.Replace(secret, "***", StringComparison.OrdinalIgnoreCase);
        }
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            "([?&](access_token|password|passwd|token|key|apikey|auth|sessionid|sid)=)[^&\\s]*",
            "$1***",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return text;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await RpcAsync("aria2.forceShutdown").ConfigureAwait(false); } catch { }
            if (!_process.HasExited)
            {
                try { _process.WaitForExit(3000); } catch { }
            }
            if (!_process.HasExited)
            {
                try { _process.Kill(true); } catch { }
            }
        }
        finally
        {
            // Keep the Process handle so IsRunning/ProcessId remain valid for the
            // lifetime of the wrapper. The child is already reaped by then.
        }
    }

    private static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string QuoteArg(string value) =>
        value.IndexOfAny(new[] { ' ', '"', '\t', '\n' }) < 0 ? value
        : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}

internal static class ProcessExtensions
{
    public static void DrainAsync(Process process)
    {
        _ = Task.Run(async () => { try { _ = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false); } catch { } });
        _ = Task.Run(async () => { try { _ = await process.StandardError.ReadToEndAsync().ConfigureAwait(false); } catch { } });
    }
}