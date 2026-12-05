namespace Gannet.Core.Engine;

/// <summary>Outcome of a click modifier set. Prevent wins over Force.</summary>
public enum SpecialKeyAction
{
    /// <summary>Neither configured modifier is held.</summary>
    Default,

    /// <summary>The configured force modifier is held: capture any http(s) link.</summary>
    Force,

    /// <summary>The configured prevent modifier is held: let the browser download.</summary>
    Prevent
}

/// <summary>
/// The two modifier keys the user picks in Options &gt; General &gt; Keys, plus the
/// matching browser/download decision. Pure and WPF-free so the policy is unit
/// testable and the native-messaging host can serve it verbatim. Chrome, Edge,
/// Firefox and Opera run this rule in the connector's <c>special-keys.js</c>;
/// the host normalizes the persisted pair before it is sent.
/// </summary>
public static class SpecialKeyPolicy
{
    public const string NoneKey = "none";
    public const string CtrlKey = "ctrl";
    public const string ShiftKey = "shift";
    public const string AltKey = "alt";

    /// <summary>Values Gannet ships in settings.json and in the browser's first config.</summary>
    public const string DefaultForce = CtrlKey;
    public const string DefaultPrevent = AltKey;

    /// <summary>
    /// Canonicalizes one stored modifier. Unknown, empty and "off" values are
    /// None. Modifier aliases are case-insensitive; Cmd/Meta map to Ctrl, and
    /// macOS "option" maps to Alt. Anything unrecognized is treated as off so
    /// a corrupt settings.json cannot silently turn clicks into captures.
    /// </summary>
    public static string Normalize(string? raw)
    {
        var value = (raw ?? "").Trim().ToLowerInvariant();
        return value switch
        {
            "" or NoneKey or "off" or "disabled" => NoneKey,
            "ctrl" or "control" or "ctl" or "cmd" or "command" or "meta" or "win" => CtrlKey,
            "shift" => ShiftKey,
            "alt" or "option" or "opt" => AltKey,
            _ => NoneKey,
        };
    }

    /// <summary>
    /// Resolves a persisted force/prevent pair. Both modifiers may be None, but
    /// they may never name the same non-None key: the force key is kept and the
    /// prevent key is dropped to None, which is also the dialog's own rule.
    /// </summary>
    public static (string Force, string Prevent) Resolve(string? forceRaw, string? preventRaw)
    {
        var force = Normalize(forceRaw);
        var prevent = Normalize(preventRaw);
        if (force == prevent && force != NoneKey)
            prevent = NoneKey;

        return (force, prevent);
    }

    /// <summary>
    /// True only when the pair is usable and conflict-free: distinct keys, or at
    /// least one side off. Kept explicit so the UI and the host share the same
    /// validation answer instead of each re-deriving it.
    /// </summary>
    public static bool IsValidConfiguration(string? forceRaw, string? preventRaw)
    {
        var force = Normalize(forceRaw);
        var prevent = Normalize(preventRaw);
        return force != prevent || force == NoneKey;
    }

    /// <summary>Does the given modifier set include the key?</summary>
    public static bool Matches(string? key, bool ctrl, bool shift, bool alt) =>
        Normalize(key) switch
        {
            CtrlKey => ctrl,
            ShiftKey => shift,
            AltKey => alt,
            _ => false,
        };

    /// <summary>
    /// Locks the order the browser uses on a link click: check the prevent key
    /// first, then the force key, then the default policy decides. Ctrl and
    /// Cmd are one matcher; callers pass <c>ctrl || metaKey</c>.
    /// </summary>
    public static SpecialKeyAction Decide(bool ctrl, bool shift, bool alt,
        string? forceRaw, string? preventRaw)
    {
        var (force, prevent) = Resolve(forceRaw, preventRaw);
        if (Matches(prevent, ctrl, shift, alt)) return SpecialKeyAction.Prevent;
        if (Matches(force, ctrl, shift, alt)) return SpecialKeyAction.Force;
        return SpecialKeyAction.Default;
    }
}
