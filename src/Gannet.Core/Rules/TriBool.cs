using System;

namespace Gannet.Core.Rules;

// TASK 0.83 (F18, §2.3): Kleene three-valued logic. The safety core of F18 —
// an absent/unset/not-applicable fact is Unknown, NEVER False and NEVER zero.
// A rule fires only when its condition is exactly True; Unknown suppresses the
// action with reason "unknown_fact". This is the same failure mode as treating
// an absent privacy flag as "public" (reviewer C-83-01/02/05).
public enum TriBool
{
    False = 0,
    True = 1,
    Unknown = 2
}

public static class Kleene
{
    // §2.3: All is False if any False, else Unknown if any Unknown, else True.
    public static TriBool All(params TriBool[] values)
    {
        if (values is null || values.Length == 0) return TriBool.True;
        var sawUnknown = false;
        foreach (var v in values)
        {
            if (v == TriBool.False) return TriBool.False;
            if (v == TriBool.Unknown) sawUnknown = true;
        }
        return sawUnknown ? TriBool.Unknown : TriBool.True;
    }

    // §2.3: Any is True if any True, else Unknown if any Unknown, else False.
    public static TriBool Any(params TriBool[] values)
    {
        if (values is null || values.Length == 0) return TriBool.False;
        var sawUnknown = false;
        foreach (var v in values)
        {
            if (v == TriBool.True) return TriBool.True;
            if (v == TriBool.Unknown) sawUnknown = true;
        }
        return sawUnknown ? TriBool.Unknown : TriBool.False;
    }

    // §2.3: Not(Unknown) = Unknown.
    public static TriBool Not(TriBool v) => v switch
    {
        TriBool.True => TriBool.False,
        TriBool.False => TriBool.True,
        _ => TriBool.Unknown
    };

    public static TriBool FromBool(bool value) => value ? TriBool.True : TriBool.False;

    // A conservative projection to the Gate's bool-only isPrivate argument:
    // True->true, False->false, Unknown->true (forces AskFirst). Reviewer C-83-05(a).
    public static bool PrivacyToGateBool(TriBool privacy) => privacy != TriBool.False;
}
