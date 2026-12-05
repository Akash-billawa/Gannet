using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Gannet.Core.Schedules;

// TASK 0.82 (F19 Smart Scheduler, Foundation Slice): schedule model.
// Ordered windows, local wall-clock time, three live global levers as raw bytes / integer.
// Spec §2.1. No unit strings; no per-torrent / per-lane scope (N5).

public sealed class ScheduleWindow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string StartLocal { get; set; } = "00:00";   // HH:mm local wall clock
    public string EndLocal { get; set; } = "00:00";     // HH:mm local wall clock
    public bool AllDay { get; set; }
    // One weekly mask for the whole module (ScheduleDays in ScheduleModels.cs);
    // persisted as the day-name array earlier builds already wrote.
    public ScheduleDays Days { get; set; } = ScheduleDays.None;

    // 0 = no contribution for that option (MEDIUM semantics, R-82-09/12).
    public long DownloadLimit { get; set; }
    public long UploadLimit { get; set; }
    public int MaxConcurrent { get; set; }

    public ScheduleWindow Clone() => new()
    {
        Id = Id, Name = Name, Enabled = Enabled, StartLocal = StartLocal, EndLocal = EndLocal,
        AllDay = AllDay, Days = Days, DownloadLimit = DownloadLimit,
        UploadLimit = UploadLimit, MaxConcurrent = MaxConcurrent
    };
}

public sealed class ScheduleDocument
{
    public const int CurrentVersion = 1;
    public const int MaxWindows = 64;
    public const int MaxNameLength = 120;

    public int Version { get; set; } = CurrentVersion;
    public bool MasterEnabled { get; set; }
    [JsonPropertyName("windows")]
    public List<ScheduleWindow> Windows { get; set; } = new();

    public ScheduleDocument Clone() => new()
    {
        Version = Version, MasterEnabled = MasterEnabled,
        Windows = Windows.Select(w => w.Clone()).ToList()
    };
}

// Validation result: message + linter class (reuses F9/F7 classes, B13).
public sealed record ScheduleValidation(string Message, string LinterClass);

public static class ScheduleValidator
{
    public const long MaxDownloadBytes = 1024L * 1024 * 1024 * 1024; // 1 TiB sanity bound
    public const int MaxConcurrentLimit = 1000;

    public static IReadOnlyList<ScheduleValidation> Validate(ScheduleDocument doc)
    {
        var errors = new List<ScheduleValidation>();
        if (doc is null) { errors.Add(new("Schedule is null.", "SCHEDULE_NULL")); return errors; }
        if (doc.Version > ScheduleDocument.CurrentVersion)
            errors.Add(new($"Schedule version {doc.Version} is newer than supported {ScheduleDocument.CurrentVersion}.", "SCHEDULE_VERSION"));
        if (doc.Windows.Count > ScheduleDocument.MaxWindows)
            errors.Add(new($"At most {ScheduleDocument.MaxWindows} windows are allowed.", "SCHEDULE_MAX_WINDOWS"));

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in doc.Windows)
        {
            if (string.IsNullOrWhiteSpace(w.Id) || !ids.Add(w.Id))
                errors.Add(new($"Duplicate or empty window id '{w.Id}'.", "SCHEDULE_DUP_ID"));
            if (w.Name.Length > ScheduleDocument.MaxNameLength)
                errors.Add(new($"Window name exceeds {ScheduleDocument.MaxNameLength} chars.", "SCHEDULE_NAME_LONG"));
            if (w.Days == ScheduleDays.None)
                errors.Add(new($"Window '{w.Id}' must select at least one day.", "SCHEDULE_DAYS_EMPTY"));
            if (!w.AllDay && w.StartLocal == w.EndLocal)
                errors.Add(new($"Window '{w.Id}' has equal start/end without AllDay.", "SCHEDULE_EQUAL_TIMES"));
            if (!TryParseHhMm(w.StartLocal, out _) || !TryParseHhMm(w.EndLocal, out _))
                errors.Add(new($"Window '{w.Id}' has an invalid HH:mm time.", "SCHEDULE_BAD_TIME"));
            if (w.DownloadLimit < 0 || w.DownloadLimit > MaxDownloadBytes)
                errors.Add(new($"Window '{w.Id}' download limit out of range.", "SCHEDULE_LIMIT_RANGE"));
            if (w.UploadLimit < 0 || w.UploadLimit > MaxDownloadBytes)
                errors.Add(new($"Window '{w.Id}' upload limit out of range.", "SCHEDULE_LIMIT_RANGE"));
            if (w.MaxConcurrent < 0 || w.MaxConcurrent > MaxConcurrentLimit)
                errors.Add(new($"Window '{w.Id}' max-concurrent out of range.", "SCHEDULE_LIMIT_RANGE"));
        }
        return errors;
    }

    public static bool TryParseHhMm(string? text, out (int Hour, int Minute) value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length != 5 || text[2] != ':') return false;
        if (!int.TryParse(text.AsSpan(0, 2), out var h) || !int.TryParse(text.AsSpan(3, 2), out var m)) return false;
        if (h < 0 || h > 23 || m < 0 || m > 59) return false;
        value = (h, m);
        return true;
    }
}
