using System.Net;
using System.Net.Http.Headers;

namespace ReaDM.Core.Engine;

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
    public static async Task<long> MeasureAsync(HttpClient http, IReadOnlyList<Probe> segments,
        CancellationToken ct = default)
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

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(ExactBudget);

        if (unknown.Count <= ExactThreshold)
        {
            var sizes = await ProbeManyAsync(http, unknown, ct, budget.Token);
            long measured = 0;
            var answered = 0;
            foreach (var size in sizes)
            {
                if (size is not > 0) continue;
                measured += size.Value;
                answered++;
            }
            if (answered == 0) return known;
            // Fill probes that failed or ran out of budget with the observed average.
            var average = measured / (double)answered;
            return known + measured + (long)Math.Round(average * (unknown.Count - answered));
        }

        var sample = StratifiedSample(unknown, SampleCount);
        var sampled = await ProbeManyAsync(http, sample, ct, budget.Token);
        long sampledTotal = 0;
        var sampledCount = 0;
        foreach (var size in sampled)
        {
            if (size is not > 0) continue;
            sampledTotal += size.Value;
            sampledCount++;
        }
        if (sampledCount == 0) return known;
        var mean = sampledTotal / (double)sampledCount;
        return known + (long)Math.Round(mean * unknown.Count);
    }

    private static List<Probe> StratifiedSample(IReadOnlyList<Probe> all, int count)
    {
        if (all.Count <= count) return all.ToList();
        var picked = new List<Probe>(count);
        var step = (all.Count - 1) / (double)(count - 1);
        for (var i = 0; i < count; i++)
        {
            var index = Math.Clamp((int)Math.Round(i * step), 0, all.Count - 1);
            picked.Add(all[index]);
        }
        return picked;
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
        return await SendAsync(http, HttpMethod.Get, probe, ct);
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
