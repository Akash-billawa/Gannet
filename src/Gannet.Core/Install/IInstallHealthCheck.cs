namespace Gannet.Core.Install;

public interface IInstallHealthCheck
{
    Task<InstallHealthReport> RunAsync(string appDirectory, string dataRootPath,
        IReadOnlyList<string>? requiredBinaries = null,
        IReadOnlyDictionary<string, string>? expectedBinarySha256 = null,
        bool ignoreUpgradeMarker = false,
        CancellationToken ct = default);
}
