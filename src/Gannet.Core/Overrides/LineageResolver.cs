using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R5): effective value + contributor chain. Precedence:
// Locked(user) > Set(user) > Rule > Profile > Global > Default.
// C1 (Effective Caps Resolver) is a forward reference, not implemented here.
public sealed record Lineage(string Option, string Effective, string Source,
    IReadOnlyList<string> Contributors, string? ForwardNote);

public sealed class LineageResolver
{
    private readonly OverrideStore _store;

    public LineageResolver(OverrideStore store) { _store = store; }

    public Lineage Resolve(string identityKey, string option, string defaultValue,
        IReadOnlyDictionary<string, string>? global = null,
        IReadOnlyDictionary<string, string>? profile = null,
        IReadOnlyDictionary<string, string>? rule = null,
        bool multipleGlobalConstraints = false,
        string? profileName = null)
    {
        var contributors = new List<string>();
        string effective = defaultValue, source = "Default";
        if (global is not null && global.TryGetValue(option, out var gv))
        { effective = gv; source = "Inherit(global)"; contributors.Add($"Inherit(global)={gv}"); }
        // TASK 0.79 (F9): the active profile layer sits between Global and Rule.
        // Source string carries the profile name for the Lineage chip hover.
        if (profile is not null && profile.TryGetValue(option, out var pv))
        {
            effective = pv;
            source = string.IsNullOrWhiteSpace(profileName) ? "Inherit(profile)" : $"Inherit(profile {profileName})";
            contributors.Add($"{source}={pv}");
        }
        if (rule is not null && rule.TryGetValue(option, out var rv))
        { effective = rv; source = "Rule"; contributors.Add($"Rule={rv}"); }

        var row = _store.Get(identityKey, option);
        if (row is not null && row.Mode == OverrideMode.Set)
        {
            effective = row.value; source = "Set(user)"; contributors.Add($"Set(user)={row.value}");
        }
        if (row is not null && row.Mode == OverrideMode.Locked)
        {
            effective = row.value; source = "Locked(user)"; contributors.Add($"Locked(user)={row.value}");
        }
        contributors.Add("Default=" + defaultValue);

        var note = multipleGlobalConstraints ? "C1_forward" : null;
        if (note is not null) contributors.Add(note);
        return new Lineage(option, effective, source, contributors, note);
    }
}
