namespace Gannet.Core.Grabber;

/// <summary>Built-in project templates from the Grabber wizard's first step.</summary>
public enum GrabberTemplate
{
    AllFiles,
    Pictures,
    Video,
    Audio,
    Documents,
    WholeSite
}

/// <summary>
/// One saved Site Grabber project. The model is UI-neutral: the wizard edits
/// these fields, the crawler consumes them, and the Shell persists them in
/// settings.json (definitions) and grabber/&lt;id&gt;.json (results).
/// </summary>
public sealed class GrabberProject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string StartUrl { get; set; } = "";
    public string Template { get; set; } = "custom";

    // Step 1: authentication.
    public string LoginUser { get; set; } = "";
    public string LoginPassword { get; set; } = "";
    public string LoginPage { get; set; } = "";
    public bool ManualLogin { get; set; }
    public List<string> LogoutPages { get; set; } = [];

    // Step 2: output.
    public string SaveDirectory { get; set; } = "";
    public string SaveMode { get; set; } = "folder"; // folder | category
    public string SaveCategory { get; set; } = "";
    public bool UseRelativeSubfolders { get; set; }
    public bool ConvertLinksForOffline { get; set; }
    public bool OverwriteExisting { get; set; }
    public bool AddCheckedToMainList { get; set; }

    // Step 3: explored pages.
    public int CurrentSiteLevels { get; set; } = 1;
    public int OtherSiteLevels { get; set; }
    public bool ExploreSubdomains { get; set; }
    public bool DontExploreParents { get; set; }
    public bool IgnorePopupWindows { get; set; } = true;
    public List<string> PageInclude { get; set; } = [];
    public List<string> PageExclude { get; set; } = [];

    // Step 4: downloaded files.
    public List<string> FileInclude { get; set; } = [];
    public List<string> FileExclude { get; set; } = [];
    // Step 4 "Advanced": location filters for the download candidates.
    public List<string> DownloadUrlInclude { get; set; } = [];
    public List<string> DownloadUrlExclude { get; set; } = [];
    public bool SameSiteFilesOnly { get; set; } = true;
    public bool HideDuplicates { get; set; }
    public bool StartAllMatched { get; set; }
    public long MinFileSize { get; set; }
    public long MaxFileSize { get; set; }

    // Politeness and safety limits.
    public bool RespectRobots { get; set; } = true;
    public int MaxPages { get; set; } = 1000;
    public int MaxFiles { get; set; } = 10000;
    public int MaxConcurrentRequests { get; set; } = 4;
    public int RequestDelayMs { get; set; } = 100;

    // Grabber scheduler (consumed by the Shell in M38d).
    public string ScheduleMode { get; set; } = "none"; // none | once | periodic
    public string ScheduleStart { get; set; } = "";
    public string ScheduleStop { get; set; } = "";
    public int SchedulePeriodMinutes { get; set; } = 60;
    // 0 = Sunday through 6 = Saturday, comma separated. Empty = every day.
    public string ScheduleDays { get; set; } = "";
    // Local time of the last scheduled start (yyyy-MM-dd HH:mm:ss). It keeps a
    // one-time project from firing twice and throttles periodic runs across
    // application restarts.
    public string ScheduleLastRun { get; set; } = "";
    public bool ScheduleExploreOnly { get; set; }
    public bool ScheduleDownloadAll { get; set; }
    public bool ScheduleDownloadChecked { get; set; }
    public string AfterAction { get; set; } = "none";
    public string AfterActionFile { get; set; } = "";

    /// <summary>
    /// Applies the documented template presets. Step 2-4 settings remain
    /// editable afterwards; the wizard only uses this for its initial values.
    /// </summary>
    public void ApplyTemplate(GrabberTemplate template)
    {
        Template = template switch
        {
            GrabberTemplate.AllFiles => "all-files",
            GrabberTemplate.Pictures => "pictures",
            GrabberTemplate.Video => "video",
            GrabberTemplate.Audio => "audio",
            GrabberTemplate.Documents => "documents",
            GrabberTemplate.WholeSite => "whole-site",
            _ => "custom"
        };

        FileInclude = template switch
        {
            GrabberTemplate.Pictures =>
            [
                "*.jpg", "*.jpeg", "*.png", "*.gif", "*.bmp", "*.webp",
                "*.svg", "*.ico", "*.tif", "*.tiff", "*.avif"
            ],
            GrabberTemplate.Video =>
            [
                "*.mp4", "*.mkv", "*.avi", "*.mov", "*.wmv", "*.flv",
                "*.webm", "*.m4v", "*.ts", "*.mpg", "*.mpeg", "*.3gp"
            ],
            GrabberTemplate.Audio =>
            [
                "*.mp3", "*.m4a", "*.aac", "*.wav", "*.flac", "*.ogg",
                "*.opus", "*.wma", "*.mid", "*.midi"
            ],
            GrabberTemplate.Documents =>
            [
                "*.pdf", "*.doc", "*.docx", "*.xls", "*.xlsx", "*.ppt",
                "*.pptx", "*.txt", "*.rtf", "*.epub", "*.csv", "*.odt"
            ],
            _ => ["*"]
        };

        ConvertLinksForOffline = template == GrabberTemplate.WholeSite;
        UseRelativeSubfolders = template == GrabberTemplate.WholeSite;
        FileExclude = [];
    }

    public GrabberProject Clone() => new()
    {
        Id = Id,
        Name = Name,
        StartUrl = StartUrl,
        Template = Template,
        LoginUser = LoginUser,
        LoginPassword = LoginPassword,
        LoginPage = LoginPage,
        ManualLogin = ManualLogin,
        LogoutPages = [.. LogoutPages],
        SaveDirectory = SaveDirectory,
        SaveMode = SaveMode,
        SaveCategory = SaveCategory,
        UseRelativeSubfolders = UseRelativeSubfolders,
        ConvertLinksForOffline = ConvertLinksForOffline,
        OverwriteExisting = OverwriteExisting,
        AddCheckedToMainList = AddCheckedToMainList,
        CurrentSiteLevels = CurrentSiteLevels,
        OtherSiteLevels = OtherSiteLevels,
        ExploreSubdomains = ExploreSubdomains,
        DontExploreParents = DontExploreParents,
        IgnorePopupWindows = IgnorePopupWindows,
        PageInclude = [.. PageInclude],
        PageExclude = [.. PageExclude],
        FileInclude = [.. FileInclude],
        FileExclude = [.. FileExclude],
        DownloadUrlInclude = [.. DownloadUrlInclude],
        DownloadUrlExclude = [.. DownloadUrlExclude],
        SameSiteFilesOnly = SameSiteFilesOnly,
        HideDuplicates = HideDuplicates,
        StartAllMatched = StartAllMatched,
        MinFileSize = MinFileSize,
        MaxFileSize = MaxFileSize,
        RespectRobots = RespectRobots,
        MaxPages = MaxPages,
        MaxFiles = MaxFiles,
        MaxConcurrentRequests = MaxConcurrentRequests,
        RequestDelayMs = RequestDelayMs,
        ScheduleMode = ScheduleMode,
        ScheduleStart = ScheduleStart,
        ScheduleStop = ScheduleStop,
        SchedulePeriodMinutes = SchedulePeriodMinutes,
        ScheduleDays = ScheduleDays,
        ScheduleLastRun = ScheduleLastRun,
        ScheduleExploreOnly = ScheduleExploreOnly,
        ScheduleDownloadAll = ScheduleDownloadAll,
        ScheduleDownloadChecked = ScheduleDownloadChecked,
        AfterAction = AfterAction,
        AfterActionFile = AfterActionFile
    };
}

