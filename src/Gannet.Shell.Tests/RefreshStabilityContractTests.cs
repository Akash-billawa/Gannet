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
}
