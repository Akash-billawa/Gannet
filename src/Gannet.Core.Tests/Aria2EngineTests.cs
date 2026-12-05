using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class Aria2EngineTests
{
    [Fact]
    public async Task GetVersionAsync_ReturnsAria2Version()
    {
        if (!TryAria2(out var exe)) return;

        await using var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions { ExecutablePath = exe });
        var version = await engine.GetVersionAsync();

        Assert.Equal("1.37.0", version.Version);
        Assert.Contains(version.EnabledFeatures, f => string.Equals(f, "BitTorrent", StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual(0, engine.ProcessId);
    }

    [Fact]
    public async Task RpcWithoutToken_UsesTokenAndFails()
    {
        if (!TryAria2(out var exe)) return;

        await using var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions { ExecutablePath = exe });
        using var http = new HttpClient();
        var body = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = "1",
            ["method"] = "aria2.getVersion",
            ["params"] = new JsonArray("token:not-the-secret")
        };
        using var response = await http.PostAsync(engine.Endpoint,
            new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"));
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        Assert.NotNull(json?["error"]);
    }

    [Fact]
    public async Task AddUriAsync_QueryStatusAndForceRemove_ShouldOperateOnOwnedJob()
    {
        if (!TryAria2(out var exe)) return;

        var dir = Path.Combine(Path.GetTempPath(), "gannet-engine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            await using var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions { ExecutablePath = exe });
            var gid = await engine.AddUriAsync(new[] { "http://127.0.0.1:9/nothing" }, new Dictionary<string, string>
            {
                ["dir"] = dir,
                ["max-tries"] = "1",
                ["retry-wait"] = "1",
                // Keep the job alive: an unreachable URL can otherwise finish
                // before forceRemove, making aria2 legitimately return 400.
                ["pause"] = "true"
            });

            Assert.Matches("^[0-9a-f]{16}$", gid);

            var status = await engine.TellStatusAsync(gid);
            Assert.Equal(gid, status?["gid"]?.ToString());

            var files = await engine.GetFilesAsync(gid);
            Assert.NotNull(files);
            Assert.Single(files!);

            await Assert.ThrowsAsync<Aria2EngineException>(() => engine.ForceRemoveAsync("not-a-gid"));
            await engine.ForceRemoveAsync(gid);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task RemoveDownloadResult_ClearsTheStoppedRecord()
    {
        if (!TryAria2(out var exe)) return;

        var dir = Path.Combine(Path.GetTempPath(), "gannet-detach-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var server = new LoopbackHttpServer(2048, 42, supportRange: true);
            await using var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions { ExecutablePath = exe });
            var gid = await engine.AddUriAsync(new[] { server.Url.AbsoluteUri }, new Dictionary<string, string>
            {
                ["dir"] = dir,
                ["max-tries"] = "1"
            });

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            string? status = null;
            while (DateTime.UtcNow < deadline)
            {
                status = (await engine.TellStatusAsync(gid))?["status"]?.ToString();
                if (string.Equals(status, "complete", StringComparison.OrdinalIgnoreCase)) break;
                await Task.Delay(50);
            }
            Assert.Equal("complete", status);

            // A completed job stays in aria2's stopped list until the result
            // itself is cleared; this is the record that keeps an info-hash
            // registered and makes an immediate re-add fail.
            await engine.RemoveDownloadResultAsync(gid);
            await Assert.ThrowsAsync<Aria2EngineException>(() => engine.TellStatusAsync(gid));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task GlobalOptionChange_IsAcceptedByEngine()
    {
        if (!TryAria2(out var exe)) return;

        await using var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions { ExecutablePath = exe });
        var result = await engine.ChangeGlobalOptionAsync(new Dictionary<string, string>
        {
            ["max-overall-download-limit"] = "0"
        });

        Assert.True(result is not null);
    }

    [Fact]
    public async Task SessionRestore_RestoresPausedJobWithSameGid()
    {
        if (!TryAria2(out var exe)) return;

        var dir = Path.Combine(Path.GetTempPath(), "gannet-session-" + Guid.NewGuid().ToString("N"));
        var sessionFile = Path.Combine(dir, "aria2-session.txt");
        Directory.CreateDirectory(dir);
        try
        {
            string gid;
            await using (var first = await Aria2Engine.StartAsync(new Aria2EngineOptions
            {
                ExecutablePath = exe,
                ExtraArguments = new[]
                {
                    "--pause=true",
                    "--save-session=" + sessionFile.Replace('\\', '/')
                }
            }))
            {
                gid = await first.AddUriAsync(new[] { "http://127.0.0.1:1/never" }, new Dictionary<string, string>
                {
                    ["dir"] = dir
                });
                var save = await first.SaveSessionAsync();
                Assert.NotNull(save);
                var pause = await first.PauseAsync(gid);
                Assert.NotNull(pause);
                var status = await first.TellStatusAsync(gid);
                Assert.Equal("paused", status?["status"]?.ToString());
            }

            await using (var second = await Aria2Engine.StartAsync(new Aria2EngineOptions
            {
                ExecutablePath = exe,
                ExtraArguments = new[]
                {
                    "--pause=true",
                    "--input-file=" + sessionFile.Replace('\\', '/')
                }
            }))
            {
                var waiting = await second.TellWaitingAsync();
                Assert.NotNull(waiting);
                var found = waiting!.FirstOrDefault(node =>
                    string.Equals(node?["gid"]?.ToString(), gid, StringComparison.OrdinalIgnoreCase));
                Assert.NotNull(found);
                Assert.Equal("paused", found?["status"]?.ToString());
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task JsonRpcWebSocket_ReceivesNotificationsFromRealEngine()
    {
        if (!TryAria2(out var exe)) return;

        using var server = new LoopbackHttpServer(2048, 42, supportRange: true, chunkDelayMs: 10);
        await using var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions
        {
            ExecutablePath = exe
        });
        await using var listener = new Aria2EngineNotification(engine);
        var methods = new List<string>();
        var gate = new object();
        listener.NotificationReceived += (method, node) =>
        {
            lock (gate) methods.Add(method);
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await listener.ConnectAsync(cts.Token);
        var gid = await engine.AddUriAsync(new[] { server.Url.AbsoluteUri }, new Dictionary<string, string>
        {
            ["dir"] = Path.GetTempPath(),
            ["max-tries"] = "1",
            ["retry-wait"] = "1"
        });

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline && methods.Count == 0)
        {
            await Task.Delay(100);
        }

        Assert.NotEmpty(methods);
        await Assert.ThrowsAsync<Aria2EngineException>(() => engine.ForceRemoveAsync("ffffffffffffffff"));
    }

    [Fact]
    public async Task StopAsync_ShutsEngineDown()
    {
        if (!TryAria2(out var exe)) return;

        var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions { ExecutablePath = exe });
        Assert.True(engine.IsRunning);
        await engine.DisposeAsync();
        Assert.False(engine.IsRunning);
    }

    private static bool TryAria2(out string executablePath)
    {
        var env = Environment.GetEnvironmentVariable("GANNET_ARIA2_EXE");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            executablePath = env;
            return true;
        }
        var current = Path.GetDirectoryName(typeof(Aria2EngineTests).Assembly.Location);
        for (var dir = current; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            var candidate = Path.Combine(dir, "publish_out", "aria2c.exe");
            if (File.Exists(candidate))
            {
                executablePath = candidate;
                return true;
            }
        }
        executablePath = string.Empty;
        return false;
    }
}