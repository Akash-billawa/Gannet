using System;
using System.Collections.Generic;

namespace Gannet.Core.Networking;

public enum NativeCallerKind { Native, Chromium, Firefox }

public readonly record struct NativeCallerDecision(bool Allowed, NativeCallerKind Kind, string Reason);

public static class NativeMessagingOriginPolicy
{
    public static NativeCallerDecision Evaluate(
        string? caller,
        IEnumerable<string> chromiumOrigins,
        IEnumerable<string> firefoxIds)
    {
        if (string.IsNullOrWhiteSpace(caller))
            return new NativeCallerDecision(true, NativeCallerKind.Native, "native invocation");

        if (caller.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase)
            || NativeMessagingHost.IsValidChromiumExtensionId(caller))
        {
            if (!NativeMessagingHost.TryNormalizeChromiumOrigin(caller, out var normalized))
                return new NativeCallerDecision(false, NativeCallerKind.Chromium, "malformed chromium caller origin");

            if (chromiumOrigins is not null)
            {
                foreach (var allowed in chromiumOrigins)
                {
                    if (string.Equals(allowed, normalized, StringComparison.Ordinal))
                        return new NativeCallerDecision(true, NativeCallerKind.Chromium, "allowed chromium origin");
                }
            }

            return new NativeCallerDecision(false, NativeCallerKind.Chromium, "unrecognized chromium caller origin");
        }

        if (caller.Contains('@', StringComparison.Ordinal))
        {
            if (firefoxIds is not null)
            {
                foreach (var allowed in firefoxIds)
                {
                    if (!string.IsNullOrWhiteSpace(allowed) && string.Equals(allowed, caller, StringComparison.Ordinal))
                        return new NativeCallerDecision(true, NativeCallerKind.Firefox, "allowed firefox extension");
                }
            }

            return new NativeCallerDecision(false, NativeCallerKind.Firefox, "unrecognized firefox extension id");
        }

        return new NativeCallerDecision(false, NativeCallerKind.Native, "unsupported caller origin");
    }
}
