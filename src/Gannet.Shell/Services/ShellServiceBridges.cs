using System.Windows;
using Gannet.Core.AppConfiguration;
using Gannet.Core.Categories;
using Gannet.Core.Diagnostics;
using Gannet.Core.I18n;
using Gannet.Core.Persistence;

namespace Gannet.Shell.Services;

public sealed record ShellSettingsSnapshot(AppSettingsModel Settings,
    IReadOnlyList<SettingsValidationNotice> Notices);

public static class ShellSettingsBridge
{
    public static async Task<ShellSettingsSnapshot> LoadAsync(ISettingsService settings,
        CancellationToken ct = default)
    {
        var model = await settings.LoadAsync(ct).ConfigureAwait(false);
        return new ShellSettingsSnapshot(model, settings.LastNotices);
    }

    public static async Task<ShellSettingsSnapshot> SaveAsync(ISettingsService settings,
        AppSettingsModel model, CancellationToken ct = default)
    {
        var clamped = settings.Clamp(model);
        var notices = settings.LastNotices.ToArray();
        await settings.SaveAsync(clamped, ct).ConfigureAwait(false);
        return new ShellSettingsSnapshot(clamped, notices);
    }
}

public static class ShellCategoriesBridge
{
    public static CategoryMatchResult MatchDestination(ICategoryMatcher matcher, string fileName,
        string? contentType = null) => matcher.Match(fileName, contentType);

    public static string SafeFolder(ICategoryMatcher matcher, string folderName, string destinationRoot)
        => matcher.BuildSafeFolder(folderName, destinationRoot);
}

public static class ShellDiagnosticsBridge
{
    public static Task WriteAsync(IRedactedLogWriter writer, string message, string? source = null,
        CancellationToken ct = default)
        => writer.WriteAsync(DiagnosticLogLevel.Info, message, source, ct);

    public static Task<IReadOnlyList<DiagnosticLogEntry>> ReadRecentAsync(IRedactedLogWriter writer,
        int maxLines = 200, CancellationToken ct = default)
        => writer.ReadRecentEntriesAsync(maxLines, ct);

    public static Task<DiagnosticBundleResult> ExportAsync(IDiagnosticsBundleExporter exporter,
        string outputDirectory, SystemDiagnosticReport report, IReadOnlyList<DiagnosticLogEntry> logs,
        CancellationToken ct = default)
        => exporter.ExportAsync(outputDirectory, report, logs, ct);
}

public static class ShellRecoveryBanner
{
    public static string? Describe(RecoveryReport? report)
    {
        if (report is null) return null;
        if (report.WasUncleanShutdown && report.InterruptedDownloadsPausedCount > 0)
            return $"Gannet paused {report.InterruptedDownloadsPausedCount} interrupted downloads safely after an unexpected shutdown.";
        if (report.CorruptStoresRecovered.Count > 0)
            return "Gannet restored your saved settings after an unexpected shutdown.";
        return null;
    }
}

public static class ShellLocalizationBridge
{
    public static void ApplyFlowDirection(FrameworkElement root, ILocalizationService localization)
        => root.FlowDirection = localization.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public static string FormatSize(CultureFormattingService formatting, long bytes, ILocalizationService localization)
    {
        System.Globalization.CultureInfo culture;
        try { culture = System.Globalization.CultureInfo.GetCultureInfo(localization.CurrentCultureTag); }
        catch (System.Globalization.CultureNotFoundException)
        { culture = System.Globalization.CultureInfo.InvariantCulture; }
        return formatting.FormatBytes(bytes, culture);
    }
}
