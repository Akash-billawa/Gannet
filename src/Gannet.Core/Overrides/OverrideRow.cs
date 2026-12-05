using System;

namespace Gannet.Core.Overrides;

public enum OverrideMode { Inherit = 0, Set = 1, Locked = 2 }

// TASK 0.74 (R1): one (identity, option) override. Inherit rows are never
// persisted as a value - they are the absence of a row. Locked is a Gannet
// semantic enforced in the Gate, not an aria2 option.
public sealed class OverrideRow
{
    public string identity_key { get; set; } = string.Empty;
    public string option_name { get; set; } = string.Empty;
    public string mode { get; set; } = nameof(OverrideMode.Set);
    public string value { get; set; } = string.Empty;
    public string source { get; set; } = "user";
    public DateTimeOffset set_at { get; set; }
    public DateTimeOffset? expires_at { get; set; }
    public string reaadm_id { get; set; } = string.Empty;
    public string identity_kind { get; set; } = "bt_infohash";

    public OverrideMode Mode
    {
        get => Enum.TryParse<OverrideMode>(mode, out var m) ? m : OverrideMode.Inherit;
        set => mode = value.ToString();
    }

    public bool IsExpired(DateTimeOffset now) => expires_at is not null && now >= expires_at.Value;
}
