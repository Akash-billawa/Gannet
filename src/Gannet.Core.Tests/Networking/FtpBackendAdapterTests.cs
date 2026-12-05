using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Authentication;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Networking;

internal sealed class MockFtpServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly byte[] _payload;
    private readonly string _authTlsReply;
    private readonly string _epsvReply;
    private readonly string _pasvReply;
    private readonly bool _upgradeTls;
    private TcpClient? _dataClient;
    private TcpListener? _dataListener;
    public string Commands { get; private set; } = "";
    public int DataPort { get; private set; }
    public long RestOffset { get; private set; }

    public MockFtpServer(byte[] payload, string authTlsReply = "234 AUTH TLS successful",
        string epsvReply = "229 Entering Extended Passive Mode (|||0|)",
        string pasvReply = "227 Entering Passive Mode (127,0,0,1,0,0)", bool upgradeTls = false)
    {
        _upgradeTls = upgradeTls;
        _payload = payload;
        _authTlsReply = authTlsReply;
        _epsvReply = epsvReply;
        _pasvReply = pasvReply;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(LoopAsync);
    }

    public int Port { get; }
    public string BaseUri => $"ftp://127.0.0.1:{Port}/payload.bin";

    private async Task LoopAsync()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(); } catch { return; }
            _ = Task.Run(async () =>
            {
                try
                {
                    using (client)
                    {
                        Stream s = client.GetStream();
                        await Send(s, "220 Ready\r\n");
                        var reader = new LineReader(s);
                        while (true)
                        {
                            var line = await reader.ReadLineAsync();
                            if (line is null) break;
                            Commands += line + "\n";
                            var cmd = line.Split(' ')[0].ToUpperInvariant();
                            switch (cmd)
                            {
                                case "USER": await Send(s, "331 Password required\r\n"); break;
                                case "PASS": await Send(s, "230 Logged in\r\n"); break;
                                case "TYPE": await Send(s, "200 Type set\r\n"); break;
                                case "AUTH":
                                    await Send(s, _authTlsReply + "\r\n");
                                    if (_upgradeTls)
                                    {
                                        using var rsa = RSA.Create(2048);
                                        var req = new CertificateRequest("CN=untrusted-ftp", rsa,
                                            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                                        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
                                            DateTimeOffset.UtcNow.AddDays(1));
                                        var ssl = new SslStream(s, leaveInnerStreamOpen: false);
                                        await ssl.AuthenticateAsServerAsync(cert, false,
                                            SslProtocols.Tls12 | SslProtocols.Tls13, false);
                                        s = ssl;
                                        reader = new LineReader(s);
                                    }
                                    break;
                                case "PBSZ": await Send(s, "200 PBSZ=0\r\n"); break;
                                case "PROT": await Send(s, "200 Protection level set\r\n"); break;
                                case "SIZE": await Send(s, $"213 {_payload.Length}\r\n"); break;
                                case "EPSV":
                                    if (_epsvReply.StartsWith("229", StringComparison.Ordinal))
                                    {
                                        _dataListener = new TcpListener(IPAddress.Loopback, 0);
                                        _dataListener.Start();
                                        DataPort = ((IPEndPoint)_dataListener.LocalEndpoint).Port;
                                        _ = Task.Run(async () =>
                                        {
                                            try { _dataClient = await _dataListener.AcceptTcpClientAsync(); } catch { }
                                        });
                                        await Send(s, $"229 Entering Extended Passive Mode (|||{DataPort}|)\r\n");
                                    }
                                    else await Send(s, _epsvReply + "\r\n");
                                    break;
                                case "PASV": await Send(s, _pasvReply + "\r\n"); break;
                                case "REST":
                                    RestOffset = long.TryParse(line[5..].Trim(), out var off) ? off : 0;
                                    await Send(s, "350 Restarting at offset\r\n");
                                    break;
                                case "RETR":
                                    await Send(s, "150 Opening data connection\r\n");
                                    for (var i = 0; i < 100 && _dataClient is null; i++) await Task.Delay(10);
                                    if (_dataClient?.Connected == true)
                                    {
                                        await _dataClient.GetStream().WriteAsync(_payload.AsMemory((int)RestOffset));
                                        await _dataClient.GetStream().FlushAsync();
                                        _dataClient.Client.Shutdown(SocketShutdown.Send); // EOF for the reader
                                    }
                                    await Send(s, "226 Transfer complete\r\n");
                                    break;
                                case "QUIT": await Send(s, "221 Bye\r\n"); return;
                                default: await Send(s, "200 OK\r\n"); break;
                            }
                        }
                    }
                }
                catch { }
            });
        }
    }

    private static Task Send(Stream s, string text) => s.WriteAsync(Encoding.ASCII.GetBytes(text)).AsTask();

    private sealed class LineReader
    {
        private readonly Stream _s;
        private readonly byte[] _b = new byte[1];
        private readonly StringBuilder _line = new();
        public LineReader(Stream s) => _s = s;
        public async Task<string?> ReadLineAsync()
        {
            _line.Clear();
            while (true)
            {
                var n = await _s.ReadAsync(_b);
                if (n == 0) return null;
                var c = (char)_b[0];
                if (c == '\n') return _line.ToString().TrimEnd('\r');
                if (c != '\r') _line.Append(c);
            }
        }
    }

    public void Dispose() { try { _listener.Stop(); _dataListener?.Stop(); _dataClient?.Dispose(); } catch { } }
}

