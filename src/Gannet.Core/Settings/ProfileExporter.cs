using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Journal;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9 / R7): export a profile as redacted schema-versioned JSON.
// Tracker/proxy URLs reduced to scheme://host:port; no passkey/rpc-secret/raw
// magnet ever leaves. Journals byte_count + redacted=true.
public sealed class ProfileExporter
{
    private readonly TorrentJournal _journal;

    public ProfileExporter(TorrentJournal journal) { _journal = journal; }

    public string Export(Profile profile)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in profile.Values)
            values[kv.Key] = RedactValue(kv.Key, kv.Value);

        var obj = new
        {
            schema_version = ProfileStore.CurrentSchemaVersion,
            id = profile.Id,
            name = profile.Name,
            description = profile.Description,
            values = values,
            source = profile.Source,
            forward_ref_notes = profile.ForwardRefNotes
        };
        var json = JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true });
        Journal("settings.profile_exported", new { profile_id = profile.Id, redacted = true, byte_count = System.Text.Encoding.UTF8.GetByteCount(json) });
        return json;
    }

    // Reduce a URL option to scheme://host:port; passkey/query/auth stripped.
    internal static string RedactValue(string option, string value)
    {
        if (value.Contains("://", StringComparison.Ordinal))
        {
            try
            {
                var u = new Uri(value);
                return $"{u.Scheme}://{u.Host}:{u.Port}";
            }
            catch { return "<redacted>"; }
        }
        if (option.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || option.Contains("passwd", StringComparison.OrdinalIgnoreCase)
            || option.Contains("proxy", StringComparison.OrdinalIgnoreCase))
            return "<redacted>";
        if (value.Contains("magnet:?", StringComparison.OrdinalIgnoreCase)) return "<redacted>";
        return value;
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
