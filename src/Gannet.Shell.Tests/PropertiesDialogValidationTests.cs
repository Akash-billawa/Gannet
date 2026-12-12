using System.Globalization;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Shell.Tests;

public class PropertiesDialogValidationTests
{
    [Fact]
    public void ValidateRename_ValidKeepExtension_ReturnsNone()
    {
        var result = PropertiesDialog.ValidateRename("renamed-report.PDF", "report.pdf", _ => false);
        Assert.Equal(PropertiesDialog.RenameError.None, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateRename_EmptyOrWhitespace_ReturnsEmpty(string? newName)
    {
        var result = PropertiesDialog.ValidateRename(newName, "report.pdf", _ => false);
        Assert.Equal(PropertiesDialog.RenameError.Empty, result);
    }

    [Theory]
    [InlineData("bad/name.pdf")]
    [InlineData("bad\\name.pdf")]
    [InlineData("bad:name.pdf")]
    [InlineData("bad*name.pdf")]
    public void ValidateRename_InvalidCharsOrSeparators_ReturnsInvalidChars(string newName)
    {
        var result = PropertiesDialog.ValidateRename(newName, "report.pdf", _ => false);
        Assert.Equal(PropertiesDialog.RenameError.InvalidChars, result);
    }

    [Fact]
    public void ValidateRename_TrailingDot_ReturnsTrailingDotOrSpace()
    {
        var result = PropertiesDialog.ValidateRename("report.", "report", _ => false);
        Assert.Equal(PropertiesDialog.RenameError.TrailingDotOrSpace, result);
    }

    [Theory]
    [InlineData("CON.txt")]
    [InlineData("con.txt")]
    [InlineData("lpt1.txt")]
    [InlineData("AUX.txt")]
    public void ValidateRename_ReservedWindowsName_ReturnsReservedName(string newName)
    {
        var result = PropertiesDialog.ValidateRename(newName, "notes.txt", _ => false);
        Assert.Equal(PropertiesDialog.RenameError.ReservedName, result);
    }

    [Theory]
    [InlineData("report.exe", "report.pdf")]
    [InlineData("report", "report.pdf")]
    [InlineData("readme.txt", "readme")]
    public void ValidateRename_ExtensionChangedOrRemoved_ReturnsExtensionChanged(string newName, string currentName)
    {
        var result = PropertiesDialog.ValidateRename(newName, currentName, _ => false);
        Assert.Equal(PropertiesDialog.RenameError.ExtensionChanged, result);
    }

    [Fact]
    public void ValidateRename_ConflictInDirectory_ReturnsConflict()
    {
        var result = PropertiesDialog.ValidateRename("other.pdf", "report.pdf", _ => true);
        Assert.Equal(PropertiesDialog.RenameError.Conflict, result);
    }

    [Fact]
    public void ValidateRename_SameNameCaseInsensitive_EvenIfExists_ReturnsNone()
    {
        var result = PropertiesDialog.ValidateRename("REPORT.pdf", "report.pdf", _ => true);
        Assert.Equal(PropertiesDialog.RenameError.None, result);
    }

    [Theory]
    [InlineData("blob:https://example.com/1234", true)]
    [InlineData("BLOB:https://example.com/1234", true)]
    [InlineData("data:text/plain;base64,SGVsbG8=", true)]
    [InlineData("file:///C:/temp/archive.zip", true)]
    [InlineData("https://example.com/archive.zip", false)]
    [InlineData("http://example.com/archive.zip", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("not a valid url", false)]
    public void IsNonRedownloadableSource_MatchesExpectedSchemes(string? url, bool expected)
    {
        Assert.Equal(expected, PropertiesDialog.IsNonRedownloadableSource(url));
    }

    [Fact]
    public void IsMissingFile_MatchesCompletedAndExistenceRules()
    {
        Assert.True(PropertiesDialog.IsMissingFile("C:\\dl\\file.zip", DownloadState.Completed, _ => false));
        Assert.False(PropertiesDialog.IsMissingFile("C:\\dl\\file.zip", DownloadState.Completed, _ => true));
        Assert.False(PropertiesDialog.IsMissingFile("C:\\dl\\file.zip", DownloadState.Running, _ => false));
        Assert.False(PropertiesDialog.IsMissingFile("", DownloadState.Completed, _ => false));
        Assert.False(PropertiesDialog.IsMissingFile(null, DownloadState.Completed, _ => false));
    }

    [Theory]
    [InlineData(DownloadState.Error, "HTTP 401 Unauthorized", true)]
    [InlineData(DownloadState.Error, "Server returned 403 Forbidden", true)]
    [InlineData(DownloadState.Error, "407 Proxy Authentication Required", true)]
    [InlineData(DownloadState.Error, "Sign-in required for this resource", true)]
    [InlineData(DownloadState.Error, "Connection timed out after 30s", false)]
    [InlineData(DownloadState.Paused, "HTTP 401 Unauthorized", false)]
    public void IsLoginNeeded_MatchesStateAndAuthError(DownloadState state, string? errorText, bool expected)
    {
        Assert.Equal(expected, PropertiesDialog.IsLoginNeeded(state, errorText));
    }

    [Theory]
    [InlineData(DownloadState.Completed, false, false, false, "OpenFile")]
    [InlineData(DownloadState.Completed, false, true, false, "Locate")]
    [InlineData(DownloadState.Completed, true, false, false, "OpenFile")]
    [InlineData(DownloadState.Completed, true, true, false, "Locate")]
    [InlineData(DownloadState.Running, false, false, false, "Pause")]
    [InlineData(DownloadState.Probing, false, false, false, "Pause")]
    [InlineData(DownloadState.Paused, false, false, false, "Resume")]
    [InlineData(DownloadState.Cancelled, false, false, false, "Resume")]
    [InlineData(DownloadState.Queued, false, false, false, "StartNow")]
    [InlineData(DownloadState.Error, false, false, false, "Retry")]
    [InlineData(DownloadState.Error, false, false, true, "SignIn")]
    [InlineData(DownloadState.Stalled, false, false, false, "Retry")]
    [InlineData(DownloadState.Seeding, true, false, false, "None")]
    [InlineData(DownloadState.Seeding, false, false, false, "None")]
    public void PrimaryActionFor_MapsEveryStateCorrectly(
        DownloadState state,
        bool isTorrent,
        bool isMissing,
        bool isLoginNeeded,
        string expectedAction)
    {
        var expected = Enum.Parse<PropertiesDialog.PrimaryAction>(expectedAction);
        Assert.Equal(expected, PropertiesDialog.PrimaryActionFor(state, isTorrent, isMissing, isLoginNeeded));
    }

    [Fact]
    public void IsDirty_DetectsChangesAcrossAllFieldsAndIgnoresUrlCaseOnly()
    {
        var baseline = new PropertiesDialog.PropertiesSnapshot(
            FileName: "file.zip",
            Category: "Compressed",
            Notes: "build artifact",
            Url: "https://example.com/file.zip",
            AuthUser: "alice",
            AuthPass: "secret");

        Assert.False(PropertiesDialog.IsDirty(baseline, baseline with { }));
        Assert.False(PropertiesDialog.IsDirty(baseline, baseline with { Url = "HTTPS://EXAMPLE.COM/FILE.ZIP" }));
        Assert.True(PropertiesDialog.IsDirty(baseline, baseline with { FileName = "other.zip" }));
        Assert.True(PropertiesDialog.IsDirty(baseline, baseline with { Category = "General" }));
        Assert.True(PropertiesDialog.IsDirty(baseline, baseline with { Notes = "edited" }));
        Assert.True(PropertiesDialog.IsDirty(baseline, baseline with { Url = "https://cdn.example.com/file.zip" }));
        Assert.True(PropertiesDialog.IsDirty(baseline, baseline with { AuthUser = "bob" }));
        Assert.True(PropertiesDialog.IsDirty(baseline, baseline with { AuthPass = "hunter2" }));
    }

    [Theory]
    [InlineData("https://cdn.example.com/files/app.zip?token=123", "cdn.example.com")]
    [InlineData("blob:https://example.com/abcd", null)]
    [InlineData("data:text/plain,hello", null)]
    [InlineData("file:///C:/test.zip", null)]
    [InlineData("not-a-url", null)]
    [InlineData(null, null)]
    public void SourceDomainFor_ReturnsHostOrNull(string? url, string? expected)
    {
        Assert.Equal(expected, PropertiesDialog.SourceDomainFor(url));
    }

    [Theory]
    [InlineData(0, "0 connections")]
    [InlineData(1, "1 connection")]
    [InlineData(2, "2 connections")]
    [InlineData(8, "8 connections")]
    public void FormatConnectionsCount_UsesSingularForOneAndPluralOtherwise(long count, string expected)
    {
        Assert.Equal(expected, PropertiesDialog.FormatConnectionsCount(count));
    }

    [Theory]
    [InlineData(DownloadState.Completed, true, false, "FileMissing")]
    [InlineData(DownloadState.Completed, true, true, "FileMissing")]
    [InlineData(DownloadState.Error, false, true, "SigninRequired")]
    [InlineData(DownloadState.Completed, false, false, "Completed")]
    [InlineData(DownloadState.Error, false, false, "Failed")]
    [InlineData(DownloadState.Running, false, false, "Downloading")]
    [InlineData(DownloadState.Probing, false, false, "Downloading")]
    [InlineData(DownloadState.Paused, false, false, "Paused")]
    [InlineData(DownloadState.Queued, false, false, "Queued")]
    [InlineData(DownloadState.Seeding, false, false, "Seeding")]
    [InlineData(DownloadState.Stalled, false, false, "Stalled")]
    [InlineData(DownloadState.Cancelled, false, false, "Cancelled")]
    public void DisplayStatusFor_MapsPrecedenceAndEveryState(
        DownloadState state,
        bool isMissing,
        bool isLoginNeeded,
        string expectedStatus)
    {
        var expected = Enum.Parse<PropertiesDialog.DisplayStatus>(expectedStatus);
        Assert.Equal(expected, PropertiesDialog.DisplayStatusFor(state, isMissing, isLoginNeeded));
    }

    [Theory]
    [InlineData(1024, 0, "1.0 KB", "1.0 KB")]
    [InlineData(0, 512, "512 B", "512 B")]
    [InlineData(0, 0, "0 B", null)]
    [InlineData(0, 0, null, null)]
    [InlineData(1024, 512, "", null)]
    [InlineData(1024, 512, "   ", null)]
    public void HeaderSizePart_ReturnsSizeTextOnlyWhenNonZeroAndNonEmpty(
        long total,
        long downloaded,
        string? sizeText,
        string? expected)
    {
        Assert.Equal(expected, PropertiesDialog.HeaderSizePart(total, downloaded, sizeText));
    }

    [Theory]
    [InlineData("HTTP 401 Unauthorized", DownloadState.Error, true, "NeedsPassword")]
    [InlineData("HTTP 403 Forbidden", DownloadState.Error, true, "NeedsPassword")]
    [InlineData("HTTP 403 Forbidden", DownloadState.Error, false, "Refused403")]
    [InlineData("Transfer STALLED waiting for server", DownloadState.Error, false, "Stalled")]
    [InlineData("Server sent no data for 30s", DownloadState.Error, false, "Stalled")]
    [InlineData("HTTP 404", DownloadState.Error, false, "NotFound404")]
    [InlineData("Resource Not Found", DownloadState.Error, false, "NotFound404")]
    [InlineData("Connection refused by remote host", DownloadState.Error, false, "CantReach")]
    [InlineData("Unexpected protocol failure", DownloadState.Error, false, "Generic")]
    [InlineData(null, DownloadState.Error, false, "Generic")]
    public void ClassifyError_FollowsPrecedenceAndMapsFriendlyKind(
        string? errorText,
        DownloadState state,
        bool isLoginNeeded,
        string expectedKind)
    {
        var expected = Enum.Parse<PropertiesDialog.FriendlyErrorKind>(expectedKind);
        Assert.Equal(expected, PropertiesDialog.ClassifyError(errorText, state, isLoginNeeded));
    }

    [Fact]
    public void FormatTimestampShortAndFull_UseUnifiedDayMonthAndYearFormats()
    {
        var enUs = CultureInfo.GetCultureInfo("en-US");
        var local = new DateTime(2026, 12, 12, 0, 16, 0, DateTimeKind.Local);

        Assert.Equal("12 Dec, 00:16", PropertiesDialog.FormatTimestampShort(local, enUs));
        Assert.Equal("12 Dec 2026, 00:16", PropertiesDialog.FormatTimestampFull(local, enUs));
    }

    [Fact]
    public void ElidePathSegments_FitsUnchanged_ReturnsOriginalPath()
    {
        const string path = @"C:\Users\Alice\Downloads\archive.zip";
        var result = PropertiesDialog.ElidePathSegments(path, 100, s => s.Length);
        Assert.Equal(path, result);
    }

    [Fact]
    public void ElidePathSegments_LongWindowsPath_PreservesRootFilenameAndIntactSegments()
    {
        const string path = @"C:\Users\Alice\Documents\Projects\Gannet\Releases\2026\GannetSetup.exe";
        var origSegments = path.Split('\\');
        const double availWidth = 42;

        var result = PropertiesDialog.ElidePathSegments(path, availWidth, s => s.Length);
        var resultSegments = result.Split('\\');

        Assert.Equal("C:", resultSegments[0]);
        Assert.Equal("GannetSetup.exe", resultSegments[^1]);
        Assert.Contains("…", resultSegments);
        Assert.All(resultSegments, seg => Assert.True(seg == "…" || origSegments.Contains(seg, StringComparer.Ordinal)));
        Assert.True(result.Length <= availWidth);
    }

    [Fact]
    public void ElidePathSegments_TinyAvailZero_ReturnsRootEllipsisFilename()
    {
        const string path = @"C:\Users\Alice\Downloads\GannetSetup.exe";
        var result = PropertiesDialog.ElidePathSegments(path, 0, s => s.Length);
        Assert.Equal(@"C:\…\GannetSetup.exe", result);
    }

    [Fact]
    public void ElidePathSegments_SingleSegment_FitsUnchangedAndOverlongCharElides()
    {
        const string filename = "VeryLongDownloadFileName.tar.gz";
        Assert.Equal(filename, PropertiesDialog.ElidePathSegments(filename, 50, s => s.Length));

        var elided = PropertiesDialog.ElidePathSegments(filename, 14, s => s.Length);
        Assert.Contains("…", elided);
        Assert.True(elided.Length <= 14);
        Assert.NotEqual(filename, elided);
    }

    [Fact]
    public void ElidePathSegments_UncAndLeadingBackslashAndBlank_HandledCorrectly()
    {
        Assert.Equal("", PropertiesDialog.ElidePathSegments(null, 30, s => s.Length));
        Assert.Equal("", PropertiesDialog.ElidePathSegments("   ", 30, s => s.Length));

        const string unc = @"\\fileserver\downloads\team\2026\december\release.zip";
        var uncResult = PropertiesDialog.ElidePathSegments(unc, 38, s => s.Length);
        Assert.StartsWith(@"\\fileserver\downloads\…", uncResult);
        Assert.EndsWith(@"\release.zip", uncResult);
        Assert.True(uncResult.Length <= 38);

        const string leadingSlash = @"\workspace\builds\windows\x64\installer.msi";
        var leadingResult = PropertiesDialog.ElidePathSegments(leadingSlash, 32, s => s.Length);
        Assert.StartsWith(@"\workspace\", leadingResult);
        Assert.EndsWith(@"\installer.msi", leadingResult);
        Assert.Contains(@"\…\", leadingResult);
        Assert.True(leadingResult.Length <= 32);
    }

    [Theory]
    [InlineData(1040, 1024)]
    [InlineData(480, 464)]
    [InlineData(200, 280)]
    public void ComputeMaxHeight_SubtractsTaskbarMarginWithFloor(double workHeight, double expected)
    {
        Assert.Equal(expected, PropertiesDialog.ComputeMaxHeight(workHeight));
    }

    [Theory]
    [InlineData(false, false, "CloseOnly")]
    [InlineData(true, false, "CancelSave")]
    [InlineData(false, true, "CloseOnly")]
    [InlineData(true, true, "CloseOnly")]
    public void FooterModeFor_RespectsLoginAndDirtyPrecedence(bool dirty, bool isLoginNeeded, string expectedMode)
    {
        var expected = Enum.Parse<PropertiesDialog.FooterMode>(expectedMode);
        Assert.Equal(expected, PropertiesDialog.FooterModeFor(dirty, isLoginNeeded));
    }

    [Fact]
    public void LocationDisplayPath_ShowsFullPathWhenCompletedSeedingOrOnDiskElseDirectory()
    {
        const string fullPath = @"C:\Users\Alice\Downloads\setup.exe";
        Assert.Equal(fullPath, PropertiesDialog.LocationDisplayPath(fullPath, DownloadState.Completed, _ => false));
        Assert.Equal(fullPath, PropertiesDialog.LocationDisplayPath(fullPath, DownloadState.Seeding, _ => false));
        Assert.Equal(fullPath, PropertiesDialog.LocationDisplayPath(fullPath, DownloadState.Running, _ => true));
        Assert.Equal(@"C:\Users\Alice\Downloads", PropertiesDialog.LocationDisplayPath(fullPath, DownloadState.Running, _ => false));
        Assert.Equal(@"C:\Users\Alice\Downloads", PropertiesDialog.LocationDisplayPath(fullPath, DownloadState.Paused, _ => false));
        Assert.Equal("setup.exe", PropertiesDialog.LocationDisplayPath("setup.exe", DownloadState.Error, _ => false));
    }
}
