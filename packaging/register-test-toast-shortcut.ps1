# Registers (or removes) a per-user Start Menu shortcut for a DEBUG/TEST Gannet
# shell so Windows 11 renders its toasts. The end-user installer creates the
# same association for the installed app; this script is for the unpackaged
# debug exe used by smoke runs.
#
#   powershell -ExecutionPolicy Bypass -File packaging\register-test-toast-shortcut.ps1
#   powershell -ExecutionPolicy Bypass -File packaging\register-test-toast-shortcut.ps1 -Remove
#
# The shortcut target may be overridden with -Exe, e.g. a published test build.

param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\Gannet.Shell\bin\Debug\net10.0-windows10.0.19041.0\Gannet.Shell.exe'),
    [string]$Name = 'Gannet (Test)',
    [switch]$Remove
)

$ErrorActionPreference = 'Stop'
$startMenu = [Environment]::GetFolderPath('Programs')
$lnk = Join-Path $startMenu ($Name + '.lnk')

if ($Remove) {
    if (Test-Path $lnk) { Remove-Item $lnk -Force }
    Write-Output ('Removed: ' + $lnk)
    exit 0
}

if (-not (Test-Path $Exe)) { throw "Gannet shell not found at $Exe - build Debug first or pass -Exe" }
$Exe = (Resolve-Path $Exe).Path

$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($lnk)
$shortcut.TargetPath = $Exe
$shortcut.WorkingDirectory = Split-Path $Exe -Parent
$shortcut.Description = 'Gannet test build (toast AUMID association)'
$shortcut.Save()
# WScript.Shell holds the .lnk open; release it before the property store saves.
[Runtime.InteropServices.Marshal]::ReleaseComObject($shortcut) | Out-Null
[Runtime.InteropServices.Marshal]::ReleaseComObject($shell) | Out-Null
[GC]::Collect()
[GC]::WaitForPendingFinalizers()

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public static class GannetToastShortcut
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pointerValue;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    private static readonly PROPERTYKEY Key = new PROPERTYKEY
    {
        fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        pid = 5
    };

    // Load the .lnk through the ShellLink COM object, stamp the property on its
    // own IPropertyStore, then Save. SHGetPropertyStoreFromParsingName can
    // return a store whose SetValue is silently discarded.
    public static void Set(string path, string aumid)
    {
        var link = new ShellLink();
        var file = (IPersistFile)link;
        file.Load(path, 2 /* STGM_READWRITE */);
        var store = (IPropertyStore)link;
        var key = Key;
        var value = new PROPVARIANT { vt = 31, pointerValue = Marshal.StringToCoTaskMemUni(aumid) };
        try
        {
            var hr = store.SetValue(ref key, ref value);
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);
            hr = store.Commit();
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(value.pointerValue);
        }
        file.Save(path, false);
    }

    public static string Get(string path)
    {
        var link = new ShellLink();
        var file = (IPersistFile)link;
        file.Load(path, 0);
        var store = (IPropertyStore)link;
        var key = Key;
        var value = new PROPVARIANT();
        var hr = store.GetValue(ref key, ref value);
        if (hr != 0 || value.vt != 31) return "";
        return Marshal.PtrToStringUni(value.pointerValue);
    }
}
'@

[GannetToastShortcut]::Set($lnk, 'Gannet.DesktopApp')
$readback = [GannetToastShortcut]::Get($lnk)
if ($readback -ne 'Gannet.DesktopApp') { throw "AUMID was not persisted on $lnk (readback: '$readback')" }

Write-Output ('Shortcut: ' + $lnk)
Write-Output ('Target:   ' + $Exe)
Write-Output ('AUMID:    ' + $readback)
