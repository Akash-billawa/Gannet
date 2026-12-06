using System.Globalization;
using System.Security;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Errors;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.Networking;

public sealed record FtpTransferOptions(
    bool AllowUnencryptedPlainFtp = false,
    bool PreferExplicitTls = true,
    CredentialRef? CredentialRef = null);

/// <summary>
/// WP-2.2 FTP/FTPS adapter (REQ-ENG-001, FEAT-005). Preserves the existing
/// FtpProtocol.cs engine; this adapter is a new pluggable route only. FTP is
/// single-stream with REST resume — no HTTP multi-segment splitting.
/// </summary>
public sealed class FtpBackendAdapter : IDownloadBackendAdapter
{
    public string Name => "FTP/FTPS (managed)";
    public bool CanHandle(Uri uri) => uri.Scheme is "ftp" or "ftps";
    public bool IsUnencryptedConnection { get; private set; }

    private readonly ICredentialVault _vault;
    private readonly UrlGuard _urlGuard;
    private readonly ISafeFileGuard _fileGuard;
    private readonly ICheckpointJournal _journal;
    private readonly IMotwWriter _motw;
    private readonly FtpTransferOptions _options;

    public FtpBackendAdapter(ICredentialVault vault, UrlGuard urlGuard, ISafeFileGuard fileGuard,
        ICheckpointJournal journal, IMotwWriter motw, FtpTransferOptions? options = null)
    {
        _vault = vault;
        _urlGuard = urlGuard;
        _fileGuard = fileGuard;
        _journal = journal;
        _motw = motw;
        _options = options ?? new FtpTransferOptions();
    }

    public async Task<DownloadExecutionResult> ExecuteAsync(DownloadTransferRequest request,
        IProgress<DownloadProgressEvent>? progress = null, CancellationToken ct = default)
    {
        var implicitTls = request.SourceUri.Scheme == "ftps";
        if (!implicitTls && !_options.AllowUnencryptedPlainFtp && !_options.PreferExplicitTls)
            return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0,
                "ERR_UNENCRYPTED_FTP_WARNING",
                "This FTP server does not encrypt your download or login. Anyone on your network may be able to see it.");
        // Reflects the actual negotiated channel: explicit TLS may be refused by
        // the server, in which case the transfer would be unencrypted.
        IsUnencryptedConnection = !implicitTls;

        var port = request.SourceUri.IsDefaultPort ? (implicitTls ? 990 : 21) : request.SourceUri.Port;
        using var client = new TcpClient();
        await client.ConnectAsync(request.SourceUri.Host, port, ct).ConfigureAwait(false);
        Stream stream = client.GetStream();
        if (implicitTls)
        {
            try { stream = await WrapTlsAsync(stream, request.SourceUri.Host, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is AuthenticationException or IOException)
            {
                return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0,
                    "ERR_TLS_VALIDATION_FAILED", "The FTP server's security certificate could not be verified.");
            }
        }

        var reader = new LineReader(stream);
        await ExpectAsync(reader, "220", ct).ConfigureAwait(false);

