using System;
using System.Globalization;

namespace Gannet.Core.Engine;

// TASK 0.46 (Feature F5 / A5, spec pages 2, 4, 7, 8, 17): the fixed-port
// router-forwarding helper. Pure, deterministic, unit-pinned.
//
// The exact contract (Page 8): when Port mode is Fixed, the UI must show the
// visible, UIA-accessible note:
//   "Forward TCP {tcpPort} and UDP {udpPort} on your router"
// character-for-character. The values are clamped to aria2's accepted range
// 1024..65535; a non-numeric or empty intermediate input never produces a
// broken string - it falls back to the caller-supplied (last valid) values.
public static class TorrentPortForwardingHelper
{
    public const int MinPort = 1024;
    public const int MaxPort = 65535;

    // aria2's accepted TCP/UDP port range is 1024..65535; out-of-range
    // values clamp deterministically (Safety Invariant 9).
    public static int ClampPort(int port) => Math.Clamp(port, MinPort, MaxPort);

    // Produces the exact, user-visible note for the given (already valid)
    // ports. Inputs are clamped defensively so the string is always
    // well-formed even for callers that pass unvalidated values.
    public static string FormatFixedPortForwardingNote(int tcpPort, int udpPort)
        => $"Forward TCP {ClampPort(tcpPort)} and UDP {ClampPort(udpPort)} on your router";

    // UI text-box path: parses raw user text and clamps. Non-numeric or
    // empty intermediate strings never throw - the fallback (the last valid
    // values the UI committed) is used so the note stays well-formed while
    // the user is mid-edit.
    public static string TryFormatFixedPortForwardingNote(string? tcpText, string? udpText,
        int fallbackTcp, int fallbackUdp)
        => FormatFixedPortForwardingNote(ParsePortFallback(tcpText, fallbackTcp),
            ParsePortFallback(udpText, fallbackUdp));

    public static bool IsFixedPortMode(TorrentPortMode mode) => mode == TorrentPortMode.Fixed;

    private static int ParsePortFallback(string? text, int fallback)
    {
        if (int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            && value >= MinPort && value <= MaxPort)
        {
            return value;
        }
        return ClampPort(fallback);
    }
}
