using System;
using System.Security.Cryptography;
using System.Text;

namespace Gannet.Core.Models;

/// <summary>
/// Protects stored secrets (proxy and saved-login passwords) at rest.
///
/// Values are encrypted with Windows DPAPI under <see cref="DataProtectionScope.CurrentUser"/>,
/// so a settings.json copied to another Windows account cannot be decrypted. The protected
/// form is a marker prefix followed by base64 ciphertext, which makes a protected value
/// distinguishable from a legacy plaintext value written by older builds.
///
/// Behaviour:
/// - <see cref="Protect"/> returns "" for null/empty input, otherwise marker + base64 ciphertext.
/// - <see cref="Unprotect"/> returns "" for null/empty input, decrypts a marker-prefixed value,
///   returns a marker-less value unchanged (legacy plaintext), and returns "" when decryption
///   fails so a corrupt or foreign-user secret degrades to empty instead of throwing.
/// - <see cref="Normalize"/> is the migration seam used by deserializers: it leaves an already
///   protected value alone and protects a legacy plaintext value, so the next save writes
///   ciphertext without a separate migration step.
///
/// Off Windows (unit-test hosts on other platforms) DPAPI is unavailable, so the value is
/// passed through unchanged rather than throwing.
/// </summary>
public static class SecretProtector
{
    /// <summary>
    /// Marks a value as DPAPI-protected. Deliberately long and unlikely so a legacy plaintext
    /// password cannot be mistaken for ciphertext.
    /// </summary>
    public const string Marker = "dpapi-v1:";

    /// <summary>True when the value carries the protection marker.</summary>
    public static bool IsProtected(string? stored) =>
        stored is not null && stored.StartsWith(Marker, StringComparison.Ordinal);

    /// <summary>Encrypts a plaintext secret for storage. Empty input stays empty.</summary>
    public static string Protect(string? plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return string.Empty;
        if (!OperatingSystem.IsWindows()) return plaintext;

        var bytes = Encoding.UTF8.GetBytes(plaintext);
        var cipher = ProtectedData.Protect(bytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Marker + Convert.ToBase64String(cipher);
    }

    /// <summary>
    /// Decrypts a stored secret. A value without the marker is treated as legacy plaintext and
    /// returned unchanged; an undecryptable value degrades to empty.
    /// </summary>
    public static string Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return string.Empty;
        if (!IsProtected(stored)) return stored;
        if (!OperatingSystem.IsWindows()) return string.Empty;

        try
        {
            var cipher = Convert.FromBase64String(stored.Substring(Marker.Length));
            var bytes = ProtectedData.Unprotect(cipher, optionalEntropy: null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            // Corrupt ciphertext, or a file written by a different Windows user: drop the
            // secret rather than failing the whole settings load.
            return string.Empty;
        }
    }

    /// <summary>
    /// Migration seam: protects a legacy plaintext value, leaves an already protected value as-is,
    /// and keeps empty values empty.
    /// </summary>
    public static string Normalize(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return string.Empty;
        return IsProtected(stored) ? stored : Protect(stored);
    }
}
