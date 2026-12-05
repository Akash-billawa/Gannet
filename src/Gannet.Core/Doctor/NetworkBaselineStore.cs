using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gannet.Core.Doctor;

// TASK 0.76 (D1): minimal per-adapter-class rolling baseline (30 min).
public sealed class BaselineSample
{
    public string Class { get; set; } = "lan";
    public DateTimeOffset Ts { get; set; }
    public double MedianDown { get; set; }
    public double MedianUp { get; set; }
    public int SampleCount { get; set; }
}

public sealed class NetworkBaselineStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private List<BaselineSample> _samples = new();

    public NetworkBaselineStore(string path) { _path = path; Load(); }

    public void Record(string adapterClass, double down, double up, DateTimeOffset now)
    {
        lock (_gate)
        {
            _samples.RemoveAll(s => now - s.Ts > TimeSpan.FromMinutes(30));
            _samples.Add(new BaselineSample { Class = adapterClass, Ts = now,
                MedianDown = down, MedianUp = up, SampleCount = 1 });
            Persist();
        }
    }

    public double? MedianDown(string adapterClass, DateTimeOffset now)
    {
        lock (_gate)
        {
            var vals = _samples.Where(s => s.Class == adapterClass && now - s.Ts <= TimeSpan.FromMinutes(30))
                .Select(s => s.MedianDown).OrderBy(v => v).ToList();
            if (vals.Count == 0) return null;
            var mid = vals.Count / 2;
            return vals.Count % 2 == 0 ? (vals[mid - 1] + vals[mid]) / 2 : vals[mid];
        }
    }

    private void Load()
    {
        try { if (File.Exists(_path)) _samples = JsonSerializer.Deserialize<List<BaselineSample>>(File.ReadAllText(_path)) ?? new(); }
        catch { _samples = new(); }
    }
    private void Persist()
    {
        try { var d = Path.GetDirectoryName(_path); if (!string.IsNullOrEmpty(d)) Directory.CreateDirectory(d);
            File.WriteAllText(_path, JsonSerializer.Serialize(_samples)); } catch { }
    }
}
