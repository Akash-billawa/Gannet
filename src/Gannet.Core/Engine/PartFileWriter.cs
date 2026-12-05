using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.Engine;

public interface IPartFileWriter : IAsyncDisposable
{
    PreFlightDiskCheckResult CheckDiskAndFilesystem(string destinationDirectory, long expectedTotalBytes, long alreadyWrittenBytes = 0);
    Task OpenAsync(string allowedRootDir, string partFilePath, long expectedTotalBytes, bool enableSparseIfLarge = false, CancellationToken ct = default);
    ValueTask WriteSegmentAsync(Guid downloadId, int segmentIndex, long fileOffset, ReadOnlyMemory<byte> data,
        string? entityTag, bool forceCheckpoint = false, CancellationToken ct = default);
    Task FlushAllAsync(CancellationToken ct = default);
    long CurrentPhysicalLength { get; }
    Task<byte[]> ReadAtAsync(long fileOffset, int length, CancellationToken ct = default);
}

/// <summary>
/// WP-2.1 direct-offset .rdmpart writer (REQ-ENG-006/014, ADR-004). All segment
/// workers write into ONE file via RandomAccess at 64-bit offsets: no per-segment
/// temp files, no merge copy, no 2x disk. Physical bytes lead journaled offsets.
/// </summary>
public sealed class PartFileWriter : IPartFileWriter
{
    private const long Fat32MaxFileBytes = 4_294_967_295L;
    private const uint FsctlSetSparse = 0x000900C4;

    private readonly ISafeFileGuard _guard;
    private readonly ICheckpointJournal _journal;
    private readonly Func<string, string>? _driveFormatProvider;
    private readonly Func<string, long>? _freeSpaceProvider;
    private FileStream? _stream;
    private SafeFileHandle? _handle;
    private long _expectedTotalBytes;
    private readonly object _gate = new();
    private readonly Dictionary<(Guid DownloadId, int SegmentIndex), IncrementalHash> _hashes = new();

    public PartFileWriter(ISafeFileGuard guard, ICheckpointJournal journal,
        Func<string, string>? driveFormatProvider = null, Func<string, long>? freeSpaceProvider = null)
    {
        _guard = guard;
        _journal = journal;
        _driveFormatProvider = driveFormatProvider;
        _freeSpaceProvider = freeSpaceProvider;
    }

    public long CurrentPhysicalLength
    {
        get { lock (_gate) return _handle is null ? 0 : RandomAccess.GetLength(_handle); }
    }