public class FtpBackendAdapterTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp22d-ftp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static FtpBackendAdapter Adapter(FtpTransferOptions options, ICheckpointJournal? journal = null)
    {
        var root = NewRoot();
        var store = new DpapiCredentialVault(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
        return new FtpBackendAdapter(store, new UrlGuard(), new SafeFileGuard(),
            journal ?? new CheckpointJournal(new PersistenceOptions { DataRootPath = NewRoot() }),
            new MotwWriter(), options);
    }

    [Fact]
    public async Task PlainFtpWithoutOptIn_IsRefusedWithWarning()
    {
        var payload = new byte[1024];
        using var server = new MockFtpServer(payload, authTlsReply: "502 AUTH TLS not supported");
        var adapter = Adapter(new FtpTransferOptions(AllowUnencryptedPlainFtp: false, PreferExplicitTls: true));
        var root = NewRoot();
        var result = await adapter.ExecuteAsync(new DownloadTransferRequest(Guid.NewGuid(),
            new Uri(server.BaseUri), root, "payload.bin", payload.Length));
        Assert.Equal(DownloadLifecycleState.Failed, result.State);
        Assert.Equal("ERR_UNENCRYPTED_FTP_WARNING", result.ErrorCode);
        Assert.True(adapter.IsUnencryptedConnection);
    }

    [Fact]
    public async Task OptedInPlainFtp_EpsvDownload_WritesExactPayloadAndMotw()
    {
        if (!OperatingSystem.IsWindows()) return;
        var payload = new byte[256 * 1024];
        RandomNumberGenerator.Fill(payload);
        using var server = new MockFtpServer(payload);
        var adapter = Adapter(new FtpTransferOptions(AllowUnencryptedPlainFtp: true, PreferExplicitTls: false));
        var root = NewRoot();
        var result = await adapter.ExecuteAsync(new DownloadTransferRequest(Guid.NewGuid(),
            new Uri(server.BaseUri), root, "payload.bin", payload.Length));
        Assert.True(result.State == DownloadLifecycleState.Completed, $"error={result.ErrorCode}, reason={result.Reason}");
        Assert.NotNull(result.FinalFilePath);
        Assert.Equal(payload, await File.ReadAllBytesAsync(result.FinalFilePath));
        Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath!));
    }

    [Fact]
    public async Task FtpRestResume_ReassemblesExactPayloadAndMotw()
    {
        if (!OperatingSystem.IsWindows()) return;
        var payload = new byte[256 * 1024];
        RandomNumberGenerator.Fill(payload);
        using var server = new MockFtpServer(payload);
        var root = NewRoot();
        var partPath = Path.Combine(root, "payload.bin.rdmpart");
        await File.WriteAllBytesAsync(partPath, payload.AsMemory(0, 128 * 1024).ToArray());
        var adapter = Adapter(new FtpTransferOptions(AllowUnencryptedPlainFtp: true, PreferExplicitTls: false));
        var result = await adapter.ExecuteAsync(new DownloadTransferRequest(Guid.NewGuid(),
            new Uri(server.BaseUri), root, "payload.bin", payload.Length));
        Assert.True(result.State == DownloadLifecycleState.Completed, $"error={result.ErrorCode}, reason={result.Reason}");
        Assert.Contains("REST 131072", server.Commands, StringComparison.Ordinal);
        Assert.True(server.Commands.IndexOf("REST 131072", StringComparison.Ordinal)
            < server.Commands.IndexOf("RETR", StringComparison.Ordinal));
        Assert.Equal(131072, server.RestOffset);
        Assert.Equal(payload, await File.ReadAllBytesAsync(result.FinalFilePath!));
        Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath!));
    }

    [Fact]
    public async Task ExplicitAuthTls_UntrustedCertificate_IsRejectedBeforeCredentials()
    {
        using var server = new MockFtpServer(new byte[1024], authTlsReply: "234 Proceed with negotiation",
            upgradeTls: true);
        var root = NewRoot();
        var store = new DpapiCredentialVault(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
        var cred = await store.StoreAsync(CredentialScope.SiteLogin, "127.0.0.1", null, "ftpuser",
            EphemeralSecretBuffer.FromUtf8Chars("ftppass".AsSpan()));
        var adapter = new FtpBackendAdapter(store, new UrlGuard(), new SafeFileGuard(),
            new CheckpointJournal(new PersistenceOptions { DataRootPath = NewRoot() }), new MotwWriter(),
            new FtpTransferOptions(PreferExplicitTls: true, CredentialRef: cred.Ref));
        var result = await adapter.ExecuteAsync(new DownloadTransferRequest(Guid.NewGuid(),
            new Uri(server.BaseUri), root, "payload.bin", 1024));
        Assert.Equal(DownloadLifecycleState.Failed, result.State);
        Assert.Equal("ERR_TLS_VALIDATION_FAILED", result.ErrorCode);
        Assert.DoesNotContain("USER", server.Commands, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PASS", server.Commands, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PasvMetadataEndpoint_IsBlockedAsSsrf()
    {
        var payload = new byte[1024];
        using var server = new MockFtpServer(payload,
            epsvReply: "502 EPSV not supported",
            pasvReply: "227 Entering Passive Mode (169,254,169,254,0,80)");
        var adapter = Adapter(new FtpTransferOptions(AllowUnencryptedPlainFtp: true, PreferExplicitTls: false));
        var root = NewRoot();
        var result = await adapter.ExecuteAsync(new DownloadTransferRequest(Guid.NewGuid(),
            new Uri(server.BaseUri), root, "payload.bin", payload.Length));
        Assert.Equal(DownloadLifecycleState.Failed, result.State);
        Assert.Equal("ERR_SSRF_BLOCKED", result.ErrorCode);
    }
}
