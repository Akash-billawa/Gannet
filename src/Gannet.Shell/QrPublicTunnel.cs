using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Gannet.Core.Processes;

namespace Gannet.Shell;

/// <summary>
/// Manages an outbound OpenSSH reverse tunnel via pinggy.io so completed local
/// files served by <see cref="QrFileShareServer"/> can be reached over HTTPS.
/// </summary>
internal sealed partial class QrPublicTunnel : IDisposable
{
    private const int MaxDiagnosticLines = 40;
    private const string HealthMarkerHeader = "X-Gannet-Share";
    private const string HealthMarkerValue = "ok";
    private const string HealthExpectedBody = "gannet-health-ok";
    private const string PinggyDashboardHost = "dashboard.pinggy.io";

    private static readonly TimeSpan KeyGenTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan UrlDiscoveryTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SecondDomainWait = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan HealthCheckDeadline = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HealthConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HealthRetryDelay = TimeSpan.FromMilliseconds(350);

    private readonly Process _process;
    private readonly HttpClient _httpClient;
    private readonly CancellationTokenSource _disposeCts = new();
    private DataReceivedEventHandler? _outputHandler;
    private DataReceivedEventHandler? _errorHandler;
    private int _disposed;

    public string PublicBaseUrl { get; }
    public string ProviderName => "pinggy.io";

    private QrPublicTunnel(
        string publicBaseUrl,
        Process process,
        HttpClient httpClient,
        DataReceivedEventHandler outputHandler,
        DataReceivedEventHandler errorHandler)
    {
        PublicBaseUrl = publicBaseUrl;
        _process = process;
        _httpClient = httpClient;
        _outputHandler = outputHandler;
        _errorHandler = errorHandler;
    }

    public static async Task<QrPublicTunnel> StartAsync(int localPort, string healthPath, CancellationToken ct)
    {
        if (localPort <= 0 || localPort > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(localPort), localPort, "Local port must be between 1 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(healthPath))
        {
            throw new ArgumentException("Health path is required.", nameof(healthPath));
        }

        ct.ThrowIfCancellationRequested();

        var normalizedHealthPath = healthPath.StartsWith('/') ? healthPath : "/" + healthPath;
        var sshExePath = ResolveOpenSshExecutable("ssh.exe");
        var sshKeygenExePath = ResolveOpenSshExecutable("ssh-keygen.exe");

        var tunnelDir = GetTunnelDirectory();
        Directory.CreateDirectory(tunnelDir);

        var sshKeyPath = Path.Combine(tunnelDir, "id_ed25519");
        var knownHostsPath = Path.Combine(tunnelDir, "known_hosts");

        await EnsureSshKeyAsync(sshKeygenExePath, sshKeyPath, ct).ConfigureAwait(false);

        var sshArgs = BuildSshArguments(sshKeyPath, knownHostsPath, localPort);
        var startInfo = SafeChildWorkingDirectory.Apply(new ProcessStartInfo
        {
            FileName = sshExePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        });

        foreach (var arg in sshArgs)
        {
            startInfo.ArgumentList.Add(arg);
        }

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        var stateLock = new object();
        var diagnosticTail = new Queue<string>(MaxDiagnosticLines);
        var candidates = new List<string>();
        var seenCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var firstUrlTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondUrlTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processExitedTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        void AppendDiagnosticLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            var trimmed = line.Trim();
            var foundUrls = ParsePublicUrls(trimmed);

            lock (stateLock)
            {
                if (diagnosticTail.Count >= MaxDiagnosticLines)
                {
                    diagnosticTail.Dequeue();
                }

                diagnosticTail.Enqueue(trimmed);

                foreach (var url in foundUrls)
                {
                    if (seenCandidates.Add(url))
                    {
                        candidates.Add(url);
                        if (candidates.Count == 1)
                        {
                            firstUrlTcs.TrySetResult();
                        }
                        else if (candidates.Count >= 2)
                        {
                            secondUrlTcs.TrySetResult();
                        }
                    }
                }
            }
        }

        string FormatDiagnosticTail()
        {
            lock (stateLock)
            {
                if (diagnosticTail.Count == 0)
                {
                    return string.Empty;
                }

                return string.Join(Environment.NewLine, diagnosticTail);
            }
        }

        IReadOnlyList<string> SnapshotCandidates()
        {
            lock (stateLock)
            {
                return candidates.ToArray();
            }
        }

        DataReceivedEventHandler outputHandler = (_, e) => AppendDiagnosticLine(e.Data);
        DataReceivedEventHandler errorHandler = (_, e) => AppendDiagnosticLine(e.Data);
        EventHandler exitedHandler = (_, _) =>
        {
            var code = -1;
            try { code = process.ExitCode; } catch { }
            processExitedTcs.TrySetResult(code);
        };

        process.OutputDataReceived += outputHandler;
        process.ErrorDataReceived += errorHandler;
        process.Exited += exitedHandler;

        HttpClient? httpClient = null;
        try
        {
            try
            {
                if (!process.Start())
                {
                    throw new InvalidOperationException("Failed to start ssh.exe for the public QR tunnel.");
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                throw new InvalidOperationException($"Could not start ssh.exe ({sshExePath}): {ex.Message}", ex);
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            if (process.HasExited)
            {
                var code = -1;
                try { code = process.ExitCode; } catch { }
                processExitedTcs.TrySetResult(code);
            }

            await WaitForCandidateUrlsAsync(
                firstUrlTcs.Task,
                secondUrlTcs.Task,
                processExitedTcs.Task,
                SnapshotCandidates,
                FormatDiagnosticTail,
                ct).ConfigureAwait(false);

            httpClient = CreateHealthCheckHttpClient();

            var verifiedUrl = await VerifyCandidatesAsync(
                httpClient,
                normalizedHealthPath,
                SnapshotCandidates,
                processExitedTcs.Task,
                FormatDiagnosticTail,
                ct).ConfigureAwait(false);

            process.Exited -= exitedHandler;
            var tunnel = new QrPublicTunnel(verifiedUrl, process, httpClient, outputHandler, errorHandler);
            process = null!;
            httpClient = null;
            return tunnel;
        }
        catch
        {
            process.OutputDataReceived -= outputHandler;
            process.ErrorDataReceived -= errorHandler;
            process.Exited -= exitedHandler;
            KillAndDisposeProcess(process);
            try { httpClient?.Dispose(); } catch { }
            throw;
        }
    }

    internal static IReadOnlyList<string> ParsePublicUrls(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return Array.Empty<string>();
        }

        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in PinggyUrlRegex().Matches(output))
        {
            if (!match.Success)
            {
                continue;
            }

            try
            {
                var normalized = NormalizeBaseUrl(match.Value);
                if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) &&
                    string.Equals(uri.Host, PinggyDashboardHost, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (seen.Add(normalized))
                {
                    results.Add(normalized);
                }
            }
            catch (ArgumentException)
            {
                // Ignore malformed partial matches in terminal banners.
            }
        }

        return results;
    }

