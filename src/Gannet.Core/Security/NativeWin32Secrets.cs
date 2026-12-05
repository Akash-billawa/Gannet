using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.2 System32-pinned Win32 bindings for Credential Manager and DPAPI.
/// Every declaration carries DefaultDllImportSearchPaths so a planted DLL in
/// the working directory can never be loaded (REQ-SEC-013).
/// All buffers are marshalled manually as raw IntPtr with explicitly matching
/// allocators: CredFree for Credential Manager, Marshal.FreeHGlobal for caller
/// buffers, LocalFree for DPAPI output. This avoids CLR struct-marshalling
/// corruption on the DATA_BLOB out parameter.
/// </summary>
internal static class NativeWin32Secrets
{
    internal const uint CredTypeGeneric = 1;
    internal const uint CredPersistLocalMachine = 2;
    internal const uint CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct FILETIME { internal uint Low; internal uint High; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct CREDENTIALW
    {
        internal uint Flags;
        internal uint Type;
        internal IntPtr TargetName;
        internal IntPtr Comment;
        internal FILETIME LastWritten;
        internal uint CredentialBlobSize;
        internal IntPtr CredentialBlob;
        internal uint Persist;
        internal uint AttributeCount;
        internal IntPtr Attributes;
        internal IntPtr TargetAlias;
        internal IntPtr UserName;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DATA_BLOB
    {
        internal uint cbData;
        internal IntPtr pbData;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredWriteW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CredWrite(ref CREDENTIALW credential, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredReadW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CredRead(string targetName, uint type, uint flags, out IntPtr credential);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredDeleteW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CredDelete(string targetName, uint type, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredEnumerateW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CredEnumerate(string? filter, uint flags, out int count, out IntPtr array);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern void CredFree(IntPtr buffer);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr LocalFree(IntPtr hMem);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("crypt32.dll", EntryPoint = "CryptProtectData", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectDataNative(IntPtr pDataIn,
        [MarshalAs(UnmanagedType.LPWStr)] string? description,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags, IntPtr pDataOut);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("crypt32.dll", EntryPoint = "CryptUnprotectData", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectDataNative(IntPtr pDataIn, IntPtr description,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags, IntPtr pDataOut);

    internal static byte[] Protect(byte[] plaintext, byte[] entropy)
    {
        var input = AllocBlob(plaintext);
        var ent = AllocBlob(entropy);
        var output = AllocEmptyBlob();
        try
        {
            if (!CryptProtectDataNative(input, "Gannet.DpapiVault.v1", ent, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, output))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            return ReadOutputBlob(output);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            FreeInputBlob(input);
            FreeInputBlob(ent);
            FreeOutputBlob(output);
        }
    }

    internal static byte[] Unprotect(byte[] ciphertext, byte[] entropy)
    {
        var input = AllocBlob(ciphertext);
        var ent = AllocBlob(entropy);
        var output = AllocEmptyBlob();
        try
        {
            if (!CryptUnprotectDataNative(input, IntPtr.Zero, ent, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, output))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            return ReadOutputBlob(output);
        }
        finally
        {
            FreeInputBlob(input);
            FreeInputBlob(ent);
            FreeOutputBlob(output);
        }
    }

    private static IntPtr AllocBlob(byte[] bytes)
    {
        var dataPtr = Marshal.AllocHGlobal(bytes.Length == 0 ? 1 : bytes.Length);
        Marshal.Copy(bytes, 0, dataPtr, bytes.Length);
        var blobPtr = Marshal.AllocHGlobal(Marshal.SizeOf<DATA_BLOB>());
        Marshal.StructureToPtr(new DATA_BLOB { cbData = (uint)bytes.Length, pbData = dataPtr }, blobPtr, false);
        return blobPtr;
    }

    private static IntPtr AllocEmptyBlob()
    {
        var blobPtr = Marshal.AllocHGlobal(Marshal.SizeOf<DATA_BLOB>());
        Marshal.StructureToPtr(new DATA_BLOB { cbData = 0, pbData = IntPtr.Zero }, blobPtr, false);
        return blobPtr;
    }

    private static byte[] ReadOutputBlob(IntPtr blobPtr)
    {
        var blob = Marshal.PtrToStructure<DATA_BLOB>(blobPtr);
        return blob.cbData > 0 && blob.pbData != IntPtr.Zero
            ? BlobCopy.Copy(blob.pbData, (int)blob.cbData)
            : Array.Empty<byte>();
    }

    private static void ZeroUnmanaged(IntPtr ptr, uint length)
    {
        if (ptr == IntPtr.Zero || length == 0) return;
        var zeroes = new byte[(int)Math.Min(length, int.MaxValue)];
        Marshal.Copy(zeroes, 0, ptr, zeroes.Length);
        CryptographicOperations.ZeroMemory(zeroes);
    }

    private static void FreeInputBlob(IntPtr blobPtr)
    {
        var blob = Marshal.PtrToStructure<DATA_BLOB>(blobPtr);
        if (blob.pbData != IntPtr.Zero)
        {
            // WP-1.3 audit: scrub the unmanaged plaintext/entropy buffer BEFORE releasing it.
            ZeroUnmanaged(blob.pbData, blob.cbData);
            Marshal.FreeHGlobal(blob.pbData);
        }
        Marshal.FreeHGlobal(blobPtr);
    }

    private static void FreeOutputBlob(IntPtr blobPtr)
    {
        var blob = Marshal.PtrToStructure<DATA_BLOB>(blobPtr);
        if (blob.pbData != IntPtr.Zero)
        {
            // WP-1.3 audit: scrub decrypted/ciphertext output bytes BEFORE LocalFree.
            ZeroUnmanaged(blob.pbData, blob.cbData);
            LocalFree(blob.pbData);
        }
        Marshal.FreeHGlobal(blobPtr);
    }
}

internal static class BlobCopy
{
    internal static byte[] Copy(IntPtr ptr, int length)
    {
        var result = new byte[length];
        if (length > 0) Marshal.Copy(ptr, result, 0, length);
        return result;
    }
}
