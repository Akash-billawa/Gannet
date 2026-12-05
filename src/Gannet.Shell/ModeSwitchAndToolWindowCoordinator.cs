using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Gannet.Core.Ui;

namespace Gannet.Shell;

/// <summary>
/// Single-flight coordinator for UI mode transitions. Prevents re-entrant
/// overlap, coalesces rapid mode requests so the latest requested mode wins,
/// and resets transition state cleanly if an apply callback throws.
/// </summary>
public sealed class ModeSwitchCoordinator
{
    private DownloadUiMode _pendingMode;
    private bool _hasPending;

    public ModeSwitchCoordinator(DownloadUiMode initialMode = DownloadUiMode.Normal)
    {
        CurrentMode = initialMode;
        _pendingMode = initialMode;
    }

    public DownloadUiMode CurrentMode { get; private set; }

    public bool IsTransitioning { get; private set; }

    public void RequestSwitch(DownloadUiMode requestedMode, Action<DownloadUiMode> applyMode)
    {
        ArgumentNullException.ThrowIfNull(applyMode);

        _pendingMode = requestedMode;
        _hasPending = true;

        if (IsTransitioning)
            return;

        IsTransitioning = true;
        try
        {
            while (_hasPending)
            {
                var nextMode = _pendingMode;
                _hasPending = false;
                applyMode(nextMode);
                CurrentMode = nextMode;
            }
        }
        finally
        {
            _hasPending = false;
            IsTransitioning = false;
        }
    }
}

public interface IToolWindowHandle
{
    bool IsOpen { get; }
    string Title { get; }
    void ActivateAndRestore();
    void Close();
    event EventHandler? Closed;
}

public readonly record struct ToolWindowOpenResult(IToolWindowHandle Handle, bool ActivatedExisting);

public sealed class WpfToolWindowHandle : IToolWindowHandle
{
    private readonly Window _window;
    private EventHandler? _closed;

    public WpfToolWindowHandle(Window window)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _window.Closed += OnWindowClosed;
    }

    public bool IsOpen => _window.IsLoaded;

    public string Title => _window.Title;

    public void ActivateAndRestore()
    {
        if (_window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void Close() => _window.Close();

    public event EventHandler? Closed
    {
        add => _closed += value;
        remove => _closed -= value;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _window.Closed -= OnWindowClosed;
        _closed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Single-instance tool-window registry keyed by tool ID.
/// </summary>
public sealed class ToolWindowRegistry
{
    private sealed record TrackedEntry(IToolWindowHandle Handle, EventHandler ClosedHandler);

    private readonly Dictionary<string, TrackedEntry> _entries = new(StringComparer.Ordinal);

    public int OpenCount => _entries.Count;

    public bool Contains(string toolId) => _entries.ContainsKey(toolId);

    public ToolWindowOpenResult OpenOrActivate(string toolId, Func<IToolWindowHandle> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolId);
        ArgumentNullException.ThrowIfNull(factory);

        if (_entries.TryGetValue(toolId, out var existing))
        {
            if (existing.Handle.IsOpen)
            {
                try
                {
                    existing.Handle.ActivateAndRestore();
                    return new ToolWindowOpenResult(existing.Handle, ActivatedExisting: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                {
                    // Stale or disposed handle: evict and recreate below.
                }
            }

            DetachAndRemove(toolId, existing);
        }

        var created = factory() ?? throw new InvalidOperationException("Tool window factory returned null.");
        EventHandler onClosed = (_, _) => HandleClosed(toolId, created);
        created.Closed += onClosed;
        _entries[toolId] = new TrackedEntry(created, onClosed);
        return new ToolWindowOpenResult(created, ActivatedExisting: false);
    }

    public bool HandleClosed(string toolId, IToolWindowHandle handle)
    {
        if (string.IsNullOrWhiteSpace(toolId) || handle is null)
            return false;

        if (_entries.TryGetValue(toolId, out var current) && ReferenceEquals(current.Handle, handle))
        {
            DetachAndRemove(toolId, current);
            return true;
        }

        return false;
    }

    public void CloseAllOnShutdownOrReset()
    {
        if (_entries.Count == 0)
            return;

        var snapshot = _entries.Values.ToArray();
        _entries.Clear();

        foreach (var entry in snapshot)
        {
            try
            {
                entry.Handle.Closed -= entry.ClosedHandler;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
            }

            try
            {
                entry.Handle.Close();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
            }
        }
    }

    private void DetachAndRemove(string toolId, TrackedEntry entry)
    {
        _entries.Remove(toolId);
        try
        {
            entry.Handle.Closed -= entry.ClosedHandler;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
        }
    }
}
