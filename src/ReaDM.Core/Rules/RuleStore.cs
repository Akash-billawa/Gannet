using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ReaDM.Core.Journal;

namespace ReaDM.Core.Rules;

// TASK 0.83 (F18, R-83-01..08): versioned atomic store, reusing the ScheduleStore
// mechanics (B12). Bounds 64 rules / 12 predicates / 120-char names; duplicate ids
// rejected; corrupt/missing file => inert + Doctor + journal (never throws to caller).
public sealed class RuleStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly string _path;
    private readonly TorrentJournal? _journal;
    private readonly object _gate = new();

    public RuleStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public Ruleset Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path)) return Ruleset.Empty;
                var doc = JsonSerializer.Deserialize<Ruleset>(File.ReadAllText(_path), JsonOpts);
                if (doc is null) return Invalid("null_document");
                var errors = Validate(doc);
                if (errors.Count > 0) return Invalid(string.Join(";", errors));
                return doc;
            }
            catch (Exception ex)
            {
                return Invalid(ex.GetType().Name);
            }
        }
    }

    public IReadOnlyList<string> Validate(Ruleset doc)
    {
        var errors = new List<string>();
        if (doc is null) { errors.Add("null"); return errors; }
        if (!RuleBounds.IsValidCount(doc.Rules.Count)) errors.Add($"rule_count>{RuleBounds.MaxRules}");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in doc.Rules)
        {
            if (string.IsNullOrWhiteSpace(r.Id)) errors.Add("empty_rule_id");
            else if (!ids.Add(r.Id)) errors.Add($"duplicate_rule_id:{r.Id}");
            if (!RuleBounds.IsValidName(r.Name)) errors.Add($"name>chars:{r.Id}");
            if (r.When is null || !RuleBounds.IsValidPredicates(r.When.Predicates?.Count ?? 0)) errors.Add($"predicates>max:{r.Id}");
            if (r.When?.Predicates is { } predicates)
                foreach (var p in predicates)
                    if (p is not null && !RuleFactVocabulary.Contains(p.Fact)) errors.Add($"unknown_fact:{p.Fact}");
            if (r.Then is null) errors.Add($"null_then:{r.Id}");
        }
        return errors;
    }

    public bool TrySave(Ruleset doc)
    {
        lock (_gate)
        {
            try
            {
                doc = doc with { Version = Math.Max(doc.Version, 1) };
                var errors = Validate(doc);
                if (errors.Count > 0) return false;
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(doc, JsonOpts));
                try
                {
                    if (File.Exists(_path)) File.Replace(tmp, _path, null);
                    else File.Move(tmp, _path);
                }
                catch { if (File.Exists(tmp)) File.Delete(tmp); throw; }
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("rules.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name }));
                return false;
            }
        }
    }

    private Ruleset Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("rules.invalid_store",
            evidence: new { event_kind = "load_inert", reason }));
        return Ruleset.Empty with { MasterEnabled = false };
    }
}
