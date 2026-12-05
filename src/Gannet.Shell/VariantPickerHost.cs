using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.VariantPicker;

namespace Gannet.Shell;

// TASK 0.91 (F13 / B10 / GOV-83-03 / G14): the SHIPPED app composition root for
// the interactive variant picker. UI integration ONLY — no C1 contributor, no
// Gate call, no engine write, no pipeline mutation, no polling loop. The picker
// is invoked from the File Info dialog before AddDownloadAsync (AD-91-05);
// selection is persisted through the existing DownloadRow.Dash*Id fields.
public sealed class VariantPickerHost : IDisposable
{
    private readonly PickerStore _store;
    private readonly PickerService _service;
    private bool _disposed;

    // Static UI-side request edge (the File Info flow invokes this before the
    // row is added). The shipped hook writes the selection into the row.
    public static Action<string, PickerRequest>? VariantSelectionRequested;

    // HLS subtitle sidecar edge: a selected EXT-X-MEDIA subtitle URI is an
    // on-demand playlist, so MainWindow adds it through the existing text-track
    // row path. DASH text ids are representation ids and never reach this edge.
    public static Action<string, string>? SubtitleSidecarRequested;

    public VariantPickerHost(string profileRoot, TorrentJournal journal)
    {
        _store = new PickerStore(Path.Combine(profileRoot, "variant-picker.json"), journal);
        _service = new PickerService(_store.Load(), () => DateTimeOffset.UtcNow, journal);
        _service.SelectionPublished += OnSelectionPublished;
        VariantSelectionRequested += OnVariantSelectionRequested;
    }

    public PickerService Service => _service;
    public PickerConfig Config => _service.Config;

    // AD-91-05: called from File Info before AddDownloadAsync; eager start is
    // suppressed until the selection/default is recorded.
    public PickerRequest? OnDownloadStart(string downloadId, VariantEnumeration enumeration)
        => _service.OnDownloadStart(downloadId, enumeration, DateTimeOffset.UtcNow);

    public VariantSelection RecordSelection(
        string downloadId, string? audioId, string? textId, string source, string? videoId = null)
        => _service.RecordSelection(downloadId, audioId, textId, source, DateTimeOffset.UtcNow, videoId);

    // READ-ONLY manifest enumeration for the picker UI: one bounded GET, parsed
    // by the SHIPPED DASH/HLS parsers. No polling loop, no pipeline mutation.
    public async Task<VariantEnumeration> EnumerateAsync(string url, CancellationToken ct = default)
    {
        var kind = url.Contains(".mpd", StringComparison.OrdinalIgnoreCase)
            ? StreamKind.Dash
            : StreamKind.Hls;
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return new VariantEnumeration(kind, Array.Empty<VariantTrack>(),
                    Array.Empty<VariantTrack>(), false, "invalid-url");
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var baseUri = response.RequestMessage?.RequestUri ?? uri;
            if (kind == StreamKind.Dash)
                return VariantMetadataHelper.EnumerateDash(DashManifestParser.Parse(text, baseUri));
            return VariantMetadataHelper.EnumerateHls(text, baseUri);
        }
        catch (Exception ex)
        {
            return new VariantEnumeration(kind, Array.Empty<VariantTrack>(),
                Array.Empty<VariantTrack>(), false, ex.GetType().Name);
        }
    }

    public VariantSelection RecordNoInteraction(string downloadId)
    {
        var selection = _service.RecordNoInteraction(downloadId, DateTimeOffset.UtcNow);
        DownloadManager.ReleaseVariantHold(downloadId); // AD-91-05: default applies, release hold
        return selection;
    }

    private void OnVariantSelectionRequested(string downloadId, PickerRequest request)
    {
        // The request only shows the picker; no row field is touched until the
        // user records a selection (or default). No engine/pipeline write.
        if (_disposed || request is null) return;
    }

    private void OnSelectionPublished(object? sender, VariantSelection selection)
    {
        if (_disposed) return;
        // Shipped hook persists selection into DashAudioId / DashTextId on the
        // existing DownloadRow (AD-91-06) — no pipeline mutation.
        DownloadManager.ApplyVariantSelection(selection.DownloadId, selection);
        if (selection.TextId is { Length: > 0 } textId
            && Uri.TryCreate(textId, UriKind.Absolute, out var subtitleUri)
            && subtitleUri.Scheme is "http" or "https")
        {
            SubtitleSidecarRequested?.Invoke(selection.DownloadId, textId);
        }
        DownloadManager.ReleaseVariantHold(selection.DownloadId); // AD-91-05: release after selection
    }

    public void ApplyConfigNow(PickerConfig config)
    {
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        VariantSelectionRequested -= OnVariantSelectionRequested;
        _service.SelectionPublished -= OnSelectionPublished;
        _service.Dispose();
    }
}
