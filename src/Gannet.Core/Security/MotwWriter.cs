using System.Runtime.InteropServices;
using System.Text;

namespace Gannet.Core.Security;

public enum MotwWriteStatus { Written, UnsupportedFilesystem, Failed }
public sealed record MotwWriteResult(MotwWriteStatus Status, string? Detail);

public interface IMotwWriter
{
    Task<MotwWriteResult> WriteInternetZoneAsync(string filePath, Uri? hostUrl = null, Uri? referrerUrl = null,
        CancellationToken ct = default);
    Task<int?> ReadZoneIdAsync(string filePath, CancellationToken ct = default);
}

/// <summary>
/// WP-1.3 Mark-of-the-Web writer (REQ-SEC-010, THR-008). Writes only an origin
/// (scheme+host+port) into ADS — never a path, query, fragment or userinfo.
/// </summary>
public sealed class MotwWriter : IMotwWriter
{
    private const string StreamName = ":Zone.Identifier";
    private const uint GenericWrite = 0x40000000;
    private const uint GenericRead = 0x80000000;
    private const uint CreateAlways = 2;
    private const uint OpenExisting = 3;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const int ErrorInvalidName = 123;
    private const int ErrorNotSupported = 50;

    public Task<MotwWriteResult> WriteInternetZoneAsync(string filePath, Uri? hostUrl = null,
        Uri? referrerUrl = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ct.ThrowIfCancellationRequested();
        var full = Path.GetFullPath(filePath);
        if (!File.Exists(full)) return Task.FromResult(new MotwWriteResult(MotwWriteStatus.Failed, "File does not exist."));
        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            return Task.FromResult(new MotwWriteResult(MotwWriteStatus.Failed, "Refusing to mark a reparse point."));

        var drive = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(drive))
        {
            try
            {
                var info = new DriveInfo(drive);
                if (info.IsReady && !info.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    return Task.FromResult(new MotwWriteResult(MotwWriteStatus.UnsupportedFilesystem, info.DriveFormat));
            }
            catch (ArgumentException) { }
            catch (IOException) { }
        }

        var sb = new StringBuilder("[ZoneTransfer]\r\nZoneId=3\r\n");
        if (hostUrl is not null && IsWeb(hostUrl)) sb.Append("HostUrl=").Append(Origin(hostUrl)).Append('\r').Append('\n');
        if (referrerUrl is not null && IsWeb(referrerUrl)) sb.Append("ReferrerUrl=").Append(Origin(referrerUrl)).Append('\r').Append('\n');

        var adsPath = @"\\?\" + full + StreamName;
        var handle = Native.CreateFileW(adsPath, GenericWrite, 0, IntPtr.Zero, CreateAlways,
            FileFlagOpenReparsePoint, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            var error = Marshal.GetLastWin32Error();
            var status = error is ErrorInvalidName or ErrorNotSupported ? MotwWriteStatus.UnsupportedFilesystem : MotwWriteStatus.Failed;
            return Task.FromResult(new MotwWriteResult(status, $"CreateFileW error {error}."));
        }
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
            if (!Native.WriteFile(handle, bytes, (uint)bytes.Length, out var written, IntPtr.Zero) || written != bytes.Length)
                return Task.FromResult(new MotwWriteResult(MotwWriteStatus.Failed, $"WriteFile failed (error {Marshal.GetLastWin32Error()}, wrote {written}/{bytes.Length})."));
            return Task.FromResult(new MotwWriteResult(MotwWriteStatus.Written, null));
        }
        finally { Native.CloseHandle(handle); }
    }

    public Task<int?> ReadZoneIdAsync(string filePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ct.ThrowIfCancellationRequested();
        var full = Path.GetFullPath(filePath);
        var adsPath = @"\\?\" + full + StreamName;
        var handle = Native.CreateFileW(adsPath, GenericRead, FileShare.Read, IntPtr.Zero, OpenExisting,
            FileFlagOpenReparsePoint, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return Task.FromResult<int?>(null);
        try
        {
            var buffer = new byte[4096];
            if (!Native.ReadFile(handle, buffer, (uint)buffer.Length, out var read, IntPtr.Zero) || read == 0)
                return Task.FromResult<int?>(null);
            var text = Encoding.UTF8.GetString(buffer, 0, (int)read);
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("ZoneId=", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(trimmed["ZoneId=".Length..].Trim(), out var zone)) return Task.FromResult<int?>(zone);
            }
            return Task.FromResult<int?>(null);
        }
        finally { Native.CloseHandle(handle); }
    }

    private static bool IsWeb(Uri uri)
        => uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
           || uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);

    private static string Origin(Uri uri)
        => $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.ToLowerInvariant()}:{uri.Port}/";

    private static class Native
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        internal static extern IntPtr CreateFileW(string path, uint desiredAccess, FileShare shareMode, IntPtr securityAttributes,
            uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool WriteFile(IntPtr handle, byte[] buffer, uint count, out uint written, IntPtr overlapped);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReadFile(IntPtr handle, byte[] buffer, uint count, out uint read, IntPtr overlapped);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);
    }
}
