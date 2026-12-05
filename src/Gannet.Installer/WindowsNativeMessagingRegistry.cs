#nullable enable
using System;
using Microsoft.Win32;
using Gannet.Core.Networking;

namespace Gannet.Installer;

internal sealed class WindowsNativeMessagingRegistry : INativeMessagingRegistry
{
    public string? GetDefaultValue(string keyPath)
    {
        if (string.IsNullOrEmpty(keyPath))
            return null;
        using var k = Registry.CurrentUser.OpenSubKey(keyPath);
        return k is null ? null : Convert.ToString(k.GetValue(null));
    }

    public void SetDefaultValue(string keyPath, string value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        k.SetValue(null, value);
    }

    public bool KeyExists(string keyPath)
    {
        if (string.IsNullOrEmpty(keyPath))
            return false;
        using var k = Registry.CurrentUser.OpenSubKey(keyPath);
        return k is not null;
    }

    public void DeleteKeyTree(string keyPath)
    {
        if (string.IsNullOrEmpty(keyPath))
            return;
        Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
    }
}
