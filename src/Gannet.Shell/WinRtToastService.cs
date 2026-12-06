using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using Microsoft.Win32;
using Gannet.Core.NativeToast;
using Windows.ApplicationModel.Activation;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Gannet.Shell;

// TASK 0.99 (F29 / AD-F29-04) — REAL direct inbox WinRT toast adapter.
// No Microsoft.WindowsAppSDK, no self-contained payload, no AppxPackage MSBuild
// tasks. All OS interaction is confined here; the Core service holds decisions.
// Default OFF: this class is never constructed/registered while the setting is off.
public sealed class WinRtToastService : IDisposable
{
    private const string _aumid = NativeToastFacts.Aumid;
    private readonly HashSet<string> _knownDownloadIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _tagToDownloadId = new(StringComparer.Ordinal);
    // Root each displayed toast so its Activated handler survives until the
    // user acts on it; otherwise a GC can drop the only event subscription.
    private readonly Dictionary<string, ToastNotification> _activeToasts = new(StringComparer.Ordinal);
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

    // TEST-MODE-ONLY: lets the live smoke record the argument string Windows
    // delivered, so a real click can be distinguished from a body activation.
    public static Action<string>? ActivationProbe;

    // Manual AUMID registration under HKCU. Windows 11 also requires a Start
    // Menu shortcut carrying the same AUMID (the installer creates one) and a
    // process-level explicit AUMID; otherwise toasts are delivered to history
    // but never rendered. Called only after ShouldRegister().
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    public bool Register()
    {
        try
        {
            SetCurrentProcessExplicitAppUserModelID(_aumid);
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
        _activeToasts.Clear();
    }

    public bool Show(NativeToastRequest request, string group)
    {
        if (!IsRegistered) return false;
        try
        {
            PruneExpiredToasts();
            var tag = NativeToastFacts.BuildTag(request);
            var xml = BuildToastXml(request);
            var toast = new ToastNotification(xml)
            {
                Tag = tag,
                Group = group,
                ExpirationTime = DateTimeOffset.Now.AddMinutes(10)
            };
            toast.Activated += OnToastActivated;
            toast.Dismissed += OnToastDismissed;
            toast.Failed += OnToastFailed;
            _tagToDownloadId[tag] = request.DownloadId;
            _activeToasts[tag] = toast;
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
        var id = esc(r.DownloadId) ?? "";
        xml.LoadXml(
            "<toast scenario='reminder'>" +
              "<visual><binding template='ToastGeneric'>" +
                "<text>" + esc(r.Title) + "</text>" +
                "<text>" + esc(r.Message) + "</text>" +
              "</binding></visual>" +
              "<actions>" +
                Action(NativeToastFacts.ActionFocus, "Open in Gannet", id) +
                Action(NativeToastFacts.ActionOpenFile, "Open File", id) +
                Action(NativeToastFacts.ActionOpenFolder, "Open Folder", id) +
                Action(NativeToastFacts.ActionDelete, "Delete", id) +
              "</actions>" +
            "</toast>");
        return xml;
    }

    // Every button carries only a structured action + the stable download id;
    // never a path or a command. Foreground activation is the only mode that
    // works without a COM activator (disclosed).
    private static string Action(string action, string content, string escapedDownloadId)
        => "<action content='" + content + "' arguments='action=" + action + "&amp;downloadId=" +
           escapedDownloadId + "' activationType='foreground'/>";

    // Dismissal/expiry (including the user's X) never fires Activated; drop
    // the rooted toast and its maps so a long-lived shell does not accumulate
    // dead notifications.
    private void OnToastDismissed(ToastNotification sender, ToastDismissedEventArgs args)
        => ForgetToast(sender?.Tag);

    private void OnToastFailed(ToastNotification sender, ToastFailedEventArgs args)
        => ForgetToast(sender?.Tag);

    private void ForgetToast(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return;
        _activeToasts.Remove(tag);
        _tagToDownloadId.Remove(tag);
        _shownTags.Remove(tag);
    }

    private void PruneExpiredToasts()
    {
        if (_activeToasts.Count == 0) return;
        var now = DateTimeOffset.Now;
        foreach (var tag in _activeToasts
                     .Where(kv => kv.Value.ExpirationTime <= now)
                     .Select(kv => kv.Key)
                     .ToList())
        {
            ForgetToast(tag);
        }
    }

    private void OnToastActivated(object? sender, object? e)
    {
        try
        {
            var toast = sender as ToastNotification;
            var tag = toast?.Tag ?? "";
            if (!_tagToDownloadId.TryGetValue(tag, out var downloadId)) return;
            _activeToasts.Remove(tag);
            // The desktop ToastNotification.Activated event supplies
            // Windows.UI.Notifications.ToastActivatedEventArgs (Arguments).
            // The app-model type is only used by packaged foreground launch.
            var arguments =
                (e as Windows.UI.Notifications.ToastActivatedEventArgs)?.Arguments
                ?? (e as ToastNotificationActivatedEventArgs)?.Argument
                ?? "";
            try { ActivationProbe?.Invoke("tag=" + tag + " args=" + arguments); } catch { }
            var parsed = NativeToastFacts.ParseActivation(
                arguments, new HashSet<string>(StringComparer.Ordinal) { downloadId },
                DateTimeOffset.UtcNow);
            if (!parsed.Valid) return;
            Activated?.Invoke(this, arguments);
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
        _activeToasts.Remove(tag);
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
        _activeToasts.Clear();
    }

    public void Dispose()
    {
        Unregister();
        Activated = null;
    }
}