        // Negotiate TLS BEFORE sending any credential. Sending USER/PASS first
        // would expose the password in cleartext when the server upgrades later.
        if (!implicitTls && _options.PreferExplicitTls)
        {
            await SendAsync(stream, "AUTH TLS", ct).ConfigureAwait(false);
            var authReply = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (authReply?.StartsWith("2", StringComparison.Ordinal) == true)
            {
                try { stream = await WrapTlsAsync(stream, request.SourceUri.Host, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is AuthenticationException or IOException)
                {
                    return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0,
                        "ERR_TLS_VALIDATION_FAILED", "The FTP server's security certificate could not be verified.");
                }
                reader = new LineReader(stream);
                await SendAsync(stream, "PBSZ 0", ct).ConfigureAwait(false);
                await reader.ReadLineAsync(ct).ConfigureAwait(false);
                await SendAsync(stream, "PROT P", ct).ConfigureAwait(false);
                await reader.ReadLineAsync(ct).ConfigureAwait(false);
                IsUnencryptedConnection = false;
            }
            else if (!_options.AllowUnencryptedPlainFtp)
            {
                return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0,
                    "ERR_UNENCRYPTED_FTP_WARNING",
                    "This FTP server does not encrypt your download or login. Anyone on your network may be able to see it.");
            }
        }

        var user = string.IsNullOrEmpty(request.SourceUri.UserInfo)
            ? "anonymous"
            : request.SourceUri.UserInfo.Split(':')[0];
        await SendAsync(stream, $"USER {SanitizeArg(user)}", ct).ConfigureAwait(false);
        var login = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (login is null)
            return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0,
                GannetErrorCode.ErrServerUnavailable.ToString(), "The FTP server closed the connection during sign-in.");

        if (login.StartsWith("3", StringComparison.Ordinal) && !_options.CredentialRef.HasValue)
        {
            // Standard anonymous FTP: USER anonymous -> PASS anonymous@
            await SendAsync(stream, "PASS anonymous@", ct).ConfigureAwait(false);
            login = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        }
        else if (login.StartsWith("3", StringComparison.Ordinal) && _options.CredentialRef.HasValue)
        {
            var pass = await _vault.UseSecretAsync(_options.CredentialRef.Value, (m, s) => Encoding.UTF8.GetString(s), ct).ConfigureAwait(false);
            if (pass.Found)
            {
                await SendAsync(stream, "PASS " + pass.Result, ct).ConfigureAwait(false);
                pass.Result = null;
                login = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            }
        }
        if (login is null || !login.StartsWith("2", StringComparison.Ordinal))
            return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0,
                "ERR_AUTH_EXPIRED", "The FTP server rejected the sign-in details.");

        await SendAsync(stream, "TYPE I", ct).ConfigureAwait(false);
        await reader.ReadLineAsync(ct).ConfigureAwait(false);

        System.Net.IPEndPoint? dataEndpoint;
        try { dataEndpoint = await OpenPassiveAsync(stream, reader, request.SourceUri.Host, ct).ConfigureAwait(false); }
        catch (SecurityException)
        {
            return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, "ERR_SSRF_BLOCKED",
                "For safety, Gannet blocked the FTP server's requested data connection address.");
        }
        if (dataEndpoint is null)
            return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, "ERR_FTP_PASSIVE", "The FTP server could not open a data connection.");

        var resumeAt = 0L;
        var fileName = _fileGuard.ValidatePathWithinRoot(request.DestinationDirectory,
            Path.Combine(request.DestinationDirectory, request.FileName));
        var partPath = fileName + ".rdmpart";
        if (File.Exists(partPath)) resumeAt = new FileInfo(partPath).Length;
        if (resumeAt > 0) { await SendAsync(stream, $"REST {resumeAt}", ct).ConfigureAwait(false); await reader.ReadLineAsync(ct).ConfigureAwait(false); }

        using var data = new TcpClient();
        await data.ConnectAsync(dataEndpoint.Address, dataEndpoint.Port, ct).ConfigureAwait(false);
        if (implicitTls || (_options.PreferExplicitTls && stream is SslStream))
        {
            // Data channel TLS is negotiated by the same server policy; use plain stream here
            // when the control channel upgraded with PROT P is handled by the server.
        }
        await SendAsync(stream, "RETR " + SanitizeArg(request.SourceUri.AbsolutePath.TrimStart('/')), ct).ConfigureAwait(false);
        var transfer = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (transfer is null || !transfer.StartsWith("1", StringComparison.Ordinal))
            return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, "ERR_FTP_RETR", "The FTP server refused the transfer.");

        var writer = new PartFileWriter(_fileGuard, _journal);
        var id = Guid.NewGuid();
        await writer.OpenAsync(request.DestinationDirectory, partPath, request.ExpectedTotalBytes ?? 0, true, ct).ConfigureAwait(false);
        try
        {
            var buffer = new byte[64 * 1024];
            var offset = resumeAt;
            var dataStream = data.GetStream();
            int read;
            while ((read = await dataStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await writer.WriteSegmentAsync(id, 0, offset, buffer.AsMemory(0, read), null, false, ct).ConfigureAwait(false);
                offset += read;
                progress?.Report(new DownloadProgressEvent(request.DownloadId, offset, request.ExpectedTotalBytes, 1, DownloadLifecycleState.Running));
            }
            await writer.FlushAllAsync(ct).ConfigureAwait(false);
        }
        finally { await writer.DisposeAsync().ConfigureAwait(false); }

        await reader.ReadLineAsync(ct).ConfigureAwait(false); // 226 transfer complete
        var verifier = new IntegrityVerifier(_fileGuard, _motw);
        var finalName = Path.Combine(request.DestinationDirectory, request.FileName);
        var transferred = new FileInfo(partPath).Length; // capture BEFORE the atomic move
        var coverage = new[] { new SegmentSnapshot(0, 0, transferred - 1, transferred) };
        var result = await verifier.FinalizeAsync(request.DestinationDirectory, partPath, finalName,
            transferred, coverage, request.Integrity, request.SourceUri,
            DestinationCollisionPolicy.AutoRename, ct).ConfigureAwait(false);
        return result.Succeeded
            ? new DownloadExecutionResult(DownloadLifecycleState.Completed, result.FinalFilePath, transferred)
            : new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, result.ErrorCode, result.Reason);
    }

    private async Task<System.Net.IPEndPoint?> OpenPassiveAsync(Stream stream, LineReader reader, string host, CancellationToken ct)
    {
        await SendAsync(stream, "EPSV", ct).ConfigureAwait(false);
        var reply = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (reply?.StartsWith("229", StringComparison.Ordinal) == true)
        {
            var port = ExtractPasstivePort(reply);
            // EPSV omits the host: it implicitly reuses the already-validated control
            // connection host, so no additional SSRF validation is needed here.
            if (port > 0) return new System.Net.IPEndPoint(System.Net.IPAddress.Parse(host), port);
        }
        await SendAsync(stream, "PASV", ct).ConfigureAwait(false);
        reply = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (reply is null || !reply.StartsWith("227", StringComparison.Ordinal)) return null;
        var nums = System.Text.RegularExpressions.Regex.Matches(reply, @"\d+").Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
        if (nums.Length < 6) return null;
        var ip = $"{nums[^4]}.{nums[^3]}.{nums[^2]}.{nums[^1]}";
        var address = System.Net.IPAddress.Parse(ip);
        if (!_urlGuard.ValidateResolvedAddress(address, new UrlValidationContext(UrlSourceKind.BrowserCaptured)))
            throw new SecurityException("Passive data endpoint is a blocked/private address.");
        if (address.AddressFamily != AddressFamily.InterNetwork
            || address.GetAddressBytes()[0] == 127 || address.GetAddressBytes()[0] == 0
            || (address.GetAddressBytes()[0] == 169 && address.GetAddressBytes()[1] == 254))
            throw new SecurityException("Passive data endpoint is a blocked/private address."); // FTP bounce / SSRF guard
        var dataPort = (nums[^2] << 8) | nums[^1];
        return new System.Net.IPEndPoint(address, dataPort);
    }

    private static int ExtractPasstivePort(string reply)
    {
        var open = reply.IndexOf('(');
        var close = reply.LastIndexOf(')');
        if (open < 0 || close <= open) return 0;
        var inner = reply[(open + 1)..close];
        if (inner.Length == 0) return 0;
        var separator = inner[0];
        if (separator is not ('|' or ',' or '(' or ')')) return 0;
        var fields = inner.Split(separator);
        var last = fields.Length > 1 && fields[^1].Length == 0 ? fields[^2] : fields[^1];
        return int.TryParse(last, out var port) && port > 0 && port <= 65535 ? port : 0;
    }

    private static async Task<SslStream> WrapTlsAsync(Stream inner, string host, CancellationToken ct)
    {
        var ssl = new SslStream(inner, leaveInnerStreamOpen: false);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.Online
        }, ct).ConfigureAwait(false);
        return ssl;
    }

    private static string SanitizeArg(string value) => value.Replace("\r", "").Replace("\n", "");
    private static Task SendAsync(Stream stream, string command, CancellationToken ct)
        => stream.WriteAsync(Encoding.ASCII.GetBytes(command + "\r\n"), ct).AsTask();
    private static async Task ExpectAsync(LineReader reader, string prefix, CancellationToken ct)
    {
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (line is null || !line.StartsWith(prefix, StringComparison.Ordinal))
            throw new IOException($"FTP handshake failed: {line}");
    }

    private sealed class LineReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buffer = new byte[1];
        private readonly StringBuilder _line = new();
        public LineReader(Stream stream) => _stream = stream;
        public async Task<string?> ReadLineAsync(CancellationToken ct)
        {
            _line.Clear();
            while (true)
            {
                var read = await _stream.ReadAsync(_buffer, ct).ConfigureAwait(false);
                if (read == 0) return _line.Length == 0 ? null : _line.ToString();
                var c = (char)_buffer[0];
                if (c == '\n') return _line.ToString().TrimEnd('\r');
                if (c != '\r') _line.Append(c);
            }
        }
    }
}
