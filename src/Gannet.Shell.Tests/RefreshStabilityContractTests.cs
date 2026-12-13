using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Gannet.Shell.Tests;

public class RefreshStabilityContractTests
{
    private static string ShellSourcePath(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static string ExtractSection(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected marker '{startMarker}'.");
        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        Assert.True(end > start, $"Expected end marker '{endMarker}' after '{startMarker}'.");
        return source[start..end];
    }

    [Fact]
    public void BeginProbe_CatchesOperationCanceledExceptionExplicitly()
    {
        var cs = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs"));
        var beginProbe = ExtractSection(cs, "private async void BeginProbe()", "private void FinishProbeAfterResolution(int tick)");

        Assert.Contains("catch (OperationCanceledException)", beginProbe, StringComparison.Ordinal);
        Assert.DoesNotContain("when (ex is not OperationCanceledException)", beginProbe, StringComparison.Ordinal);
        Assert.Contains("if (tick != _probeTick) return;", beginProbe, StringComparison.Ordinal);
        Assert.Contains("SetResolutionError(\"Resolution failed\", ex.Message);", beginProbe, StringComparison.Ordinal);
    }

    [Fact]
    public void BeginProbe_UsesPerProbeLinkedCancellationTokenSource_AndCancelsPrevious()
    {
        var cs = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs"));

        Assert.Contains("private CancellationTokenSource? _activeProbeCts;", cs, StringComparison.Ordinal);

        var cancelHelper = ExtractSection(cs, "private void CancelActiveProbe()", "private async void BeginProbe()");
        Assert.Contains("_activeProbeCts?.Cancel()", cancelHelper, StringComparison.Ordinal);
        Assert.Contains("_activeProbeCts?.Dispose()", cancelHelper, StringComparison.Ordinal);

        var beginProbe = ExtractSection(cs, "private async void BeginProbe()", "private void FinishProbeAfterResolution(int tick)");
        var cancelIdx = beginProbe.IndexOf("CancelActiveProbe();", StringComparison.Ordinal);
        var linkedIdx = beginProbe.IndexOf("CancellationTokenSource.CreateLinkedTokenSource(_probeCts.Token)", StringComparison.Ordinal);
        Assert.True(cancelIdx >= 0, "Expected CancelActiveProbe() in BeginProbe.");
        Assert.True(linkedIdx > cancelIdx, "Expected linked CTS creation after CancelActiveProbe().");

        Assert.Contains("_activeProbeCts = probeCts;", beginProbe, StringComparison.Ordinal);
        Assert.Contains("SegmentedDownloader.ProbeAsync(ProbeClient(), probeUri, probeCredentials, token)", beginProbe, StringComparison.Ordinal);
        Assert.Contains("DownloadResolver.ResolveAsync(ProbeClient(), probeUri, token)", beginProbe, StringComparison.Ordinal);
        Assert.Contains("token.ThrowIfCancellationRequested();", beginProbe, StringComparison.Ordinal);
        Assert.DoesNotContain("SegmentedDownloader.ProbeAsync(ProbeClient(), probeUri, probeCredentials, _probeCts.Token)", beginProbe, StringComparison.Ordinal);
        Assert.DoesNotContain("DownloadResolver.ResolveAsync(ProbeClient(), probeUri, _probeCts.Token)", beginProbe, StringComparison.Ordinal);
    }

    [Fact]
    public void ProbeClient_CachesAndReusesClientByEffectiveInputs_InsteadOfAppendingToList()
    {
        var cs = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs"));

        Assert.DoesNotContain("_probeClients", cs, StringComparison.Ordinal);
        Assert.Contains("private HttpClient? _cachedProbeClient;", cs, StringComparison.Ordinal);
        Assert.Contains("private ProbeClientKey? _cachedProbeClientKey;", cs, StringComparison.Ordinal);

        var probeClient = ExtractSection(cs, "private HttpClient ProbeClient()", "internal void PrimeSaveDir(");
        Assert.Contains("new ProbeClientKey(", probeClient, StringComparison.Ordinal);
        Assert.Contains("_cachedProbeClient is not null && Equals(_cachedProbeClientKey, key)", probeClient, StringComparison.Ordinal);
        Assert.Contains("return _cachedProbeClient;", probeClient, StringComparison.Ordinal);
        Assert.Contains("_cachedProbeClient?.Dispose();", probeClient, StringComparison.Ordinal);
        Assert.Contains("DownloadManager.BuildClient(", probeClient, StringComparison.Ordinal);

        var closedBlock = ExtractSection(cs, "Closed += (_, _) =>", "if (smokeSaveLogin is { } savelogin)");
        Assert.Contains("_cachedProbeClient?.Dispose();", closedBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void OnRefreshUrl_HasTimeBasedReentrancyGuard_AndCancelsActiveProbe()
    {
        var cs = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs"));

        var windowMatch = Regex.Match(cs, @"RefreshGuardWindow\s*=\s*TimeSpan\.FromMilliseconds\((\d+)\)");
        Assert.True(windowMatch.Success, "Expected RefreshGuardWindow defined via TimeSpan.FromMilliseconds.");
        var guardMs = int.Parse(windowMatch.Groups[1].Value);
        Assert.InRange(guardMs, 1, 200);

        var onRefresh = ExtractSection(cs, "private void OnRefreshUrl(object sender, RoutedEventArgs e)", "private static string? TorrentDescriptorFileNameWithSuffix");
        var guardIdx = onRefresh.IndexOf("if (now - _lastRefreshAt < RefreshGuardWindow) return;", StringComparison.Ordinal);
        var cancelIdx = onRefresh.IndexOf("CancelActiveProbe();", StringComparison.Ordinal);
        var clearIdx = onRefresh.IndexOf("_probeTarget = null;", StringComparison.Ordinal);
        var deriveIdx = onRefresh.IndexOf("if (TryDeriveFromUrl(url))", StringComparison.Ordinal);
        var probeIdx = onRefresh.IndexOf("BeginProbe();", StringComparison.Ordinal);

        Assert.True(guardIdx >= 0, "Expected re-entrancy time guard in OnRefreshUrl.");
        Assert.True(cancelIdx > guardIdx, "Expected CancelActiveProbe() after re-entrancy guard.");
        Assert.True(clearIdx > cancelIdx, "Expected _probeTarget = null after CancelActiveProbe().");
        Assert.True(deriveIdx > clearIdx, "Expected TryDeriveFromUrl(url) after clearing _probeTarget.");
        Assert.True(probeIdx > deriveIdx, "Expected BeginProbe() inside TryDeriveFromUrl(url) branch.");
    }

    [Fact]
    public void RefreshUi_GuardsPropertyChangedNotificationsAgainstUnchangedValues()
    {
        var cs = File.ReadAllText(ShellSourcePath("DownloadModels.cs"));
        var refreshUi = ExtractSection(cs, "public void RefreshUi()", "internal void SetTerminated(");

        var wasSpeedIdx = refreshUi.IndexOf("var wasSpeed = SpeedText;", StringComparison.Ordinal);
        var speedGuardIdx = refreshUi.IndexOf("!string.Equals(wasSpeed, SpeedText", StringComparison.Ordinal);
        var speedNotifyIdx = refreshUi.IndexOf("OnPropertyChanged(nameof(SpeedText))", StringComparison.Ordinal);
        Assert.True(wasSpeedIdx >= 0, "Expected SpeedText snapshot before ComputeSpeed.");
        Assert.True(speedGuardIdx > wasSpeedIdx, "Expected SpeedText comparison before notification.");
        Assert.True(speedNotifyIdx > speedGuardIdx, "Expected OnPropertyChanged(nameof(SpeedText)) inside guard.");

        var wasLeftIdx = refreshUi.IndexOf("var wasLeft = TimeLeftText;", StringComparison.Ordinal);
        var leftGuardIdx = refreshUi.IndexOf("!string.Equals(wasLeft, TimeLeftText", StringComparison.Ordinal);
        var leftNotifyIdx = refreshUi.IndexOf("OnPropertyChanged(nameof(TimeLeftText))", StringComparison.Ordinal);
        Assert.True(wasLeftIdx >= 0 && leftGuardIdx > wasLeftIdx && leftNotifyIdx > leftGuardIdx);

        Assert.Contains("Raise(ref _lastPercentText, PercentText, nameof(PercentText));", refreshUi, StringComparison.Ordinal);
        Assert.Contains("Raise(ref _lastSizeText, SizeText, nameof(SizeText));", refreshUi, StringComparison.Ordinal);
        Assert.Contains("Raise(ref _lastStatusText, StatusText, nameof(StatusText));", refreshUi, StringComparison.Ordinal);
        Assert.DoesNotContain("OnPropertyChanged(nameof(PercentText))", refreshUi, StringComparison.Ordinal);
        Assert.DoesNotContain("OnPropertyChanged(nameof(SizeText))", refreshUi, StringComparison.Ordinal);
        Assert.DoesNotContain("OnPropertyChanged(nameof(StatusText))", refreshUi, StringComparison.Ordinal);

        var raiseHelper = ExtractSection(cs, "private void Raise<T>(", "private void OnPropertyChanged(");
        var eqIdx = raiseHelper.IndexOf("EqualityComparer<T>.Default.Equals(field, value)", StringComparison.Ordinal);
        var raiseNotifyIdx = raiseHelper.IndexOf("OnPropertyChanged(name);", StringComparison.Ordinal);
        Assert.True(eqIdx >= 0 && raiseNotifyIdx > eqIdx, "Expected Raise<T> to guard OnPropertyChanged with equality check.");
    }

    [Fact]
    public void OnRefreshTick_GuardsChromeUpdatesAndReusesSoundScratchSets()
    {
        var cs = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
        var onRefreshTick = ExtractSection(cs, "private void OnRefreshTick(object? sender, EventArgs e)", "private void ObserveRunSoundTransitions()");

        Assert.Contains("var safetyRepaint = ++_refreshUiTickCounter >= 8;", onRefreshTick, StringComparison.Ordinal);
        Assert.Contains("if (row.State is DownloadState.Running or DownloadState.Seeding || safetyRepaint)", onRefreshTick, StringComparison.Ordinal);

        var guardIdx = onRefreshTick.IndexOf("if (rowCount != _lastRefreshRowCount || completionShift || filterOrNavChanged || safetyRepaint)", StringComparison.Ordinal);
        var buttonsIdx = onRefreshTick.IndexOf("UpdateButtons();", StringComparison.Ordinal);
        var viewStateIdx = onRefreshTick.IndexOf("UpdateViewState();", StringComparison.Ordinal);
        Assert.True(guardIdx >= 0, "Expected dirty/counter guard before chrome updates in OnRefreshTick.");
        Assert.True(buttonsIdx > guardIdx, "Expected UpdateButtons() inside dirty/counter guard.");
        Assert.True(viewStateIdx > buttonsIdx, "Expected UpdateViewState() inside dirty/counter guard.");

        var observeSounds = ExtractSection(cs, "private void ObserveRunSoundTransitions()", "private void OnOfflineRewriteTick(");
        Assert.Contains("_soundLiveScratch", observeSounds, StringComparison.Ordinal);
        Assert.DoesNotContain("new HashSet<DownloadRow>()", observeSounds, StringComparison.Ordinal);

        var updateViewState = ExtractSection(cs, "private void UpdateViewState()", "if (EmptyState is null");
        Assert.Contains("viewCollection.Count", updateViewState, StringComparison.Ordinal);
        Assert.Contains("_cachedVisibleCount = visible;", updateViewState, StringComparison.Ordinal);
    }

    [Fact]
    public void DownloadProgressDialog_RefreshCachesSnapshotSignatureBeforeRebuildingCanvasAndChips()
    {
        var cs = File.ReadAllText(ShellSourcePath("DownloadProgressDialog.xaml.cs"));
        var refresh = ExtractSection(cs, "internal void Refresh()", "private Brush ResolveProgressBrush()");

        Assert.Contains("var signature = ComputeSnapshotSignature(snapshots);", refresh, StringComparison.Ordinal);
        Assert.Contains("DrawSegments(snapshots, signature);", refresh, StringComparison.Ordinal);
        Assert.Contains("UpdateChips(snapshots, signature);", refresh, StringComparison.Ordinal);

        var drawSegments = ExtractSection(cs, "private void DrawSegments(IReadOnlyList<ConnectionSnapshot> snapshots, SnapshotSignature signature)", "private void AnimateAggregateFill(");
        var segGuardIdx = drawSegments.IndexOf("if (_lastSegmentSignature == signature", StringComparison.Ordinal);
        var segClearIdx = drawSegments.LastIndexOf("SegmentCanvas.Children.Clear();", StringComparison.Ordinal);
        Assert.True(segGuardIdx >= 0, "Expected snapshot signature guard in DrawSegments.");
        Assert.True(segClearIdx > segGuardIdx, "Expected signature guard before clearing SegmentCanvas on segmented path.");

        var updateChips = ExtractSection(cs, "private void UpdateChips(IReadOnlyList<ConnectionSnapshot> snapshots, SnapshotSignature signature)", "private void AddBar(");
        var chipGuardIdx = updateChips.IndexOf("if (_lastChipSignature == signature)", StringComparison.Ordinal);
        var itemsSourceIdx = updateChips.IndexOf("ConnectionStates.ItemsSource =", StringComparison.Ordinal);
        Assert.True(chipGuardIdx >= 0, "Expected snapshot signature guard in UpdateChips.");
        Assert.True(itemsSourceIdx > chipGuardIdx, "Expected signature guard before replacing ConnectionStates.ItemsSource.");
    }

    [Fact]
    public void CrashReportingHost_BreadcrumbThrottlesSessionStoreMirror()
    {
        var cs = File.ReadAllText(ShellSourcePath(Path.Combine("Services", "CrashReportingHost.cs")));
        Assert.Contains("StoreBreadcrumbIntervalMs", cs, StringComparison.Ordinal);
        Assert.Contains("_lastStoreBreadcrumbTick64", cs, StringComparison.Ordinal);

        var breadcrumb = ExtractSection(cs, "public void Breadcrumb(string category, string message)", "public static void LogBreadcrumb(");
        var journalIdx = breadcrumb.IndexOf("_journal.Add(category, message);", StringComparison.Ordinal);
        var intervalIdx = breadcrumb.IndexOf("StoreBreadcrumbIntervalMs", StringComparison.Ordinal);
        var casIdx = breadcrumb.IndexOf("Interlocked.CompareExchange(ref _lastStoreBreadcrumbTick64", StringComparison.Ordinal);
        var storeIdx = breadcrumb.IndexOf("_sessionStore.MarkBreadcrumb(", StringComparison.Ordinal);

        Assert.True(journalIdx >= 0, "Expected immediate journal append in Breadcrumb.");
        Assert.True(intervalIdx > journalIdx, "Expected StoreBreadcrumbIntervalMs throttle check after journal append.");
        Assert.True(casIdx > intervalIdx, "Expected Interlocked.CompareExchange guard on _lastStoreBreadcrumbTick64.");
        Assert.True(storeIdx > casIdx, "Expected _sessionStore.MarkBreadcrumb inside throttle guard.");
    }
}