    internal static string NormalizeBaseUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("Public base URL is required.", nameof(url));
        }

        var trimmed = url.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException("Public base URL must be an absolute HTTPS URL.", nameof(url));
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Public base URL must use HTTPS.", nameof(url));
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("Public base URL must include a host.", nameof(url));
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("Public base URL must not contain user info.", nameof(url));
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException("Public base URL must not contain a query or fragment.", nameof(url));
        }

        return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
    }

    internal static IReadOnlyList<string> BuildSshArguments(string sshKeyPath, string knownHostsPath, int localPort)
    {
        if (string.IsNullOrWhiteSpace(sshKeyPath))
        {
            throw new ArgumentException("SSH key path is required.", nameof(sshKeyPath));
        }

        if (string.IsNullOrWhiteSpace(knownHostsPath))
        {
            throw new ArgumentException("Known hosts path is required.", nameof(knownHostsPath));
        }

        if (localPort <= 0 || localPort > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(localPort), localPort, "Local port must be between 1 and 65535.");
        }

        return new[]
        {
            "-T",
            "-p", "443",
            "-i", sshKeyPath,
            "-o", "IdentitiesOnly=yes",
            "-o", "BatchMode=yes",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", $"UserKnownHostsFile={knownHostsPath}",
            "-o", "ConnectTimeout=15",
            "-o", "ServerAliveInterval=30",
            "-o", "ServerAliveCountMax=3",
            "-o", "ExitOnForwardFailure=yes",
            "-o", "PreferredAuthentications=publickey",
            $"-R0:127.0.0.1:{localPort.ToString(CultureInfo.InvariantCulture)}",
            "a.pinggy.io"
        };
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try { _disposeCts.Cancel(); } catch { }

        if (_outputHandler is not null)
        {
            try { _process.OutputDataReceived -= _outputHandler; } catch { }
            _outputHandler = null;
        }

        if (_errorHandler is not null)
        {
            try { _process.ErrorDataReceived -= _errorHandler; } catch { }
            _errorHandler = null;
        }

        KillAndDisposeProcess(_process);

        try { _httpClient.Dispose(); } catch { }
        try { _disposeCts.Dispose(); } catch { }
    }

    private static string ResolveOpenSshExecutable(string executableName)
    {
        var systemRoot = Environment.GetEnvironmentVariable("SystemRoot");
        if (string.IsNullOrWhiteSpace(systemRoot))
        {
            systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        }

        if (!string.IsNullOrWhiteSpace(systemRoot))
        {
            var inboxPath = Path.Combine(systemRoot, "System32", "OpenSSH", executableName);
            if (File.Exists(inboxPath))
            {
                return inboxPath;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir, executableName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch
                {
                    // Ignore malformed PATH entries.
                }
            }
        }

        return executableName;
    }

    private static string GetTunnelDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath();
        }

        return Path.Combine(localAppData, "Gannet", "tunnel");
    }

    private static async Task EnsureSshKeyAsync(string sshKeygenExePath, string sshKeyPath, CancellationToken ct)
    {
        if (File.Exists(sshKeyPath) && new FileInfo(sshKeyPath).Length > 0)
        {
            return;
        }

        // Remove any zero-length private key or stale public key so ssh-keygen will not prompt for overwrite.
        if (File.Exists(sshKeyPath))
        {
            File.Delete(sshKeyPath);
        }

        var pubPath = sshKeyPath + ".pub";
        if (File.Exists(pubPath))
        {
            File.Delete(pubPath);
        }

        var startInfo = SafeChildWorkingDirectory.Apply(new ProcessStartInfo
        {
            FileName = sshKeygenExePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        });

        startInfo.ArgumentList.Add("-q");
        startInfo.ArgumentList.Add("-t");
        startInfo.ArgumentList.Add("ed25519");
        startInfo.ArgumentList.Add("-N");
        startInfo.ArgumentList.Add(string.Empty);
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add(sshKeyPath);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start ssh-keygen.exe to create the tunnel SSH key.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            throw new InvalidOperationException($"Could not start ssh-keygen.exe ({sshKeygenExePath}): {ex.Message}", ex);
        }

        try
        {
            process.StandardInput.Close();
        }
        catch
        {
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(KeyGenTimeout);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            KillProcessTreeQuietly(process);
            throw new InvalidOperationException("Timed out waiting for ssh-keygen.exe to generate the tunnel key.");
        }
        catch (OperationCanceledException)
        {
            KillProcessTreeQuietly(process);
            throw;
        }

        var stderr = (await stderrTask.ConfigureAwait(false)).Trim();
        _ = await stdoutTask.ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(stderr)
                ? $"exit code {process.ExitCode}"
                : stderr;
            throw new InvalidOperationException($"Failed to generate tunnel SSH key: {detail}");
        }

        if (!File.Exists(sshKeyPath) || new FileInfo(sshKeyPath).Length == 0)
        {
            throw new InvalidOperationException("ssh-keygen completed without creating a valid tunnel SSH key.");
        }
    }

    private static async Task WaitForCandidateUrlsAsync(
        Task firstUrlTask,
        Task secondUrlTask,
        Task<int> processExitedTask,
        Func<IReadOnlyList<string>> snapshotCandidates,
        Func<string> formatDiagnosticTail,
        CancellationToken ct)
    {
        using var discoveryCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        discoveryCts.CancelAfter(UrlDiscoveryTimeout);

        var discoveryDelayTask = Task.Delay(Timeout.InfiniteTimeSpan, discoveryCts.Token);
        var completed = await Task.WhenAny(firstUrlTask, processExitedTask, discoveryDelayTask).ConfigureAwait(false);

        if (ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
        }

        if (completed == processExitedTask && snapshotCandidates().Count == 0)
        {
            var exitCode = await processExitedTask.ConfigureAwait(false);
            throw BuildFailureException($"SSH tunnel exited (code {exitCode}) before providing a public URL.", formatDiagnosticTail());
        }

        if (completed == discoveryDelayTask && snapshotCandidates().Count == 0)
        {
            throw BuildFailureException("Timed out waiting for pinggy.io to return a public URL.", formatDiagnosticTail());
        }

        if (snapshotCandidates().Count == 0)
        {
            throw BuildFailureException("pinggy.io did not return a public URL.", formatDiagnosticTail());
        }

        if (secondUrlTask.IsCompleted || processExitedTask.IsCompleted)
        {
            return;
        }

        using var secondWaitCts = CancellationTokenSource.CreateLinkedTokenSource(discoveryCts.Token);
        secondWaitCts.CancelAfter(SecondDomainWait);
        var secondDelayTask = Task.Delay(Timeout.InfiniteTimeSpan, secondWaitCts.Token);
        await Task.WhenAny(secondUrlTask, processExitedTask, secondDelayTask).ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();
    }

    private static async Task<string> VerifyCandidatesAsync(
        HttpClient httpClient,
        string normalizedHealthPath,
        Func<IReadOnlyList<string>> snapshotCandidates,
        Task<int> processExitedTask,
        Func<string> formatDiagnosticTail,
        CancellationToken ct)
    {
        var deadlineTicks = Environment.TickCount64 + (long)HealthCheckDeadline.TotalMilliseconds;
        string? lastReason = null;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            if (processExitedTask.IsCompleted)
            {
                var exitCode = await processExitedTask.ConfigureAwait(false);
                throw BuildFailureException($"SSH tunnel exited (code {exitCode}) during health check.", formatDiagnosticTail());
            }

            var remainingMs = deadlineTicks - Environment.TickCount64;
            if (remainingMs <= 0)
            {
                break;
            }

            var candidates = snapshotCandidates();
            foreach (var candidate in candidates)
            {
                ct.ThrowIfCancellationRequested();

                if (processExitedTask.IsCompleted)
                {
                    var exitCode = await processExitedTask.ConfigureAwait(false);
                    throw BuildFailureException($"SSH tunnel exited (code {exitCode}) during health check.", formatDiagnosticTail());
                }

                remainingMs = deadlineTicks - Environment.TickCount64;
                if (remainingMs <= 0)
                {
                    break;
                }

                var requestTimeoutMs = Math.Min(remainingMs, (long)HealthConnectTimeout.TotalMilliseconds);
                using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                requestCts.CancelAfter(TimeSpan.FromMilliseconds(requestTimeoutMs));

                try
                {
                    var healthUrl = $"{candidate}{normalizedHealthPath}";
                    using var response = await httpClient.GetAsync(healthUrl, requestCts.Token).ConfigureAwait(false);
                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        lastReason = $"HTTP {(int)response.StatusCode} from {candidate}";
                        continue;
                    }

                    if (!response.Headers.TryGetValues(HealthMarkerHeader, out var markerValues) ||
                        !markerValues.Any(v => string.Equals(v.Trim(), HealthMarkerValue, StringComparison.Ordinal)))
                    {
                        lastReason = $"Missing {HealthMarkerHeader} marker from {candidate}";
                        continue;
                    }

                    var body = await response.Content.ReadAsStringAsync(requestCts.Token).ConfigureAwait(false);
                    if (!string.Equals(body, HealthExpectedBody, StringComparison.Ordinal))
                    {
                        lastReason = $"Unexpected health body from {candidate}";
                        continue;
                    }

                    return candidate;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
                {
                    lastReason = ex.Message;
                }
            }

            remainingMs = deadlineTicks - Environment.TickCount64;
            if (remainingMs <= 0)
            {
                break;
            }

            var delayMs = Math.Min(remainingMs, (long)HealthRetryDelay.TotalMilliseconds);
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            delayCts.CancelAfter(TimeSpan.FromMilliseconds(delayMs));
            var delayTask = Task.Delay(Timeout.InfiniteTimeSpan, delayCts.Token);
            await Task.WhenAny(processExitedTask, delayTask).ConfigureAwait(false);
        }

        var reason = string.IsNullOrWhiteSpace(lastReason)
            ? "Public tunnel health check timed out."
            : $"Public tunnel health check failed: {lastReason}";
        throw BuildFailureException(reason, formatDiagnosticTail());
    }

    private static HttpClient CreateHealthCheckHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = HealthConnectTimeout
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = HealthConnectTimeout
        };

        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Gannet/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Pinggy-No-Screen", "true");
        return client;
    }

    private static InvalidOperationException BuildFailureException(string message, string diagnosticTail)
    {
        if (string.IsNullOrWhiteSpace(diagnosticTail))
        {
            return new InvalidOperationException(message);
        }

        return new InvalidOperationException($"{message}{Environment.NewLine}{diagnosticTail}");
    }

    private static void KillAndDisposeProcess(Process? process)
    {
        if (process is null)
        {
            return;
        }

        KillProcessTreeQuietly(process);
        try { process.Dispose(); } catch { }
    }

    private static void KillProcessTreeQuietly(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }

    [GeneratedRegex(@"https://[a-z0-9-]+\.(?:free\.pinggy\.net|run\.pinggy-free\.link)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PinggyUrlRegex();
}
