namespace Gannet.Core.AppConfiguration;

public sealed record GeneralSettings(string Language = "en", bool StartWithSystem = false, bool MinimizeToTray = true);
public sealed record DownloadsSettings(int MaxConcurrentDownloads = 3, int MaxSegmentsPerDownload = 8,
    string DefaultSaveFolder = "Downloads", bool PromptForFolder = true);
public sealed record ConnectionSettings(int ConnectTimeoutSeconds = 15, int ReadTimeoutSeconds = 30);
public sealed record BrowserSettings(bool CaptureEnabled = true, bool NotifyOnCapture = true);
public sealed record ProxySettings(string Mode = "System", bool BypassLocal = true, string? ProxyProfileId = null);
public sealed record SecuritySettings(bool BlockUntrustedTls = true, bool WriteMotw = true, bool RedactLogs = true);
public sealed record UpdatesSettings(bool AutoCheckEnabled = false, int CheckIntervalDays = 7);
public sealed record AdvancedSettings(int MaxLogBytes = 52_428_800, int MinFreeDiskFloorBytes = 209_715_200,
    int GrabberRequestsPerSecond = 4, int PeriodicSyncMinutes = 60);

public sealed record AppSettingsModel(
    GeneralSettings General,
    DownloadsSettings Downloads,
    ConnectionSettings Connection,
    BrowserSettings Browser,
    ProxySettings Proxy,
    SecuritySettings Security,
    UpdatesSettings Updates,
    AdvancedSettings Advanced)
{
    public static AppSettingsModel Default => new(
        new GeneralSettings(), new DownloadsSettings(), new ConnectionSettings(), new BrowserSettings(),
        new ProxySettings(), new SecuritySettings(), new UpdatesSettings(), new AdvancedSettings());
}

public sealed record SettingsValidationNotice(string Field, string UserMessage);
