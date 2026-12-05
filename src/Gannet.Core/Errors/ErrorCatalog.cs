using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;

namespace Gannet.Core.Errors;

public enum GannetErrorCode
{
    ErrNetworkDisconnected, ErrServerUnavailable, ErrAccessDenied, ErrAuthExpired,
    ErrInvalidUrl, ErrResumeUnsupported, ErrDiskFull, ErrInsufficientPermissions,
    ErrFileConflict, ErrCorruptData, ErrAppCrashRecovery, ErrBrowserDisconnected,
    ErrNativeHostFailure, ErrInvalidSettings, ErrInterruptedUpgrade,
    ErrHttpsDowngradeBlocked, ErrSsrfBlocked, ErrTlsValidationFailed,
    ErrUnencryptedFtpWarning, ErrQuotaExceeded, ErrAuthInsecureHttp,
    ErrStallTimeout, ErrUnknown
}

public enum RecoveryActionKind
{
    Resume, TryAgain, RefreshDownloadLink, UpdateSignIn, EditWebAddress,
    RestartFromBeginning, ChangeSaveFolder, KeepBoth, Replace, ResumeAll,
    CheckBrowserExtension, RepairBrowserIntegration, OpenSettings, RetryUpdate, None
}

public sealed record ErrorDescriptor(
    GannetErrorCode Code,
    string Title,
    string Message,
    RecoveryActionKind PrimaryAction,
    string PrimaryActionLabel);