/// <summary>One explored HTML page.</summary>
public sealed class GrabberPage
{
    public string Url { get; set; } = "";
    public string ParentUrl { get; set; } = "";
    public int Depth { get; set; }
    public bool IsExternal { get; set; }
    public string Title { get; set; } = "";
    public int LinkCount { get; set; }
    public string LocalPath { get; set; } = "";
}

/// <summary>One download candidate discovered by the crawler.</summary>
public sealed class GrabberFile
{
    public string Url { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Referrer { get; set; } = "";
    public string Description { get; set; } = "";
    public long? Size { get; set; }
    public string ContentType { get; set; } = "";
    public string LastModified { get; set; } = "";
    public string ETag { get; set; } = "";
    public bool IsPage { get; set; }
    public bool IsDuplicate { get; set; }
    public bool IsChecked { get; set; } = true;
    public string LocalPath { get; set; } = "";
}

/// <summary>A non-fatal crawl problem (HTTP status, timeout, bad response).</summary>
public sealed class GrabberIssue
{
    public string Url { get; set; } = "";
    public string Message { get; set; } = "";
}

public sealed class GrabberCrawlResult
{
    public string StartUrl { get; set; } = "";
    public List<GrabberPage> Pages { get; set; } = [];
    public List<GrabberFile> Files { get; set; } = [];
    public List<GrabberIssue> Issues { get; set; } = [];
    public bool Truncated { get; set; }
    public DateTime CrawledAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Which FTP listing command answered an ftp:// start page ("MLSD" or
    /// "LIST"); empty for an HTTP(S) crawl. Purely informational.
    /// </summary>
    public string ListingMode { get; set; } = "";
}

public sealed record GrabberProgress(int Pages, int Files, string CurrentUrl);
