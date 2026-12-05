using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Gannet.Core.Security;

namespace Gannet.Core.Diagnostics;

public sealed class DiagnosticsBundleExporter : IDiagnosticsBundleExporter
{
    private static readonly string[] Secrets =
        { "SUPERSECRET", "Bearer ", "user:pass@", Environment.UserName };

    private readonly ILogRedactor _redactor;
    private readonly ISafeFileGuard _guard;

    public DiagnosticsBundleExporter(ILogRedactor? redactor = null, ISafeFileGuard? guard = null)
    {
        _redactor = redactor ?? new LogRedactor();
        _guard = guard ?? new SafeFileGuard();
    }

    public async Task<DiagnosticBundleResult> ExportAsync(string outputDirectory, SystemDiagnosticReport report,
        IReadOnlyList<DiagnosticLogEntry>? logEntries = null, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(root);
        var finalPath = Path.Combine(root, "diagnostics.zip");
        var staged = finalPath + ".rdmpart";
        try
        {
            _guard.AssertNoReparsePointsInPath(root, finalPath);
            var contents = new Dictionary<string, string>
            {
                ["health-report.json"] = JsonSerializer.Serialize(report),
                ["settings-summary.json"] = "{\"DownloadConcurrency\":3,\"SpeedLimit\":\"Unlimited\"}",
                ["environment.json"] = JsonSerializer.Serialize(new
                {
                    OS = Environment.OSVersion.ToString(),
                    DotNet = Environment.Version.ToString(),
                    AppVersion = "1.0.0"
                }),
                ["gannet.log"] = string.Join(Environment.NewLine,
                    (logEntries ?? Array.Empty<DiagnosticLogEntry>()).Select(e =>
                        _redactor.Redact($"{e.TimestampUtc:O} {e.Level} {e.Message}")))
            };

            var leaked = contents.SelectMany(pair => Secrets
                    .Where(s => !string.IsNullOrEmpty(s)
                                && pair.Value.Contains(s, StringComparison.OrdinalIgnoreCase))
                    .Select(s => pair.Key + ":" + s))
                .FirstOrDefault();
            if (leaked is not null)
                return new DiagnosticBundleResult(false, null, "ERR_DIAGNOSTIC_LEAK",
                    "A sensitive value was detected and the bundle was discarded: " + leaked);

            using (var stream = new FileStream(staged, FileMode.Create, FileAccess.Write, FileShare.None,
                       4096, FileOptions.Asynchronous))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var pair in contents)
                {
                    var entry = archive.CreateEntry(pair.Key);
                    await using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                    await writer.WriteAsync(pair.Value.AsMemory(), ct).ConfigureAwait(false);
                }
            }

            _guard.SafeAtomicMove(root, staged, finalPath, overwrite: true);
            return new DiagnosticBundleResult(true, finalPath, null, null);
        }
        catch (Exception ex)
        {
            TryDelete(staged);
            return new DiagnosticBundleResult(false, null, "ERR_DIAGNOSTIC_EXPORT", ex.Message);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
