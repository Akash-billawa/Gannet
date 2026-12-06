using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Gannet.Installer
{
    internal static class Shortcut
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr pointerValue;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        private static readonly PropertyKey PkeyAppUserModelId = new()
        {
            fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
            pid = 5
        };

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHGetPropertyStoreFromParsingName(
            string path, IntPtr pbc, int flags, [In] ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        private static readonly Guid IidPropertyStore = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");

        // `aumid` is required on the app shortcuts so Windows can associate the
        // Win32 toast identity with a Start Menu entry. It is deliberately not
        // set on the Uninstall shortcut.
        public static void Create(string target, string workDir, string description, string lnkPath,
                                  string iconPath = null, string aumid = null)
        {
            var sl = (IShellLinkW)new ShellLink();
            sl.SetPath(target);
            sl.SetWorkingDirectory(workDir);
            sl.SetDescription(description ?? "");
            if (!string.IsNullOrEmpty(iconPath))
            {
                sl.SetIconLocation(iconPath, 0);
            }
            else
            {
                sl.SetIconLocation(target, 0);
            }
            var pf = (IPersistFile)sl;
            pf.Save(lnkPath, false);
            if (!string.IsNullOrEmpty(aumid))
            {
                SetAppUserModelId(sl, aumid);
                pf.Save(lnkPath, false);
            }
        }

        // The ShellLink COM object implements IPropertyStore. Setting the AUMID
        // through that store (before Save) is the supported way to stamp a .lnk;
        // opening the saved file through SHGetPropertyStoreFromParsingName can
        // return a store whose SetValue is silently discarded.
        private static void SetAppUserModelId(IShellLinkW link, string aumid)
        {
            var store = (IPropertyStore)link;
            var key = PkeyAppUserModelId;
            var value = new PropVariant
            {
                vt = 31, /* VT_LPWSTR */
                pointerValue = Marshal.StringToCoTaskMemUni(aumid)
            };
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
                // `store` is the same RCW as the ShellLink; releasing it here
                // would separate the link before IPersistFile.Save.
            }
        }

        internal static string ReadAppUserModelId(string lnkPath)
        {
            var iid = IidPropertyStore;
            SHGetPropertyStoreFromParsingName(lnkPath, IntPtr.Zero, 0, ref iid, out var store);
            var key = PkeyAppUserModelId;
            var value = new PropVariant();
            try
            {
                var hr = store.GetValue(ref key, ref value);
                if (hr != 0 || value.vt != 31) return "";
                return Marshal.PtrToStringUni(value.pointerValue) ?? "";
            }
            finally
            {
                if (value.vt != 0) PropVariantClear(ref value);
                Marshal.ReleaseComObject(store);
            }
        }
    }
}
