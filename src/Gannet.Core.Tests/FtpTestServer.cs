using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Gannet.Core.Tests;

/// <summary>
/// In-process FTP server used by the protocol tests. Supports USER/PASS,
/// binary TYPE, SIZE, MDTM, REST, passive and active data connections.
/// </summary>
public sealed class FtpTestServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly byte[] _content;
    private readonly bool _supportRest;
    private readonly bool _refusePassive;
    private readonly bool _refuseSize;
    private readonly bool _replyEpsv;
    private readonly IReadOnlyList<FtpTestEntry> _entries;
    private readonly bool _refuseMlsd;
    private readonly bool _refuseList;
    private readonly int _mlsdRefusalCode;
    private readonly int _listingDelayMs;
    private readonly string? _listingOverride;
    private readonly object _gate = new();

    private int _transfers;
    private int _portCommands;
    private int _restCommands;
    private long _restMax;
    private int _passiveCommands;
    private int _mlsdCommands;
    private int _listCommands;
    private readonly List<string> _users = new();
    private readonly List<string> _passwords = new();

    public int Port { get; }
    public Uri Url { get; }
    public bool SawRest => Volatile.Read(ref _restCommands) > 0;
    public long RestMax => Interlocked.Read(ref _restMax);
    public int Transfers => Volatile.Read(ref _transfers);
    public int PortCommands => Volatile.Read(ref _portCommands);
    public int PassiveCommands => Volatile.Read(ref _passiveCommands);
    public int MlsdCommands => Volatile.Read(ref _mlsdCommands);
    public int ListCommands => Volatile.Read(ref _listCommands);
    public int ListingCommands => MlsdCommands + ListCommands;
    public IReadOnlyList<string> Users { get { lock (_gate) return _users.ToList(); } }
    public IReadOnlyList<string> Passwords { get { lock (_gate) return _passwords.ToList(); } }

    public FtpTestServer(byte[] content, bool supportRest = true, bool refusePassive = false,
        bool refuseSize = false, bool replyEpsv = false,
        IReadOnlyList<FtpTestEntry>? entries = null, bool refuseMlsd = false, bool refuseList = false,
        int mlsdRefusalCode = 502, int listingDelayMs = 0, string? listingOverride = null)
    {
        _content = content;
        _supportRest = supportRest;
        _refusePassive = refusePassive;
        _refuseSize = refuseSize;
        _replyEpsv = replyEpsv;
        _entries = entries ?? Array.Empty<FtpTestEntry>();
        _refuseMlsd = refuseMlsd;
        _refuseList = refuseList;
        _mlsdRefusalCode = mlsdRefusalCode;
        _listingDelayMs = listingDelayMs;
        _listingOverride = listingOverride;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Url = new Uri($"ftp://127.0.0.1:{Port}/pub/file.bin");
        _acceptLoop = AcceptLoopAsync();
    }

    public Uri UrlWithCredentials(string user, string password) =>
        new UriBuilder(Url) { UserName = user, Password = password }.Uri;

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);

            async Task ReplyAsync(string text)
            {
                var bytes = Encoding.ASCII.GetBytes(text + "\r\n");
                await stream.WriteAsync(bytes);
                await stream.FlushAsync();
            }

            await ReplyAsync("220 Gannet FTP test server");

            long restOffset = 0;
            TcpListener? passive = null;
            IPEndPoint? activeTarget = null;

            async Task<TcpClient?> OpenDataAsync()
            {
                if (passive is not null)
                {
                    return await passive.AcceptTcpClientAsync(_cts.Token);
                }
                if (activeTarget is not null)
                {
                    var data = new TcpClient();
                    await data.ConnectAsync(activeTarget.Address, activeTarget.Port, _cts.Token);
                    return data;
                }
                return null;
            }

            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync();
                    if (line is null) break;
                    var space = line.IndexOf(' ');
                    var command = (space < 0 ? line : line[..space]).ToUpperInvariant();
                    var argument = space < 0 ? "" : line[(space + 1)..];

                    switch (command)
                    {
                        case "USER":
                            lock (_gate) _users.Add(argument);
                            await ReplyAsync("331 Password required");
                            break;
                        case "PASS":
                            lock (_gate) _passwords.Add(argument);
                            await ReplyAsync("230 Logged in");
                            break;
                        case "TYPE":
                            await ReplyAsync("200 Type set to I");
                            break;
                        case "SIZE":
                            await ReplyAsync(_refuseSize ? "550 SIZE not allowed" : $"213 {_content.Length}");
                            break;
                        case "MDTM":
                            await ReplyAsync("213 20261028120000");
                            break;
                        case "REST":
                            if (_supportRest && long.TryParse(argument, out var offset) && offset >= 0)
                            {
                                restOffset = offset;
                                Interlocked.Increment(ref _restCommands);
                                Interlocked.Exchange(ref _restMax,
                                    Math.Max(Interlocked.Read(ref _restMax), offset));
                                await ReplyAsync("350 Restarting at offset");
                            }
                            else
                            {
                                await ReplyAsync("502 REST not implemented");
                            }
                            break;
                        case "PASV":
                            Interlocked.Increment(ref _passiveCommands);
                            if (_refusePassive)
                            {
                                await ReplyAsync("502 PASV disabled");
                                break;
                            }
                            try { passive?.Stop(); } catch { }
                            passive = new TcpListener(IPAddress.Loopback, 0);
                            passive.Start();
                            var port = ((IPEndPoint)passive.LocalEndpoint).Port;
                            await ReplyAsync(_replyEpsv
                                ? $"229 Entering Extended Passive Mode (|||{port}|)"
                                : $"227 Entering Passive Mode (127,0,0,1,{port >> 8},{port & 0xFF})");
                            break;
                        case "PORT":
                            Interlocked.Increment(ref _portCommands);
                            activeTarget = ParsePort(argument);
                            await ReplyAsync(activeTarget is null ? "501 Bad PORT" : "200 PORT command successful");
                            break;
                        case "MLSD":
                        case "LIST":
                        {
                            var isMlsd = command == "MLSD";
                            if (isMlsd) Interlocked.Increment(ref _mlsdCommands);
                            else Interlocked.Increment(ref _listCommands);
                            if (isMlsd && _refuseMlsd)
                            {
                                await ReplyAsync($"{_mlsdRefusalCode} MLSD not implemented");
                                break;
                            }
                            if (!isMlsd && _refuseList)
                            {
                                await ReplyAsync("502 LIST not implemented");
                                break;
                            }

                            await ReplyAsync("150 Opening ASCII mode data connection");
                            TcpClient? listingData = null;
                            try
                            {
                                listingData = await OpenDataAsync();
                                if (listingData is null)
                                {
                                    await ReplyAsync("425 Use PASV or PORT first");
                                    break;
                                }
                                var text = isMlsd ? BuildMlsd() : BuildList();
                                if (_listingOverride is not null) text = _listingOverride;
                                if (_listingDelayMs > 0)
                                {
                                    await Task.Delay(_listingDelayMs, _cts.Token);
                                }
                                var bytes = Encoding.UTF8.GetBytes(text);
                                var dataStream = listingData.GetStream();
                                await dataStream.WriteAsync(bytes);
                                await dataStream.FlushAsync();
                            }
                            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
                            {
                                return;
                            }
                            finally
                            {
                                listingData?.Dispose();
                                try { passive?.Stop(); } catch { }
                                passive = null;
                                activeTarget = null;
                            }
                            await ReplyAsync("226 Transfer complete");
                            break;
                        }
                        case "RETR":
                        {
                            TcpClient? data = null;
                            try
                            {
                                await ReplyAsync("150 Opening binary mode data connection");
                                data = await OpenDataAsync();
                                if (data is null)
                                {
                                    await ReplyAsync("425 Use PASV or PORT first");
                                    break;
                                }

                                Interlocked.Increment(ref _transfers);
                                var dataStream = data.GetStream();
                                var fromOffset = (int)Math.Min(restOffset, _content.Length);
                                try
                                {
                                    await dataStream.WriteAsync(_content.AsMemory(fromOffset));
                                    await dataStream.FlushAsync();
                                }
                                catch (IOException)
                                {
                                    // The client closed early at the end of its range.
                                }
                                finally
                                {
                                    data.Dispose();
                                    data = null;
                                    try { passive?.Stop(); } catch { }
                                    passive = null;
                                    activeTarget = null;
                                    restOffset = 0;
                                }
                                await ReplyAsync("226 Transfer complete");
                            }
                            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                            {
                                return;
                            }
                            finally
                            {
                                data?.Dispose();
                            }
                            break;
                        }
                        case "ABOR":
                            await ReplyAsync("226 Abort successful");
                            break;
                        case "NOOP":
                            await ReplyAsync("200 OK");
                            break;
                        case "QUIT":
                            await ReplyAsync("221 Goodbye");
                            return;
                        default:
                            await ReplyAsync("502 Command not implemented");
                            break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // Client disconnected; nothing to clean beyond the using blocks.
            }
            finally
            {
                try { passive?.Stop(); } catch { }
            }
        }
    }

    public sealed record FtpTestEntry(
        string Name,
        bool IsDirectory,
        long Size = 0,
        DateTime? Modified = null,
        bool IsSymlink = false);

    private string BuildMlsd()
    {
        var builder = new StringBuilder();
        foreach (var entry in _entries)
        {
            var type = entry.IsSymlink ? "OS.unix=slink" : entry.IsDirectory ? "dir" : "file";
            var modified = (entry.Modified ?? new DateTime(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc))
                .ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
            builder.Append("type=").Append(type)
                .Append(";size=").Append(entry.Size)
                .Append(";modify=").Append(modified)
                .Append("; ").Append(entry.Name).Append("\r\n");
        }
        return builder.ToString();
    }

    private string BuildList()
    {
        var builder = new StringBuilder();
        builder.Append("total ").Append(_entries.Count).Append("\r\n");
        foreach (var entry in _entries)
        {
            if (entry.IsSymlink)
            {
                builder.Append("lrwxrwxrwx 1 owner group ").Append(entry.Size)
                    .Append(" Oct 28 12:00 ").Append(entry.Name).Append(" -> target\r\n");
            }
            else if (entry.IsDirectory)
            {
                builder.Append("drwxr-xr-x 1 owner group 0 Oct 28 12:00 ")
                    .Append(entry.Name).Append("\r\n");
            }
            else
            {
                builder.Append("-rw-r--r-- 1 owner group ").Append(entry.Size)
                    .Append(" Oct 28 12:00 ").Append(entry.Name).Append("\r\n");
            }
        }
        return builder.ToString();
    }

    private static IPEndPoint? ParsePort(string argument)
    {
        var parts = argument.Split(',');
        if (parts.Length != 6) return null;
        var values = new int[6];
        for (var i = 0; i < 6; i++)
        {
            if (!int.TryParse(parts[i].Trim(), out values[i]) || values[i] is < 0 or > 255) return null;
        }
        var port = (values[4] << 8) | values[5];
        if (port <= 0) return null;
        return new IPEndPoint(new IPAddress(new[]
        {
            (byte)values[0], (byte)values[1], (byte)values[2], (byte)values[3]
        }), port);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        _cts.Dispose();
    }
}
