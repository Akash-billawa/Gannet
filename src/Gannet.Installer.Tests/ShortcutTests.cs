using Gannet.Core.NativeToast;

namespace Gannet.Installer.Tests
{
    public sealed class ShortcutTests
    {
        [Fact]
        public void Create_StampsToastAumid_AndDoesNotStampUninstall()
        {
            var dir = Path.Combine(Path.GetTempPath(), "gannet-shortcut-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var target = Path.Combine(Environment.SystemDirectory, "notepad.exe");
                var appLnk = Path.Combine(dir, "Gannet.lnk");
                var uninstallLnk = Path.Combine(dir, "Uninstall Gannet.lnk");

                Shortcut.Create(target, dir, "Gannet", appLnk, target, NativeToastFacts.Aumid);
                Shortcut.Create(target, dir, "Uninstall Gannet", uninstallLnk, target);

                Assert.Equal(NativeToastFacts.Aumid, Shortcut.ReadAppUserModelId(appLnk));
                Assert.Equal("", Shortcut.ReadAppUserModelId(uninstallLnk));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
