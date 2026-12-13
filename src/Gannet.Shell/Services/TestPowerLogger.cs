#if DEBUG
using System.IO;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;

namespace Gannet.Shell.Services;

internal sealed class TestPowerLoggerExecutor : ISystemPowerExecutor
{
    public Task<PowerActionResult> ExecuteAsync(
        PostQueueActionKind action,
        string reason,
        Guid requestId,
        CancellationToken ct = default)
    {
        try
        {
            var logPath = Environment.GetEnvironmentVariable("GANNET_TEST_POWER_LOG");
            if (string.IsNullOrWhiteSpace(logPath))
            {
                logPath = Path.Combine(Path.GetTempPath(), "gannet-power-log.txt");
            }

            var dir = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var line = $"{DateTimeOffset.Now:O} action={action} reason={reason} requestId={requestId}{Environment.NewLine}";
            File.AppendAllText(logPath, line);
        }
        catch
        {
            // Swallow log IO errors in debug test logger.
        }

        return Task.FromResult(new PowerActionResult(
            requestId,
            action,
            true,
            "logged-only (test)",
            DateTimeOffset.UtcNow));
    }
}
#endif
