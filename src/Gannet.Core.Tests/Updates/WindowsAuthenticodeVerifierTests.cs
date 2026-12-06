using System.Reflection;
using System.Runtime.InteropServices;
using Gannet.Core.Updates;
using Xunit;

namespace Gannet.Core.Tests.Updates;

public class WindowsAuthenticodeVerifierTests
{
    private const int ErrorSuccess = 0x00000000;
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustEBadDigest = unchecked((int)0x80096010);

    private static string SignedBinaryPath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Microsoft", "Edge", "Application", "msedge.exe");

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-auth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task RealEmbeddedSignedPe_ReturnsValidAndExactErrorSuccess()
    {
        if (!OperatingSystem.IsWindows()) return;
        var binary = SignedBinaryPath();
        Assert.True(File.Exists(binary), $"missing signed PE: {binary}");

        var result = await new WindowsAuthenticodeVerifier().VerifyAsync(binary);
        Assert.Equal(AuthenticodeStatus.Valid, result.Status);
        Assert.Equal(ErrorSuccess, result.RawHResult);
        Assert.False(string.IsNullOrWhiteSpace(result.SignerSubject));
        Assert.Equal(40, result.SignerThumbprint!.Length);
    }

    [Fact]
    public async Task OneByteFlippedCopy_ReturnsInvalidSignatureAndExactBadDigest()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var copy = Path.Combine(root, "flipped.exe");
            File.Copy(SignedBinaryPath(), copy);
            var bytes = await File.ReadAllBytesAsync(copy);
            Assert.True(bytes.Length > 5001, "signed PE is unexpectedly small");
            bytes[5000] ^= 0xFF; // flip inside a hashed section, not the PE header or certificate table
            await File.WriteAllBytesAsync(copy, bytes);

            var result = await new WindowsAuthenticodeVerifier().VerifyAsync(copy);
            Assert.Equal(AuthenticodeStatus.InvalidSignature, result.Status);
            Assert.Equal(TrustEBadDigest, result.RawHResult);
            Assert.Contains("0x80096010", result.Detail, StringComparison.Ordinal);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task UnsignedExe_ReturnsUnsignedWithExactNoSignature()
    {
        if (!OperatingSystem.IsWindows()) return;
        // A valid PE with no Authenticode signature: this test assembly itself.
        var unsigned = typeof(WindowsAuthenticodeVerifierTests).Assembly.Location;
        Assert.True(File.Exists(unsigned), $"missing unsigned PE: {unsigned}");
        var result = await new WindowsAuthenticodeVerifier().VerifyAsync(unsigned);
        Assert.Equal(AuthenticodeStatus.Unsigned, result.Status);
        Assert.Equal(TrustENoSignature, result.RawHResult);
    }

    [Fact]
    public async Task WrongPinnedThumbprint_IsUntrustedSigner()
    {
        if (!OperatingSystem.IsWindows()) return;
        var result = await new WindowsAuthenticodeVerifier()
            .VerifyAsync(SignedBinaryPath(), new string('0', 40));
        Assert.Equal(AuthenticodeStatus.UntrustedSigner, result.Status);
        Assert.Equal(ErrorSuccess, result.RawHResult);
    }

    [Fact]
    public async Task JunctionBinary_IsRejectedBeforeTrustCheck()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var real = Path.Combine(root, "real");
            var junction = Path.Combine(root, "junction");
            Directory.CreateDirectory(real);
            File.Copy(SignedBinaryPath(), Path.Combine(real, "signed.exe"));
            var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("/c"); psi.ArgumentList.Add("mklink"); psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(junction); psi.ArgumentList.Add(real);
            using var process = System.Diagnostics.Process.Start(psi)!;
            await process.WaitForExitAsync();
            var result = await new WindowsAuthenticodeVerifier().VerifyAsync(Path.Combine(junction, "signed.exe"));
            Assert.Equal(AuthenticodeStatus.Error, result.Status);
            Assert.Null(result.RawHResult);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void WinVerifyTrustPInvoke_IsSystem32PinnedAndUsesSoftPubAction()
    {
        var method = typeof(WindowsAuthenticodeVerifier).GetMethod("WinVerifyTrust",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        var import = method!.GetCustomAttribute<DllImportAttribute>();
        Assert.NotNull(import);
        Assert.Equal("wintrust.dll", import!.Value);
        var pinning = method.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>();
        Assert.NotNull(pinning);
        Assert.Equal(DllImportSearchPath.System32, pinning!.Paths);

        var actionField = typeof(WindowsAuthenticodeVerifier).GetField("WinTrustActionGenericVerifyV2",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(actionField);
        Assert.Equal(new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"), actionField!.GetValue(null));
    }
}
