using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Gannet.Core.Security;

namespace Gannet.Core.Updates;

/// <summary>
/// System32-pinned WinVerifyTrust Authenticode verification (REQ-SEC-014 / ADR-007).
/// The trust decision is made ONLY by WinVerifyTrust's HRESULT; no certificate
/// extracted from the PE is ever treated as proof of trust.
/// </summary>
public sealed class WindowsAuthenticodeVerifier : IAuthenticodeVerifier
{
    // SoftPub.h WINTRUST_ACTION_GENERIC_VERIFY_V2. This is the only action GUID
    // registered by the Authenticode trust provider; using any other value makes
    // WinVerifyTrust fail early with TRUST_E_PROVIDER_UNKNOWN (0x800B0001).
    private static readonly Guid WinTrustActionGenericVerifyV2 =
        new(0x00AAC56B, 0xCD44, 0x11D0, 0x8C, 0xC2, 0x00, 0xC0, 0x4F, 0xC2, 0x95, 0xEE);

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdUiContextExecute = 0;
    private const int ErrorSuccess = 0;
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustEBadDigest = unchecked((int)0x80096010);
    private const int TrustEProviderUnknown = unchecked((int)0x800B0001);
    private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);

    private readonly ISafeFileGuard _guard;

    public WindowsAuthenticodeVerifier(ISafeFileGuard? guard = null)
        => _guard = guard ?? new SafeFileGuard();

    public Task<AuthenticodeVerificationResult> VerifyAsync(string filePath, string? expectedThumbprint = null,
        CancellationToken ct = default)
    {
        var result = VerifyCore(filePath, expectedThumbprint);
        return Task.FromResult(result);
    }

    private AuthenticodeVerificationResult VerifyCore(string filePath, string? expectedThumbprint)
    {
        if (!OperatingSystem.IsWindows())
            return new AuthenticodeVerificationResult(AuthenticodeStatus.Error, null, null, "Windows required.");
        if (!File.Exists(filePath))
            return new AuthenticodeVerificationResult(AuthenticodeStatus.Error, null, null, "File not found.");

        var full = Path.GetFullPath(filePath);
        try
        {
            var root = Directory.GetParent(Path.GetDirectoryName(full)!)?.FullName ?? Path.GetDirectoryName(full)!;
            _guard.AssertNoReparsePointsInPath(root, full);
        }
        catch (System.Security.SecurityException ex)
        {
            return new AuthenticodeVerificationResult(AuthenticodeStatus.Error, null, null, ex.Message);
        }

        var action = WinTrustActionGenericVerifyV2;
        var pathPointer = Marshal.StringToCoTaskMemUni(full);
        var fileInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
        var state = IntPtr.Zero;
        var usedVerify = false;
        try
        {
            Marshal.StructureToPtr(new WintrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(),
                pcwszFilePath = pathPointer
            }, fileInfoPointer, false);

            var data = new WintrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeWholeChain,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfoPointer,
                dwStateAction = WtdStateActionVerify,
                dwProvFlags = 0,
                dwUIContext = WtdUiContextExecute,
                pSignatureSettings = IntPtr.Zero
            };
            // INVALID_HANDLE_VALUE: WinVerifyTrust must never fall back to a UI prompt.
            var status = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            usedVerify = true;
            state = data.hWVTStateData;

            var statusText = $"WinVerifyTrust returned 0x{status:X8}.";
            if (status == ErrorSuccess)
            {
                // Signer metadata is descriptive only; the trust decision above already passed.
                var (subject, thumbprint) = ReadSignerMetadata(full);
                if (!string.IsNullOrWhiteSpace(expectedThumbprint)
                    && !CryptographicOperations.FixedTimeEquals(
                        System.Text.Encoding.UTF8.GetBytes(NormalizeHex(expectedThumbprint)),
                        System.Text.Encoding.UTF8.GetBytes(NormalizeHex(thumbprint ?? string.Empty))))
                    return new AuthenticodeVerificationResult(AuthenticodeStatus.UntrustedSigner, subject,
                        thumbprint, "The signer does not match the pinned thumbprint.", status);

                return new AuthenticodeVerificationResult(AuthenticodeStatus.Valid, subject, thumbprint,
                    null, status);
            }

            var mapped = MapStatus(status);
            var (errorSubject, errorThumbprint) = ReadSignerMetadata(full);
            return new AuthenticodeVerificationResult(mapped, errorSubject, errorThumbprint, statusText, status);
        }
        catch (Exception ex)
        {
            return new AuthenticodeVerificationResult(AuthenticodeStatus.Error, null, null, ex.Message);
        }
        finally
        {
            if (usedVerify && state != IntPtr.Zero)
            {
                try
                {
                    var close = new WintrustData
                    {
                        cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
                        dwStateAction = WtdStateActionClose,
                        hWVTStateData = state
                    };
                    WinVerifyTrust(new IntPtr(-1), ref action, ref close);
                }
                catch { }
            }
            if (fileInfoPointer != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPointer);
            if (pathPointer != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPointer);
        }
    }

    private static AuthenticodeStatus MapStatus(int status) => status switch
    {
        TrustENoSignature => AuthenticodeStatus.Unsigned,
        TrustEBadDigest => AuthenticodeStatus.InvalidSignature,
        unchecked((int)0x800B0101) or unchecked((int)0x800B0109) or unchecked((int)0x800B010A)
            or unchecked((int)0x800B010C) or unchecked((int)0x800B0111) => AuthenticodeStatus.UntrustedChain,
        TrustEProviderUnknown or TrustESubjectFormUnknown => AuthenticodeStatus.Error,
        _ => AuthenticodeStatus.Error
    };

    /// <summary>
    /// Reads descriptive signer metadata only. This method NEVER contributes to
    /// the trust decision — see the WinVerifyTrust call above.
    /// </summary>
    private static (string? Subject, string? Thumbprint) ReadSignerMetadata(string filePath)
    {
        try
        {
            using var certificate = X509Certificate.CreateFromSignedFile(filePath);
            using var certificate2 = new X509Certificate2(certificate);
            return (certificate2.Subject, certificate2.Thumbprint);
        }
        catch { return (null, null); }
    }

    private static string NormalizeHex(string value)
        => value.Replace(" ", string.Empty).Trim().ToUpperInvariant();

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WintrustData data);
}
