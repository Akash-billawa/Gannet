using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Journal;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9): update a built-in profile to a new shipped default without
// clobbering the owner's edits. Per-option user edits are tracked in
// Profile.UserModifiedValue (JSON map option -> value). A diff is journaled.
public sealed class BuiltinUpdater
{
    private readonly ProfileStore _store;
    private readonly TorrentJournal _journal;

    public BuiltinUpdater(ProfileStore store, TorrentJournal journal)
    { _store = store; _journal = journal; }

    private static Dictionary<string, string> ParseEdits(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json!) ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch { return new Dictionary<string, string>(StringComparer.Ordinal); }
    }

    public void MarkUserModified(string profileId, string option, string value, DateTimeOffset now)
    {
        var p = _store.Get(profileId);
        if (p is null) return;
        var edits = ParseEdits(p.UserModifiedValue);
        edits[option] = value;
        _store.Upsert(p with { UserModifiedValue = JsonSerializer.Serialize(edits), UpdatedAt = now }, now);
    }

    // Apply a new built-in default; preserve user-modified values.
    public bool Update(Profile newDefault, DateTimeOffset now)
    {
        var current = _store.Get(newDefault.Id);
        if (current is null)
        {
            _store.Upsert(newDefault with { CreatedAt = now, UpdatedAt = now }, now);
            Journal(newDefault.Id, Array.Empty<string>(), 0);
            return true;
        }

        var edits = ParseEdits(current.UserModifiedValue);
        var values = new Dictionary<string, string>(newDefault.Values, StringComparer.Ordinal);
        foreach (var kv in edits) values[kv.Key] = kv.Value; // owner edits win

        var changed = newDefault.Values.Keys.Concat(current.Values.Keys).Distinct()
            .Where(k => !string.Equals(current.Values.GetValueOrDefault(k), newDefault.Values.GetValueOrDefault(k), StringComparison.Ordinal))
            .ToList();

        _store.Upsert(current with
        {
            Name = newDefault.Name,
            Description = newDefault.Description,
            Values = values,
            UpdatedAt = now
        }, now);
        Journal(newDefault.Id, changed, edits.Count);
        return true;
    }

    // Discard owner edits and restore the shipped default values.
    public bool RevertToNewDefault(string profileId, DateTimeOffset now)
    {
        var current = _store.Get(profileId);
        if (current is null || !current.ReadOnly) return false;
        var builtin = ProfileStore.Builtins.FirstOrDefault(b => b.Id == profileId);
        if (builtin.Id is null) return false;
        _store.Upsert(current with { Values = new Dictionary<string, string>(builtin.Values, StringComparer.Ordinal),
            UserModifiedValue = null, UpdatedAt = now }, now);
        Journal(profileId, new[] { "user_modified_cleared" }, 0);
        return true;
    }

    private void Journal(string id, IReadOnlyList<string> changed, int preserved)
        => _journal.Append(JournalEvent.Create("settings.profile_builtin_updated",
            evidence: new { profile_id = id, changed_keys = changed, preserved_user_edits = preserved }));
}