/// <summary>Canonical 15-failure catalog (REQ-ERR-001, REQ-UX-001).</summary>
public static class ErrorCatalog
{
    private static readonly Dictionary<GannetErrorCode, ErrorDescriptor> Descriptors = new()
    {
        [GannetErrorCode.ErrNetworkDisconnected] = new(GannetErrorCode.ErrNetworkDisconnected, "Internet connection lost", "Your internet connection was interrupted. Your download is safe and will continue when you're back online.", RecoveryActionKind.Resume, "Resume"),
        [GannetErrorCode.ErrServerUnavailable] = new(GannetErrorCode.ErrServerUnavailable, "The website isn't responding", "The server is having trouble right now. We'll try again a few times before pausing.", RecoveryActionKind.TryAgain, "Try Again"),
        [GannetErrorCode.ErrAccessDenied] = new(GannetErrorCode.ErrAccessDenied, "This link can't be opened", "The website won't allow this download. The link may have expired or require permission.", RecoveryActionKind.RefreshDownloadLink, "Refresh Download Link"),
        [GannetErrorCode.ErrAuthExpired] = new(GannetErrorCode.ErrAuthExpired, "Sign-in has expired", "Please update your sign-in details for this website, then try again.", RecoveryActionKind.UpdateSignIn, "Update Sign-In"),
        [GannetErrorCode.ErrInvalidUrl] = new(GannetErrorCode.ErrInvalidUrl, "That web address isn't valid", "Please check the address and try again.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [GannetErrorCode.ErrResumeUnsupported] = new(GannetErrorCode.ErrResumeUnsupported, "This download can't continue from where it stopped", "Your progress is saved. You can start over if you'd like.", RecoveryActionKind.RestartFromBeginning, "Restart from Beginning"),
        [GannetErrorCode.ErrDiskFull] = new(GannetErrorCode.ErrDiskFull, "Not enough space on this drive", "Please choose a save folder with more free space. Your download is paused, not lost.", RecoveryActionKind.ChangeSaveFolder, "Change Save Folder"),
        [GannetErrorCode.ErrInsufficientPermissions] = new(GannetErrorCode.ErrInsufficientPermissions, "You don't have permission to save here", "Please choose a different save folder. Gannet will never ask for extra system permissions.", RecoveryActionKind.ChangeSaveFolder, "Change Save Folder"),
        [GannetErrorCode.ErrFileConflict] = new(GannetErrorCode.ErrFileConflict, "A file with this name already exists", "Choose whether to keep both files or replace the existing one.", RecoveryActionKind.KeepBoth, "Keep Both"),
        [GannetErrorCode.ErrCorruptData] = new(GannetErrorCode.ErrCorruptData, "The downloaded file didn't check out", "We kept the incomplete file so nothing is lost. You can safely start over.", RecoveryActionKind.RestartFromBeginning, "Restart from Beginning"),
        [GannetErrorCode.ErrAppCrashRecovery] = new(GannetErrorCode.ErrAppCrashRecovery, "Gannet recovered after an unexpected close", "Your downloads were safely paused and are ready to continue.", RecoveryActionKind.ResumeAll, "Resume All"),
        [GannetErrorCode.ErrBrowserDisconnected] = new(GannetErrorCode.ErrBrowserDisconnected, "The browser connection dropped", "Your browser download will continue normally. Check the extension if this keeps happening.", RecoveryActionKind.CheckBrowserExtension, "Check Browser Extension"),
        [GannetErrorCode.ErrNativeHostFailure] = new(GannetErrorCode.ErrNativeHostFailure, "The browser helper needs repair", "Your download is running through Gannet directly. You can repair the browser integration later.", RecoveryActionKind.RepairBrowserIntegration, "Repair Browser Integration"),
        [GannetErrorCode.ErrInvalidSettings] = new(GannetErrorCode.ErrInvalidSettings, "Some settings couldn't be read", "Safe defaults were loaded. You can review your settings any time.", RecoveryActionKind.OpenSettings, "Open Settings"),
        [GannetErrorCode.ErrInterruptedUpgrade] = new(GannetErrorCode.ErrInterruptedUpgrade, "The last update didn't finish", "Everything was rolled back safely. You can try the update again.", RecoveryActionKind.RetryUpdate, "Retry Update"),
        [GannetErrorCode.ErrHttpsDowngradeBlocked] = new(GannetErrorCode.ErrHttpsDowngradeBlocked, "An unsafe redirect was blocked", "The website tried to switch from a secure connection to an insecure one.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [GannetErrorCode.ErrSsrfBlocked] = new(GannetErrorCode.ErrSsrfBlocked, "This address isn't allowed", "For your safety, Gannet blocked a connection to a private network address.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [GannetErrorCode.ErrTlsValidationFailed] = new(GannetErrorCode.ErrTlsValidationFailed, "The website's security certificate isn't trusted", "Gannet won't download from a site it can't verify.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [GannetErrorCode.ErrUnencryptedFtpWarning] = new(GannetErrorCode.ErrUnencryptedFtpWarning, "This FTP server isn't encrypted", "This FTP server does not encrypt your download or login. Anyone on your network may be able to see it.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [GannetErrorCode.ErrQuotaExceeded] = new(GannetErrorCode.ErrQuotaExceeded, "Your download quota was reached", "Your download is paused and will continue when your quota resets.", RecoveryActionKind.TryAgain, "Try Again"),
        [GannetErrorCode.ErrAuthInsecureHttp] = new(GannetErrorCode.ErrAuthInsecureHttp, "Sign-in details can't be sent over this connection", "This website isn't secure, so Gannet did not send your sign-in details.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [GannetErrorCode.ErrStallTimeout] = new(GannetErrorCode.ErrStallTimeout, "The website stopped sending data", "Your download is safe and can be resumed.", RecoveryActionKind.TryAgain, "Try Again"),
        [GannetErrorCode.ErrUnknown] = new(GannetErrorCode.ErrUnknown, "Something went wrong", "Your download is safe. Please try again.", RecoveryActionKind.TryAgain, "Try Again")
    };

    public static ErrorDescriptor Get(GannetErrorCode code)
        => Descriptors.TryGetValue(code, out var d) ? d : Descriptors[GannetErrorCode.ErrUnknown];

    public static GannetErrorCode Classify(Exception ex, HttpStatusCode? statusCode = null)
    {
        if (statusCode is not null)
        {
            var code = (int)statusCode.Value;
            if (code == 403) return GannetErrorCode.ErrAccessDenied;
            if (code is 401 or 407) return GannetErrorCode.ErrAuthExpired;
            if (code is 404 or 410) return GannetErrorCode.ErrInvalidUrl;
            if (code == 416) return GannetErrorCode.ErrResumeUnsupported;
            if (code is 500 or 502 or 503 or 504) return GannetErrorCode.ErrServerUnavailable;
        }
        return ex switch
        {
            DownloadStallTimeoutException => GannetErrorCode.ErrStallTimeout,
            PersistenceDiskFullException => GannetErrorCode.ErrDiskFull,
            AuthenticationException => GannetErrorCode.ErrTlsValidationFailed,
            UnauthorizedAccessException => GannetErrorCode.ErrInsufficientPermissions,
            IOException io when IsDiskFull(io) => GannetErrorCode.ErrDiskFull,
            SocketException => GannetErrorCode.ErrNetworkDisconnected,
            HttpRequestException => GannetErrorCode.ErrServerUnavailable,
            _ => GannetErrorCode.ErrUnknown
        };
    }

    private static bool IsDiskFull(IOException ex)
        => ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027);
}
