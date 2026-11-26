using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using ReaDM.Core.NativeToast;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace ReaDM.Shell;

// TASK 0.99 (F29 / AD-F29-04) — REAL direct inbox WinRT toast adapter.
// No Microsoft.WindowsAppSDK, no self-contained payload, no AppxPackage MSBuild
// tasks. All OS interaction is confined here; the Core service holds decisions.
// Default OFF: this class is never constructed/registered while the setting is off.
public sealed class WinRtToastService : IDisposable
{
    private const string _aumid = "ReaDM.DesktopApp";
    private readonly HashSet<string> _knownDownloadIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _tagToDownloadId = new(StringComparer.Ordinal);
    private readonly List<string> _shownTags = new();

    public static bool IsElevated
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
                return Convert.ToInt32(key?.GetValue("EnableLUA", 0)) == 1
                       && Convert.ToInt32(key?.GetValue("ConsentPromptBehaviorAdmin", 5)) == 0;
            }
            catch { return false; }
        }
    }

    public static bool IsSupportedOs => OperatingSystem.IsWindows()
        && Environment.OSVersion.Version >= new Version(10, 0, 17763);

    public bool IsRegistered { get; private set; }
    public HashSet<string> KnownDownloadIds => _knownDownloadIds;
    public IReadOnlyList<string> ShownTags => _shownTags;

    public event EventHandler<string>? Activated;

    // Manual AUMID registration under HKCU (no Start Menu shortcut / COM activator
    // for cold start — disclosed as a CANNOT). Called only after ShouldRegister().
    public bool Register()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + _aumid);
            key.SetValue("DisplayName", "Gannet", RegistryValueKind.String);
            key.SetValue("ShowInActionCenter", 1, RegistryValueKind.DWord);
            using var notify = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\" + _aumid);
            notify.SetValue("ShowInActionCenter", 1, RegistryValueKind.DWord);
            notify.SetValue("Enabled", 1, RegistryValueKind.DWord);
            IsRegistered = true;
            return true;
        }
        catch { IsRegistered = false; return false; }
    }

    public void Unregister()
    {
        IsRegistered = false;
        try
        {
            ToastNotificationManager.History.Clear(_aumid);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\AppUserModelId\" + _aumid, false);
            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\" + _aumid, false);
        }
        catch { /* teardown must never fault the shell */ }
        _shownTags.Clear();
    }

    public bool Show(NativeToastRequest request, string group)
    {
        if (!IsRegistered) return false;
        try
        {
            var tag = NativeToastFacts.BuildTag(request);
            var xml = BuildToastXml(request);
            var toast = new ToastNotification(xml)
            {
                Tag = tag,
                Group = group,
                ExpirationTime = DateTimeOffset.Now.AddMinutes(10)
            };
            toast.Activated += OnToastActivated;
            _tagToDownloadId[tag] = request.DownloadId;
            _knownDownloadIds.Add(request.DownloadId);
            // REAL OS emission through the direct inbox WinRT API.
            ToastNotificationManager.CreateToastNotifier(_aumid).Show(toast);
            _shownTags.Add(tag);
            return true;
        }
        catch { return false; }
    }

    private static XmlDocument BuildToastXml(NativeToastRequest r)
    {
        var xml = new XmlDocument();
        var esc = System.Security.SecurityElement.Escape;
        xml.LoadXml(
            "<toast scenario='reminder'>" +
              "<visual><binding template='ToastGeneric'>" +
                "<text>" + esc(r.Title) + "</text>" +
                "<text>" + esc(r.Message) + "</text>" +
              "</binding></visual>" +
              "<actions>" +
                "<action content='Open in Gannet' arguments='action=focus&amp;downloadId=" +
                  esc(r.DownloadId) + "' activationType='foreground'/>" +
              "</actions>" +
            "</toast>");
        return xml;
    }

    private void OnToastActivated(object? sender, object? e)
    {
        try
        {
            var toast = sender as ToastNotification;
            var tag = toast?.Tag ?? "";
            if (!_tagToDownloadId.TryGetValue(tag, out var downloadId)) return;
            Activated?.Invoke(this, "action=" + NativeToastFacts.ActionFocus + "&downloadId=" + downloadId);
        }
        catch { /* activation must never fault the shell */ }
    }

    public IReadOnlyList<string> ReadbackTags()
    {
        try
        {
            return ToastNotificationManager.History.GetHistory(_aumid)
                .Select(t => t.Tag ?? "")
                .Where(t => t.Length > 0)
                .ToList();
        }
        catch { return Array.Empty<string>(); }
    }

    public void RemoveTag(string tag)
    {
        try { ToastNotificationManager.History.Remove(tag, _aumid); } catch { }
        _shownTags.Remove(tag);
    }

    public bool AumidExistsInRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\AppUserModelId\" + _aumid);
            return key is not null;
        }
        catch { return false; }
    }

    public void ClearHistory()
    {
        try { ToastNotificationManager.History.Clear(_aumid); } catch { }
        _shownTags.Clear();
    }

    public void Dispose()
    {
        Unregister();
        Activated = null;
    }
}
