using System;
using Gannet.Core.Casebook;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R6): resolver-owned mapping for magnet paths. Code 2 is owned
// here (D-73-02, closes R-72-03): a BT stop timeout maps to Parked, never Error.
public sealed record ResolverErrorOutcome(MagnetResolverState State, string HoldReason, string Source, bool Terminal)
{
    public static ResolverErrorOutcome Reject(string reason) => new(MagnetResolverState.Rejected, reason, "resolver", true);
    public static ResolverErrorOutcome Park(string reason) => new(MagnetResolverState.Parked, reason, "resolver", false);
    public static ResolverErrorOutcome Attention(string reason) => new(MagnetResolverState.NeedsAttention, reason, "resolver", false);
}

public static class MagnetErrorMapper
{
    public static ResolverErrorOutcome Map(int code)
    {
        switch (code)
        {
            case 2: // surface timeout -> resolver's own deadline owns the meaning
                return ResolverErrorOutcome.Park("no_metadata_source");
            case 12:
                return ResolverErrorOutcome.Attention("duplicate_infohash");
            case 13:
                return ResolverErrorOutcome.Attention("file_exists");
            case 14:
                return ResolverErrorOutcome.Attention("rename_failed");
            case 25:
            case 26:
                return ResolverErrorOutcome.Reject("corrupt_torrent");
            case 27:
                return ResolverErrorOutcome.Reject("invalid_magnet");
            case 28:
                return ResolverErrorOutcome.Attention("option_rejected");
            // Forward references to the 0.72 casebook: no duplicated entry.
            case 9: case 15: case 16: case 17: case 18: case 19:
                var entry = Aria2ErrorCodeCasebook.Lookup(code);
                return ResolverErrorOutcome.Attention("casebook:" + entry.hold_reason);
            default:
                return ResolverErrorOutcome.Attention("unmapped_code");
        }
    }

    public static bool IsForwardedToCasebook(int code) => code is 9 or 15 or 16 or 17 or 18 or 19;
    public static bool IsOwnedByResolver(int code) => code is 2 or 12 or 13 or 14 or 25 or 26 or 27 or 28;
}