    public PreFlightDiskCheckResult CheckDiskAndFilesystem(string destinationDirectory, long expectedTotalBytes, long alreadyWrittenBytes = 0)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(destinationDirectory)) ?? destinationDirectory;
        string format;
        long available;
        try
        {
            format = _driveFormatProvider?.Invoke(root) ?? new DriveInfo(root).DriveFormat;
            available = _freeSpaceProvider?.Invoke(root) ?? new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or DriveNotFoundException)
        {
            return new PreFlightDiskCheckResult(false, false, 0, null, "Drive information unavailable.");
        }

        if (expectedTotalBytes > Fat32MaxFileBytes && format.Equals("FAT32", StringComparison.OrdinalIgnoreCase))
            return new PreFlightDiskCheckResult(true, false, 0, format,
                "The destination filesystem is FAT32, which cannot hold files larger than 4 GiB.");

        var required = Math.Max(0, expectedTotalBytes - Math.Max(0, alreadyWrittenBytes))
                       + Gannet.Core.Security.ResourceLimitsPolicy.Default.MinFreeDiskFloorBytes;
        if (available < required)
            return new PreFlightDiskCheckResult(false, true, required - available, format,
                $"Insufficient free disk space: {required - available:N0} bytes more are required.");

        return new PreFlightDiskCheckResult(false, false, 0, format, null);
    }

    public Task OpenAsync(string allowedRootDir, string partFilePath, long expectedTotalBytes,
        bool enableSparseIfLarge = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var validated = _guard.ValidatePathWithinRoot(allowedRootDir, partFilePath);
        _expectedTotalBytes = expectedTotalBytes;
        var stream = _guard.OpenSafeFileStream(allowedRootDir, validated, FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous);
        var handle = stream.SafeFileHandle;
        if (handle is null || handle.IsInvalid) { stream.Dispose(); throw new SecurityException("Could not open .rdmpart handle."); }

        if (OperatingSystem.IsWindows() && (enableSparseIfLarge || expectedTotalBytes > int.MaxValue))
        {
            var ok = Native.DeviceIoControl(handle.DangerousGetHandle(), FsctlSetSparse,
                IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
            if (!ok && expectedTotalBytes > int.MaxValue)
            {
                // Sparse is an optimization on NTFS; failing it must not corrupt correctness.
            }
        }
        lock (_gate) { _stream = stream; _handle = handle; }
        return Task.CompletedTask;
    }

    public async ValueTask WriteSegmentAsync(Guid downloadId, int segmentIndex, long fileOffset,
        ReadOnlyMemory<byte> data, string? entityTag, bool forceCheckpoint = false, CancellationToken ct = default)
    {
        if (fileOffset < 0) throw new ArgumentOutOfRangeException(nameof(fileOffset));
        if (_expectedTotalBytes > 0 && fileOffset + data.Length > _expectedTotalBytes)
            throw new ArgumentOutOfRangeException(nameof(fileOffset), "Write exceeds expected total length.");
        SafeFileHandle handle;
        lock (_gate) { handle = _handle ?? throw new InvalidOperationException("PartFileWriter is not open."); }

        // 1) physical write first
        await RandomAccess.WriteAsync(handle, data, fileOffset, ct).ConfigureAwait(false);
        // 2) force physical disk lead before a forced checkpoint
        if (forceCheckpoint) RandomAccess.FlushToDisk(handle);
        // 3) hash the bytes that are now durable, then journal offset +
        //    representation identity + content hash together. A persisted
        //    offset without a matching content hash is never trustworthy.
        string? contentHash;
        lock (_gate)
        {
            var key = (downloadId, segmentIndex);
            if (fileOffset == 0 || !_hashes.TryGetValue(key, out var hash))
            {
                if (_hashes.TryGetValue(key, out var prior)) prior.Dispose();
                hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                _hashes[key] = hash;
            }
            hash.AppendData(data.Span);
            contentHash = Convert.ToHexString(hash.GetCurrentHash());
        }
        await _journal.RecordPostWriteAsync(downloadId, segmentIndex, fileOffset + data.Length,
            entityTag, contentHash, forceCheckpoint, ct).ConfigureAwait(false);
    }

    public async Task<byte[]> ReadAtAsync(long fileOffset, int length, CancellationToken ct = default)
    {
        SafeFileHandle handle;
        lock (_gate) { handle = _handle ?? throw new InvalidOperationException("PartFileWriter is not open."); }
        var buffer = new byte[length];
        var read = await RandomAccess.ReadAsync(handle, buffer.AsMemory(), fileOffset, ct).ConfigureAwait(false);
        return buffer.AsMemory(0, read).ToArray();
    }

    public async Task FlushAllAsync(CancellationToken ct = default)
    {
        SafeFileHandle handle;
        lock (_gate) { handle = _handle ?? throw new InvalidOperationException("PartFileWriter is not open."); }
        RandomAccess.FlushToDisk(handle);
        await _journal.FlushPendingAsync(ct).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _handle = null;
            var stream = _stream;
            _stream = null;
            stream?.Dispose();
            foreach (var hash in _hashes.Values) hash.Dispose();
            _hashes.Clear();
        }
        return ValueTask.CompletedTask;
    }

    private static class Native
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeviceIoControl(IntPtr deviceHandle, uint ioControlCode,
            IntPtr inBuffer, uint inBufferSize, IntPtr outBuffer, uint outBufferSize,
            out uint bytesReturned, IntPtr overlapped);
    }
}
