using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using ReaDM.Core.Networking;
using ReaDM.Core.Persistence;

namespace ReaDM.Core.Errors;

public enum ReaDmErrorCode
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
    ReaDmErrorCode Code,
    string Title,
    string Message,
    RecoveryActionKind PrimaryAction,
    string PrimaryActionLabel);

/// <summary>Canonical 15-failure catalog (REQ-ERR-001, REQ-UX-001).</summary>
public static class ErrorCatalog
{
    private static readonly Dictionary<ReaDmErrorCode, ErrorDescriptor> Descriptors = new()
    {
        [ReaDmErrorCode.ErrNetworkDisconnected] = new(ReaDmErrorCode.ErrNetworkDisconnected, "Internet connection lost", "Your internet connection was interrupted. Your download is safe and will continue when you're back online.", RecoveryActionKind.Resume, "Resume"),
        [ReaDmErrorCode.ErrServerUnavailable] = new(ReaDmErrorCode.ErrServerUnavailable, "The website isn't responding", "The server is having trouble right now. We'll try again a few times before pausing.", RecoveryActionKind.TryAgain, "Try Again"),
        [ReaDmErrorCode.ErrAccessDenied] = new(ReaDmErrorCode.ErrAccessDenied, "This link can't be opened", "The website won't allow this download. The link may have expired or require permission.", RecoveryActionKind.RefreshDownloadLink, "Refresh Download Link"),
        [ReaDmErrorCode.ErrAuthExpired] = new(ReaDmErrorCode.ErrAuthExpired, "Sign-in has expired", "Please update your sign-in details for this website, then try again.", RecoveryActionKind.UpdateSignIn, "Update Sign-In"),
        [ReaDmErrorCode.ErrInvalidUrl] = new(ReaDmErrorCode.ErrInvalidUrl, "That web address isn't valid", "Please check the address and try again.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [ReaDmErrorCode.ErrResumeUnsupported] = new(ReaDmErrorCode.ErrResumeUnsupported, "This download can't continue from where it stopped", "Your progress is saved. You can start over if you'd like.", RecoveryActionKind.RestartFromBeginning, "Restart from Beginning"),
        [ReaDmErrorCode.ErrDiskFull] = new(ReaDmErrorCode.ErrDiskFull, "Not enough space on this drive", "Please choose a save folder with more free space. Your download is paused, not lost.", RecoveryActionKind.ChangeSaveFolder, "Change Save Folder"),
        [ReaDmErrorCode.ErrInsufficientPermissions] = new(ReaDmErrorCode.ErrInsufficientPermissions, "You don't have permission to save here", "Please choose a different save folder. ReaDM will never ask for extra system permissions.", RecoveryActionKind.ChangeSaveFolder, "Change Save Folder"),
        [ReaDmErrorCode.ErrFileConflict] = new(ReaDmErrorCode.ErrFileConflict, "A file with this name already exists", "Choose whether to keep both files or replace the existing one.", RecoveryActionKind.KeepBoth, "Keep Both"),
        [ReaDmErrorCode.ErrCorruptData] = new(ReaDmErrorCode.ErrCorruptData, "The downloaded file didn't check out", "We kept the incomplete file so nothing is lost. You can safely start over.", RecoveryActionKind.RestartFromBeginning, "Restart from Beginning"),
        [ReaDmErrorCode.ErrAppCrashRecovery] = new(ReaDmErrorCode.ErrAppCrashRecovery, "ReaDM recovered after an unexpected close", "Your downloads were safely paused and are ready to continue.", RecoveryActionKind.ResumeAll, "Resume All"),
        [ReaDmErrorCode.ErrBrowserDisconnected] = new(ReaDmErrorCode.ErrBrowserDisconnected, "The browser connection dropped", "Your browser download will continue normally. Check the extension if this keeps happening.", RecoveryActionKind.CheckBrowserExtension, "Check Browser Extension"),
        [ReaDmErrorCode.ErrNativeHostFailure] = new(ReaDmErrorCode.ErrNativeHostFailure, "The browser helper needs repair", "Your download is running through ReaDM directly. You can repair the browser integration later.", RecoveryActionKind.RepairBrowserIntegration, "Repair Browser Integration"),
        [ReaDmErrorCode.ErrInvalidSettings] = new(ReaDmErrorCode.ErrInvalidSettings, "Some settings couldn't be read", "Safe defaults were loaded. You can review your settings any time.", RecoveryActionKind.OpenSettings, "Open Settings"),
        [ReaDmErrorCode.ErrInterruptedUpgrade] = new(ReaDmErrorCode.ErrInterruptedUpgrade, "The last update didn't finish", "Everything was rolled back safely. You can try the update again.", RecoveryActionKind.RetryUpdate, "Retry Update"),
        [ReaDmErrorCode.ErrHttpsDowngradeBlocked] = new(ReaDmErrorCode.ErrHttpsDowngradeBlocked, "An unsafe redirect was blocked", "The website tried to switch from a secure connection to an insecure one.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [ReaDmErrorCode.ErrSsrfBlocked] = new(ReaDmErrorCode.ErrSsrfBlocked, "This address isn't allowed", "For your safety, ReaDM blocked a connection to a private network address.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [ReaDmErrorCode.ErrTlsValidationFailed] = new(ReaDmErrorCode.ErrTlsValidationFailed, "The website's security certificate isn't trusted", "ReaDM won't download from a site it can't verify.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [ReaDmErrorCode.ErrUnencryptedFtpWarning] = new(ReaDmErrorCode.ErrUnencryptedFtpWarning, "This FTP server isn't encrypted", "This FTP server does not encrypt your download or login. Anyone on your network may be able to see it.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [ReaDmErrorCode.ErrQuotaExceeded] = new(ReaDmErrorCode.ErrQuotaExceeded, "Your download quota was reached", "Your download is paused and will continue when your quota resets.", RecoveryActionKind.TryAgain, "Try Again"),
        [ReaDmErrorCode.ErrAuthInsecureHttp] = new(ReaDmErrorCode.ErrAuthInsecureHttp, "Sign-in details can't be sent over this connection", "This website isn't secure, so ReaDM did not send your sign-in details.", RecoveryActionKind.EditWebAddress, "Edit Web Address"),
        [ReaDmErrorCode.ErrStallTimeout] = new(ReaDmErrorCode.ErrStallTimeout, "The website stopped sending data", "Your download is safe and can be resumed.", RecoveryActionKind.TryAgain, "Try Again"),
        [ReaDmErrorCode.ErrUnknown] = new(ReaDmErrorCode.ErrUnknown, "Something went wrong", "Your download is safe. Please try again.", RecoveryActionKind.TryAgain, "Try Again")
    };

    public static ErrorDescriptor Get(ReaDmErrorCode code)
        => Descriptors.TryGetValue(code, out var d) ? d : Descriptors[ReaDmErrorCode.ErrUnknown];

    public static ReaDmErrorCode Classify(Exception ex, HttpStatusCode? statusCode = null)
    {
        if (statusCode is not null)
        {
            var code = (int)statusCode.Value;
            if (code == 403) return ReaDmErrorCode.ErrAccessDenied;
            if (code is 401 or 407) return ReaDmErrorCode.ErrAuthExpired;
            if (code is 404 or 410) return ReaDmErrorCode.ErrInvalidUrl;
            if (code == 416) return ReaDmErrorCode.ErrResumeUnsupported;
            if (code is 500 or 502 or 503 or 504) return ReaDmErrorCode.ErrServerUnavailable;
        }
        return ex switch
        {
            DownloadStallTimeoutException => ReaDmErrorCode.ErrStallTimeout,
            PersistenceDiskFullException => ReaDmErrorCode.ErrDiskFull,
            AuthenticationException => ReaDmErrorCode.ErrTlsValidationFailed,
            UnauthorizedAccessException => ReaDmErrorCode.ErrInsufficientPermissions,
            IOException io when IsDiskFull(io) => ReaDmErrorCode.ErrDiskFull,
            SocketException => ReaDmErrorCode.ErrNetworkDisconnected,
            HttpRequestException => ReaDmErrorCode.ErrServerUnavailable,
            _ => ReaDmErrorCode.ErrUnknown
        };
    }

    private static bool IsDiskFull(IOException ex)
        => ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027);
}
