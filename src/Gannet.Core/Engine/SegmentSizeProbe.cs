using System.Net;
using System.Net.Http.Headers;

namespace Gannet.Core.Engine;

/// <summary>
/// Measures the real byte size of segmented media tracks.
/// <para>
/// DASH/HLS metadata usually advertises peak bandwidth, which can overstate a VBR
/// stream by two or three times. Summing segment headers gives the size that will
/// actually be written, so the progress total matches the finished file.
/// </para>
/// <para>
/// Small tracks are enumerated exactly. Very large tracks are estimated from a
/// stratified sample. HEAD is preferred; when a CDN rejects HEAD (some token-protected
/// edges answer 403), a one-byte range GET is used to read the total from Content-Range.
/// </para>
/// </summary>
internal static class SegmentSizeProbe
{
    private const int ExactThreshold = 800;
    private const int SampleCount = 24;
    private const int MaxParallel = 8;
    private static readonly TimeSpan ExactBudget = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(6);

    internal readonly record struct Probe(Uri Uri, long? Start, long? Length);

    /// <summary>Total bytes for the supplied segments, including an optional init/map probe.</summary>
    /// <param name="budget">
    /// Optional wall-clock cap. Downloads keep the default 25 s; the browser panel asks
    /// for a short 12 s probe so the menu can answer before the user picks a variant.
    /// A budget expiry falls back to a representative average, never to the first few
    /// segments (early segments are often tiny and would badly understate VBR tracks).
    /// </param>
    public static async Task<long> MeasureAsync(HttpClient http, IReadOnlyList<Probe> segments,
        CancellationToken ct = default, TimeSpan? budget = null)
    {
        if (segments.Count == 0) return 0;

        // A range-addressed segment declares its exact size; only probe the rest.
        long known = 0;
        var unknown = new List<Probe>(segments.Count);
        foreach (var probe in segments)
        {
            if (probe.Length is > 0)
            {
                known += probe.Length.Value;
            }
            else
            {
                unknown.Add(probe);
            }
        }
        if (unknown.Count == 0) return known;

        var limit = budget is { TotalMilliseconds: > 0 } requested ? requested : ExactBudget;
        limit = TimeSpan.FromMilliseconds(Math.Clamp(limit.TotalMilliseconds, 1_000, 120_000));
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budgetCts.CancelAfter(limit);

        if (unknown.Count <= ExactThreshold)
        {
            // Probe a stratified sample first. If the budget expires halfway through
            // a long track, the mean still spans the whole runtime instead of only
            // the opening segments.
            var sampleIndices = StratifiedIndices(unknown.Count, Math.Min(SampleCount, unknown.Count));
            var sample = sampleIndices.Select(index => unknown[index]).ToList();
            var sampled = await ProbeManyAsync(http, sample, ct, budgetCts.Token);

            long sampleTotal = 0;
            var sampleAnswered = 0;
            foreach (var size in sampled)
            {
                if (size is not > 0) continue;
                sampleTotal += size.Value;
                sampleAnswered++;
            }

            // Then fill in the rest while budget remains. ProbeManyAsync returns
            // immediately once the budget is gone, leaving failed samples null.
            var sampledSet = sampleIndices.ToHashSet();
            var restIndices = Enumerable.Range(0, unknown.Count)
                .Where(index => !sampledSet.Contains(index))
                .ToList();
            long measured = sampleTotal;
            var answered = sampleAnswered;
            if (restIndices.Count > 0)
            {
                var rest = restIndices.Select(index => unknown[index]).ToList();
                var restSizes = await ProbeManyAsync(http, rest, ct, budgetCts.Token);
                foreach (var size in restSizes)
                {
                    if (size is not > 0) continue;
                    measured += size.Value;
                    answered++;
                }
            }

            if (answered == 0) return known;
            // Extrapolate unanswered probes with the representative sample mean.
            // When the sample itself failed, fall back to the overall mean.
            var average = sampleAnswered > 0
                ? sampleTotal / (double)sampleAnswered
                : measured / (double)answered;
            return known + measured + (long)Math.Round(average * (unknown.Count - answered));
        }

        var largeSample = StratifiedIndices(unknown.Count, SampleCount).Select(index => unknown[index]).ToList();
        var sampledLarge = await ProbeManyAsync(http, largeSample, ct, budgetCts.Token);
        long sampledTotal = 0;
        var sampledCount = 0;
        foreach (var size in sampledLarge)
        {
            if (size is not > 0) continue;
            sampledTotal += size.Value;
            sampledCount++;
        }
        if (sampledCount == 0) return known;
        var mean = sampledTotal / (double)sampledCount;
        return known + (long)Math.Round(mean * unknown.Count);
    }

    private static List<int> StratifiedIndices(int count, int sampleCount)
    {
        if (count <= 0) return [];
        sampleCount = Math.Clamp(sampleCount, 1, count);
        if (sampleCount == 1) return [0];
        if (count <= sampleCount) return Enumerable.Range(0, count).ToList();
        var picked = new List<int>(sampleCount);
        var step = (count - 1) / (double)(sampleCount - 1);
        for (var i = 0; i < sampleCount; i++)
        {
            picked.Add(Math.Clamp((int)Math.Round(i * step), 0, count - 1));
        }
        return picked.Distinct().ToList();
    }

    private static async Task<long?[]> ProbeManyAsync(HttpClient http, IReadOnlyList<Probe> probes,
        CancellationToken ct, CancellationToken budget)
    {
        var results = new long?[probes.Count];
        using var gate = new SemaphoreSlim(MaxParallel);
        var tasks = new List<Task>(probes.Count);
        for (var i = 0; i < probes.Count; i++)
        {
            var index = i;
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    await gate.WaitAsync(budget);
                    try
                    {
                        results[index] = await ProbeOneAsync(http, probes[index], budget);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Overall budget elapsed; leave this sample unanswered.
                }
            }, ct));
        }
        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        return results;
    }

    private static async Task<long?> ProbeOneAsync(HttpClient http, Probe probe, CancellationToken ct)
    {
        var size = await SendAsync(http, HttpMethod.Head, probe, ct);
        if (size is > 0) return size;
        // Some token-protected CDNs reject HEAD but answer a tiny range GET with
        // Content-Range: bytes 0-0/<total>, which carries the full segment size.
        size = await SendAsync(http, HttpMethod.Get, probe, ct);
        if (size is > 0) return size;

        if (!string.IsNullOrEmpty(probe.Uri.Query))
        {
            var cleanProbe = new Probe(new Uri(probe.Uri.GetLeftPart(UriPartial.Path)), probe.Start, probe.Length);
            size = await SendAsync(http, HttpMethod.Head, cleanProbe, ct);
            if (size is > 0) return size;
            return await SendAsync(http, HttpMethod.Get, cleanProbe, ct);
        }
        return null;
    }

    private static async Task<long?> SendAsync(HttpClient http, HttpMethod method, Probe probe, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, probe.Uri);
            if (method == HttpMethod.Get)
            {
                request.Headers.Range = new RangeHeaderValue(0, 0);
            }
            else if (probe.Start is { } start && probe.Length is { } length)
            {
                request.Headers.Range = new RangeHeaderValue(start, start + length - 1);
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ProbeTimeout);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) return null;
            // A range reply carries the whole resource size in Content-Range.
            if (response.Content.Headers.ContentRange?.Length is { } total && total > 0) return total;
            // 206 without Content-Range only describes the one-byte body; it says
            // nothing about the segment, so do not report "1" as its size.
            if (response.StatusCode == HttpStatusCode.PartialContent) return null;
            return response.Content.Headers.ContentLength;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
