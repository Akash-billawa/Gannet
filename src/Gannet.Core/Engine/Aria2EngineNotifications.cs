using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gannet.Core.Engine;

public sealed class Aria2EngineNotification : IAsyncDisposable
{
    private readonly Aria2Engine _engine;
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _cts;
    private Task? _readLoop;
    private CancellationTokenSource? _reconnectCts;
    private readonly object _reconnectGate = new();
    private volatile bool _disposed;

    public event Action<string, JsonNode>? NotificationReceived;
    public event Action<string>? ConnectionLost;
    public event Action<string>? Reconnected;

    // Test-only fault injection method name: when set to e.g.
    // "aria2.onBtDownloadComplete", the FIRST matching notification is dropped
    // without being dispatched and the socket is torn down, simulating an
    // unannounced listener loss mid-lifecycle. Never set in production; wired
    // via environment variable only.
    private readonly string? _faultDropMethod;

    // Test-only evidence trace: when the fault env var is armed, append a
    // timeline to %TEMP%\gannet-fault-evidence-<pid>.log so a live run can prove
    // the notification was actually dropped and the reconnect loop actually ran.
    // Never written in production (the env var is never set there).
    private void Evidence(string line)
    {
        if (_faultDropMethod is null) return;
        try
        {
            var path = Path.Combine(Path.GetTempPath(), $"gannet-fault-evidence-{Environment.ProcessId}.log");
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }
        catch { }
    }

    public Aria2EngineNotification(Aria2Engine engine)
    {
        _engine = engine;
        var env = Environment.GetEnvironmentVariable("GANNET_FAULT_WS_DROP_ON_EVENT");
        _faultDropMethod = string.IsNullOrWhiteSpace(env) ? null : env.Trim();
    }

    public bool IsConnected => _socket?.State == WebSocketState.Open;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Aria2EngineNotification));
        await DisconnectAsync(ct).ConfigureAwait(false);
        Evidence("connect");

        var httpEndpoint = new Uri(_engine.Endpoint);
        var wsEndpoint = new Uri(
            (httpEndpoint.Scheme.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws")
            + "://" + httpEndpoint.Host + (httpEndpoint.IsDefaultPort ? "" : ":" + httpEndpoint.Port)
            + httpEndpoint.AbsolutePath);

        var socket = new ClientWebSocket();
        await socket.ConnectAsync(wsEndpoint, ct).ConfigureAwait(false);
        _socket = socket;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _readLoop = Task.Run(() => ReadLoopAsync(_cts.Token), _cts.Token);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        var socket = _socket;
        _socket = null;
        try { _cts?.Cancel(); } catch { }
        if (socket is not null)
        {
            try
            {
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", ct).ConfigureAwait(false);
                }
            }
            catch { /* best effort */ }
            try { socket.Dispose(); } catch { }
        }
        _cts?.Dispose();
        _cts = null;
        _readLoop = null;
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[8192];
        var message = new MemoryStream();
        var ended = false;
        try
        {
            while (!ct.IsCancellationRequested && _socket?.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result;
                try
                {
                    result = await _socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    ended = true;
                    break;
                }
                catch
                {
                    ended = true;
                    break;
                }
                if (result.MessageType == WebSocketMessageType.Close) { ended = true; break; }
                if (result.MessageType != WebSocketMessageType.Text) continue;
                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) continue;

                var text = Encoding.UTF8.GetString(message.ToArray());
                message.SetLength(0);
                try
                {
                    var node = JsonNode.Parse(text);
                    var method = node?["method"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(method) && node is not null)
                    {
                        if (_faultDropMethod is not null
                            && string.Equals(_faultDropMethod, method, StringComparison.OrdinalIgnoreCase))
                        {
                            Evidence($"fault-drop {method}");
                            // Fault injection: drop the socket without
                            // dispatching this notification; the reconnect
                            // loop will recover and reconcile.
                            try { _socket?.Dispose(); } catch { }
                            _socket = null;
                            ended = true;
                            break;
                        }
                        try { NotificationReceived?.Invoke(method, node); }
                        catch { /* one bad handler must not kill the listener */ }
                    }
                }
                catch (JsonException) { }
            }
        }
        finally
        {
            Evidence(ended ? "readloop ended (notification channel lost)" : "readloop ended");
            if (ended && !ct.IsCancellationRequested && !_disposed)
            {
                try { ConnectionLost?.Invoke("aria2 notification channel disconnected"); } catch { }
                BeginReconnect();
            }
        }
    }

    // Single bounded reconnect loop with exponential backoff + jitter. One
    // listener per engine lifecycle is enforced by the caller; this loop never
    // creates a second listener for the same engine. Reconnect state is
    // owned here; callers may query/set it via Begin/Stop.
    private void BeginReconnect()
    {
        lock (_reconnectGate)
        {
            if (_disposed || _reconnectCts is not null) return;
            _reconnectCts = new CancellationTokenSource();
            _ = Task.Run(() => ReconnectLoopAsync(_reconnectCts.Token));
        }
    }

    private async Task ReconnectLoopAsync(CancellationToken ct)
    {
        try
        {
            var attempt = 0;
            while (!ct.IsCancellationRequested && !_disposed)
            {
                attempt++;
                var delay = DelayForAttempt(attempt);
                Evidence($"reconnect attempt {attempt} after {delay.TotalMilliseconds:F0}ms");
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
                if (ct.IsCancellationRequested || _disposed) break;
                try
                {
                    await ConnectAsync(ct).ConfigureAwait(false);
                    try { Reconnected?.Invoke("aria2 notification channel reconnected"); } catch { }
                    Evidence($"reconnected on attempt {attempt}");
                    return;
                }
                catch
                {
                    // The delay ladder (see DelayForAttempt) is the only
                    // throttle; no extra sleeping here, no secrets in logs.
                }
            }
        }
        finally
        {
            lock (_reconnectGate)
            {
                _reconnectCts?.Dispose();
                _reconnectCts = null;
            }
        }
    }

    // Retry ladder: exponential backoff with jitter, capped at 5s per attempt;
    // after 12 failed attempts the loop parks at a 1-minute cadence instead of
    // spinning. Internal + pure so tests can pin the cadence.
    internal static TimeSpan DelayForAttempt(int attempt)
        => attempt >= 12 ? TimeSpan.FromMinutes(1) : BackoffWithJitter(attempt);

    private static TimeSpan BackoffWithJitter(int attempt)
    {
        var capped = Math.Min(attempt - 1, 5);
        var baseMs = Math.Min(5000, 200 * (1 << capped)); // 200,400,800,1600,3200,5000
        var jitter = 1.0 + ((Guid.NewGuid().GetHashCode() & 0xff) - 128) / 640.0; // ±20%
        return TimeSpan.FromMilliseconds(baseMs * jitter);
    }

    private void StopReconnect()
    {
        lock (_reconnectGate)
        {
            try { _reconnectCts?.Cancel(); } catch { }
            _reconnectCts?.Dispose();
            _reconnectCts = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        StopReconnect();
        await DisconnectAsync().ConfigureAwait(false);
    }
}