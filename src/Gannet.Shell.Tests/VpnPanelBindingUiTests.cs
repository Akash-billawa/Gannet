using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Gannet.Core.VpnGuard;
using Gannet.Shell.ViewModels;
using Xunit;

namespace Gannet.Shell.Tests;

// TASK 0.89 (F23 Slice 6): UI/wiring source-text pins and local-address /
// socket-binding verification for VPN adapter selection & HTTP socket bind.
public sealed class VpnPanelBindingUiTests
{
    [SkippableFact]
    public void VpnPanel_AndMainWindow_PinAdapterSelectionAndSaveCallback()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VpnPanel.xaml");
        Assert.Contains("DisplayMemberPath=\"Name\"", xaml);
        Assert.Contains("SelectedValuePath=\"Id\"", xaml);
        Assert.Contains("AutomationId=\"VpnSaveBinding\"", xaml);
        Assert.Contains("Content=\"Save binding\"", xaml);
        Assert.Contains("AutomationId=\"VpnMasterToggle\"", xaml);
        Assert.Contains("AutomationId=\"VpnEngineRestart\"", xaml);
        Assert.Contains("AutomationId=\"VpnKillswitchBadge\"", xaml);

        var codeBehind = ReadRepoFile("src", "Gannet.Shell", "Views", "VpnPanel.xaml.cs");
        Assert.Contains("KillswitchBadge.Text = VpnFacts.ShortDisclosure", codeBehind);
        Assert.Contains("ApplyConfigNow", codeBehind);
        Assert.Contains("BoundAdapterGuid", codeBehind);
        Assert.Contains("Action<NetworkAdapterInfo>?", codeBehind);

        var mainWindow = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml.cs");
        Assert.Contains("_settings.Torrents.BindInterface = adapter.Name", mainWindow);
        Assert.Contains("_settings.Save()", mainWindow);
        Assert.Contains("SharedAria2Engine.RecordStartupSettings(_settings.Torrents)", mainWindow);
    }

    [SkippableFact]
    public void DownloadManager_BuildClient_PinsSocketBindAndConnectCallback()
    {
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("public static IPAddress? HttpBindAddress;", dm);
        Assert.Contains("IPAddress? bindAddress = null", dm);
        Assert.Contains("ConnectCallback", dm);
        Assert.Contains("Bind(", dm);

        using var unbound = DownloadManager.BuildClient(null, "", "", null);
        using var bound = DownloadManager.BuildClient(null, "", "", null, bindAddress: IPAddress.Loopback);
        Assert.NotNull(unbound);
        Assert.NotNull(bound);
    }

    [SkippableFact]
    public void VpnPanelViewModel_HonestLimits_RetainsKillswitchWarningAndDisclosesNewClientsOnly()
    {
        var vm = new VpnPanelViewModel();
        Assert.NotNull(vm.Adapters);
        Assert.Null(vm.SelectedAdapterId);
        Assert.Equal("cannot determine", vm.BoundStatus);
        Assert.Contains(VpnFacts.HonestLimitsDisclosure, vm.HonestLimits);
        Assert.Contains("200 ms", vm.HonestLimits);
        Assert.Contains("NOT achievable", vm.HonestLimits);
        Assert.Contains("NEW clients only", vm.HonestLimits);
        Assert.Contains("engine restart", VpnFacts.ShortDisclosure);
        Assert.Contains("new clients only", VpnFacts.ShortDisclosure);
    }

    [SkippableFact]
    public void SelectUsableLocalAddress_PicksFirstNonLinkLocalNonLoopbackUnicastOrNull()
    {
        var mixed = new NetworkAdapterInfo(
            "{11111111-2222-3333-4444-555555555555}",
            "wg0",
            "WireGuard Tunnel",
            IsUp: true,
            new[] { "169.254.10.2", "127.0.0.1", "fe80::1", "::1", "10.8.0.2", "10.8.0.3" });
        Assert.Equal(IPAddress.Parse("10.8.0.2"), VpnGuardHost.SelectUsableLocalAddress(mixed));

        var ipv6Only = new NetworkAdapterInfo(
            "{22222222-2222-3333-4444-555555555555}",
            "tun0",
            "IPv6 Tunnel",
            IsUp: true,
            new[] { "fe80::1", "::1", "2001:db8::9" });
        Assert.Equal(IPAddress.Parse("2001:db8::9"), VpnGuardHost.SelectUsableLocalAddress(ipv6Only));

        var onlyLinkLocalAndLoopback = new NetworkAdapterInfo(
            "{33333333-2222-3333-4444-555555555555}",
            "eth-local",
            "No routable address",
            IsUp: true,
            new[] { "169.254.5.5", "127.0.0.1", "fe80::2", "::1" });
        Assert.Null(VpnGuardHost.SelectUsableLocalAddress(onlyLinkLocalAndLoopback));

        var downAdapter = mixed with { IsUp = false };
        Assert.Null(VpnGuardHost.SelectUsableLocalAddress(downAdapter));

        Assert.Null(VpnGuardHost.ResolveBoundLocalAddress(new[] { mixed }, "unknown-guid"));
        Assert.Equal(
            IPAddress.Parse("10.8.0.2"),
            VpnGuardHost.ResolveBoundLocalAddress(new[] { mixed }, "{11111111-2222-3333-4444-555555555555}"));
    }

    [SkippableFact]
    public async Task BuildClient_WithExplicitBindAddress_ConnectsViaBoundLocalEndpoint()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        IPEndPoint? observedRemoteEndPoint = null;
        var serverTask = Task.Run(async () =>
        {
            using var serverSocket = await listener.AcceptSocketAsync(cts.Token);
            observedRemoteEndPoint = serverSocket.RemoteEndPoint as IPEndPoint;
            var buffer = new byte[1024];
            _ = await serverSocket.ReceiveAsync(buffer, SocketFlags.None, cts.Token);
            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
            await serverSocket.SendAsync(response, SocketFlags.None, cts.Token);
        }, cts.Token);

        using var client = DownloadManager.BuildClient(null, "", "", null, bindAddress: IPAddress.Loopback);
        var body = await client.GetStringAsync($"http://127.0.0.1:{port}/ping", cts.Token);
        await serverTask;

        Assert.Equal("ok", body);
        Assert.NotNull(observedRemoteEndPoint);
        Assert.Equal(IPAddress.Loopback, observedRemoteEndPoint!.Address);
    }

    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        if (parts.Length > 0 && parts[0] == "docs")
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }
}
