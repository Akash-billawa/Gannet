namespace Gannet.Core.AppConfiguration;

public static class CanonicalUiTerminology
{
    public const string Download = "Download";
    public const string Pause = "Pause";
    public const string Resume = "Resume";
    public const string RestartFromBeginning = "Restart from Beginning";
    public const string RemoveFromList = "Remove from List";
    public const string DeleteFile = "Delete File";
    public const string RefreshDownloadLink = "Refresh Download Link";
    public const string OpenFolder = "Open Folder";
    public const string RemindMeLater = "Remind Me Later";
    public const string UpdateSignIn = "Update Sign-In";
    public const string ChangeSaveFolder = "Change Save Folder";
    public const string Retry = "Try Again";

    private static readonly string[] Banned =
        { "socket", "ipc", "journal", "worker", "hresult", "mutex", "rpc", "checksum", "nonce" };

    public static IReadOnlyDictionary<string, string> Labels { get; } = new Dictionary<string, string>
    {
        [nameof(Download)] = Download,
        [nameof(Pause)] = Pause,
        [nameof(Resume)] = Resume,
        [nameof(RestartFromBeginning)] = RestartFromBeginning,
        [nameof(RemoveFromList)] = RemoveFromList,
        [nameof(DeleteFile)] = DeleteFile,
        [nameof(RefreshDownloadLink)] = RefreshDownloadLink,
        [nameof(OpenFolder)] = OpenFolder,
        [nameof(RemindMeLater)] = RemindMeLater,
        [nameof(UpdateSignIn)] = UpdateSignIn,
        [nameof(ChangeSaveFolder)] = ChangeSaveFolder,
        [nameof(Retry)] = Retry
    };

    public static bool ContainsBannedInternalJargon(string? text)
        => !string.IsNullOrWhiteSpace(text)
           && Banned.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
}
