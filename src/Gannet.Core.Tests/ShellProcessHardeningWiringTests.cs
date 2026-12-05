namespace Gannet.Core.Tests;

public sealed class ShellProcessHardeningWiringTests
{
    [Fact]
    public void OnStartup_HardensDllSearchBeforeOtherWorkAndFailsClosed()
    {
        var root = FindRepoRoot();
        var source = File.ReadAllText(Path.Combine(root, "src", "Gannet.Shell", "App.xaml.cs"));
        var methodStart = source.IndexOf("protected override void OnStartup(StartupEventArgs e)", StringComparison.Ordinal);
        Assert.True(methodStart >= 0, "Shell OnStartup method was not found.");
        var bodyStart = source.IndexOf('{', methodStart);
        Assert.True(bodyStart > methodStart, "Shell OnStartup body was not found.");

        var guardIndex = RequireMarker(source, "ProcessHardening.ApplySafeDllSearchOrder()", bodyStart);
        var exitIndex = RequireMarker(source, "Environment.Exit(2)", guardIndex);
        var cliIndex = RequireMarker(source, "IdmCliArgs.Parse(e.Args)", exitIndex);
        RequireMarker(source, "AcquireSingleInstance(", cliIndex);
        RequireMarker(source, "InitializePersistenceAsync", cliIndex);
        RequireMarker(source, "base.OnStartup(e);", cliIndex);
    }

    private static int RequireMarker(string source, string marker, int after)
    {
        var index = source.IndexOf(marker, after, StringComparison.Ordinal);
        Assert.True(index >= 0, $"Expected shell startup marker after offset {after}: {marker}");
        return index;
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Gannet.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Repository root (Gannet.sln) not found.");
    }
}
