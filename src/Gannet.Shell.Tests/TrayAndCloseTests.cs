using System;
using System.Runtime.InteropServices;
using System.Text.Json;
using Xunit;

namespace Gannet.Shell.Tests;

public class TrayAndCloseTests
{
    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr hMenu);

    [Fact]
    public void AppSettings_CloseToTray_DefaultsToTrue()
    {
        var settings = new AppSettings();
        Assert.True(settings.CloseToTray);
    }

    [Fact]
    public void AppSettings_DeserializeAndMigrate_MigratesLegacyFalseOnce_AndRespectsExplicitOptOut()
    {
        var migrated = AppSettings.DeserializeAndMigrate("""{ "CloseToTray": false }""", out var needsSave);
        Assert.True(needsSave);
        Assert.True(migrated.CloseToTray);
        Assert.True(migrated.CloseToTrayDefaultMigrated);

        migrated.CloseToTray = false;
        var savedJson = JsonSerializer.Serialize(migrated);
        var explicitOptOut = AppSettings.DeserializeAndMigrate(savedJson, out var needsSaveAgain);
        Assert.False(needsSaveAgain);
        Assert.False(explicitOptOut.CloseToTray);
        Assert.True(explicitOptOut.CloseToTrayDefaultMigrated);
    }

    [Fact]
    public void TrayIconImage_CreateHIcon_ReturnsValidNonZeroHandle()
    {
        var darkIcon = TrayIconService.TrayIconImage.CreateHIcon(lightTheme: false);
        Assert.NotEqual(IntPtr.Zero, darkIcon);
        Assert.True(TrayIconService.DestroyIcon(darkIcon));

        var lightIcon = TrayIconService.TrayIconImage.CreateHIcon(lightTheme: true);
        Assert.NotEqual(IntPtr.Zero, lightIcon);
        Assert.True(TrayIconService.DestroyIcon(lightIcon));
    }

    [Fact]
    public void TrayIconService_BuildPopupMenu_HasAllFiveItemsOnStaThread()
    {
        Exception? failure = null;
        var count = 0;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                using var tray = new TrayIconService(dropVisible: false, closeToTray: true);
                var hMenu = tray.BuildPopupMenu();
                Assert.NotEqual(IntPtr.Zero, hMenu);
                try
                {
                    count = GetMenuItemCount(hMenu);
                }
                finally
                {
                    Assert.True(TrayIconService.DestroyMenu(hMenu));
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw failure;
        Assert.Equal(5, count);
    }
}
