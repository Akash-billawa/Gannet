using System;
using System.Collections.Generic;
using Gannet.Core.Ui;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class ModeSwitchAndToolWindowTests
{
    private sealed class FakeToolWindowHandle : IToolWindowHandle
    {
        public FakeToolWindowHandle(string title = "Tool")
        {
            Title = title;
        }

        public bool IsOpen { get; set; } = true;
        public string Title { get; }
        public int ActivateCount { get; private set; }
        public int CloseCount { get; private set; }
        public Exception? ThrowOnActivate { get; set; }
        public Exception? ThrowOnClose { get; set; }
        public bool RaiseClosedOnClose { get; set; } = true;

        public event EventHandler? Closed;

        public void ActivateAndRestore()
        {
            if (ThrowOnActivate is not null)
                throw ThrowOnActivate;

            ActivateCount++;
        }

        public void Close()
        {
            CloseCount++;
            if (ThrowOnClose is not null)
                throw ThrowOnClose;

            IsOpen = false;
            if (RaiseClosedOnClose)
                Closed?.Invoke(this, EventArgs.Empty);
        }

        public void RaiseDelayedClosed()
        {
            IsOpen = false;
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    [Fact]
    public void ModeSwitchCoordinator_20RapidAndReentrantToggles_ConvergeWithoutOverlap()
    {
        var coordinator = new ModeSwitchCoordinator(DownloadUiMode.Normal);
        var appliedModes = new List<DownloadUiMode>();
        var activeApplyDepth = 0;
        var maxObservedDepth = 0;
        var reentered = false;

        void Apply(DownloadUiMode mode)
        {
            activeApplyDepth++;
            if (activeApplyDepth > maxObservedDepth)
                maxObservedDepth = activeApplyDepth;

            try
            {
                appliedModes.Add(mode);

                if (!reentered && mode == DownloadUiMode.Torrent)
                {
                    reentered = true;
                    coordinator.RequestSwitch(DownloadUiMode.Normal, Apply);
                    coordinator.RequestSwitch(DownloadUiMode.Torrent, Apply);
                    coordinator.RequestSwitch(DownloadUiMode.Normal, Apply);
                }
            }
            finally
            {
                activeApplyDepth--;
            }
        }

        DownloadUiMode lastRequested = DownloadUiMode.Normal;
        for (var i = 0; i < 20; i++)
        {
            lastRequested = i % 2 == 0 ? DownloadUiMode.Torrent : DownloadUiMode.Normal;
            coordinator.RequestSwitch(lastRequested, Apply);
        }

        Assert.True(reentered);
        Assert.Equal(1, maxObservedDepth);
        Assert.False(coordinator.IsTransitioning);
        Assert.Equal(DownloadUiMode.Normal, lastRequested);
        Assert.Equal(DownloadUiMode.Normal, coordinator.CurrentMode);
        Assert.Equal(DownloadUiMode.Normal, appliedModes[^1]);

        coordinator.RequestSwitch(DownloadUiMode.Torrent, Apply);
        Assert.Equal(DownloadUiMode.Torrent, coordinator.CurrentMode);
        Assert.Equal(DownloadUiMode.Torrent, appliedModes[^1]);
    }

    [Fact]
    public void ModeSwitchCoordinator_WhenApplyThrows_RecoversCleanlyForNextSwitch()
    {
        var coordinator = new ModeSwitchCoordinator(DownloadUiMode.Normal);

        Assert.Throws<InvalidOperationException>(() =>
            coordinator.RequestSwitch(DownloadUiMode.Torrent, _ => throw new InvalidOperationException("boom")));

        Assert.False(coordinator.IsTransitioning);
        Assert.Equal(DownloadUiMode.Normal, coordinator.CurrentMode);

        var applied = new List<DownloadUiMode>();
        coordinator.RequestSwitch(DownloadUiMode.Torrent, applied.Add);

        Assert.False(coordinator.IsTransitioning);
        Assert.Equal(DownloadUiMode.Torrent, coordinator.CurrentMode);
        Assert.Equal(new[] { DownloadUiMode.Torrent }, applied);
    }

    [Fact]
    public void OpenOrActivate_RepeatedForSameToolId_ActivatesExistingAndInvokesFactoryOnce()
    {
        var registry = new ToolWindowRegistry();
        var created = new List<FakeToolWindowHandle>();

        FakeToolWindowHandle Factory()
        {
            var handle = new FakeToolWindowHandle("VPN Guard");
            created.Add(handle);
            return handle;
        }

        var first = registry.OpenOrActivate("vpn-guard", Factory);
        var second = registry.OpenOrActivate("vpn-guard", Factory);
        var third = registry.OpenOrActivate("vpn-guard", Factory);

        Assert.False(first.ActivatedExisting);
        Assert.True(second.ActivatedExisting);
        Assert.True(third.ActivatedExisting);
        Assert.Single(created);
        Assert.Same(created[0], first.Handle);
        Assert.Same(created[0], second.Handle);
        Assert.Same(created[0], third.Handle);
        Assert.Equal(2, created[0].ActivateCount);
        Assert.Equal(1, registry.OpenCount);
    }

    [Fact]
    public void OpenOrActivate_AfterClose_ReopensCleanNewInstance()
    {
        var registry = new ToolWindowRegistry();
        var created = new List<FakeToolWindowHandle>();

        FakeToolWindowHandle Factory()
        {
            var handle = new FakeToolWindowHandle($"Panel-{created.Count + 1}");
            created.Add(handle);
            return handle;
        }

        var first = registry.OpenOrActivate("vpn-guard", Factory);
        Assert.Equal(1, registry.OpenCount);

        created[0].Close();
        Assert.Equal(0, registry.OpenCount);
        Assert.False(registry.Contains("vpn-guard"));

        var second = registry.OpenOrActivate("vpn-guard", Factory);
        Assert.False(second.ActivatedExisting);
        Assert.Equal(2, created.Count);
        Assert.NotSame(first.Handle, second.Handle);
        Assert.Equal(1, registry.OpenCount);
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(ObjectDisposedException))]
    public void OpenOrActivate_StaleOrDisposedHandleOnActivate_EvictsAndRecreates(Type exceptionType)
    {
        var registry = new ToolWindowRegistry();
        var created = new List<FakeToolWindowHandle>();

        FakeToolWindowHandle Factory()
        {
            var handle = new FakeToolWindowHandle($"Panel-{created.Count + 1}");
            created.Add(handle);
            return handle;
        }

        registry.OpenOrActivate("vpn-guard", Factory);
        created[0].ThrowOnActivate = exceptionType == typeof(ObjectDisposedException)
            ? new ObjectDisposedException("FakeWindow")
            : new InvalidOperationException("Window is closing.");

        var reopened = registry.OpenOrActivate("vpn-guard", Factory);

        Assert.False(reopened.ActivatedExisting);
        Assert.Equal(2, created.Count);
        Assert.Same(created[1], reopened.Handle);
        Assert.Equal(1, registry.OpenCount);

        var activated = registry.OpenOrActivate("vpn-guard", Factory);
        Assert.True(activated.ActivatedExisting);
        Assert.Equal(2, created.Count);
        Assert.Equal(1, created[1].ActivateCount);
    }

    [Fact]
    public void HandleClosed_DelayedCloseFromPreviousInstance_DoesNotEvictNewerInstance()
    {
        var registry = new ToolWindowRegistry();
        var created = new List<FakeToolWindowHandle>();

        FakeToolWindowHandle Factory()
        {
            var handle = new FakeToolWindowHandle($"Panel-{created.Count + 1}");
            created.Add(handle);
            return handle;
        }

        registry.OpenOrActivate("test-tool", Factory);
        var first = created[0];
        first.RaiseClosedOnClose = false;
        first.Close();

        var secondResult = registry.OpenOrActivate("test-tool", Factory);
        var second = created[1];
        Assert.False(secondResult.ActivatedExisting);
        Assert.NotSame(first, second);

        // Delayed Closed event arrives for the evicted first instance.
        var removedStale = registry.HandleClosed("test-tool", first);
        first.RaiseDelayedClosed();

        Assert.False(removedStale);
        Assert.True(registry.Contains("test-tool"));
        Assert.Equal(1, registry.OpenCount);

        // Opening again must activate the newer second instance, not create a third.
        var reactivated = registry.OpenOrActivate("test-tool", Factory);
        Assert.True(reactivated.ActivatedExisting);
        Assert.Same(second, reactivated.Handle);
        Assert.Equal(2, created.Count);
        Assert.Equal(1, second.ActivateCount);
    }

    [Fact]
    public void CloseAllOnShutdownOrReset_AlreadyDisposedHandles_ClearsSafelyWithZeroExceptions()
    {
        var registry = new ToolWindowRegistry();
        var disposedOnClose = new FakeToolWindowHandle("Disposed")
        {
            ThrowOnClose = new ObjectDisposedException("DisposedWindow")
        };
        var invalidOpOnClose = new FakeToolWindowHandle("Closing")
        {
            ThrowOnClose = new InvalidOperationException("Already closing")
        };
        var healthy = new FakeToolWindowHandle("Healthy");

        registry.OpenOrActivate("tool-1", () => disposedOnClose);
        registry.OpenOrActivate("tool-2", () => invalidOpOnClose);
        registry.OpenOrActivate("tool-3", () => healthy);

        var ex = Record.Exception(() => registry.CloseAllOnShutdownOrReset());

        Assert.Null(ex);
        Assert.Equal(0, registry.OpenCount);
        Assert.Equal(1, disposedOnClose.CloseCount);
        Assert.Equal(1, invalidOpOnClose.CloseCount);
        Assert.Equal(1, healthy.CloseCount);
        Assert.False(healthy.IsOpen);
    }
}
