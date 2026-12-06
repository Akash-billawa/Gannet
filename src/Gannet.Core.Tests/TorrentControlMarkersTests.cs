using Xunit;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// TASK 0.20/0.21 - D-031 control-marker authority audit. The artefact must
// distinguish three states: present (definitely not complete), absent (not
// trusted either), and inaccessible (must not silently behave as absence).
public sealed class TorrentControlMarkersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gannet-d031-audit-" + Guid.NewGuid().ToString("N"));

    public TorrentControlMarkersTests() { Directory.CreateDirectory(_root); }
    public void Dispose() { try { Directory.Delete(_root, recursive: true); } catch { } }

    [Fact]
    public void Present_SingleFile_IsDetected()
    {
        var payload = Path.Combine(_root, "payload.bin");
        File.WriteAllBytes(payload, new byte[] { 1 });
        File.WriteAllBytes(payload + ".aria2", new byte[] { 0 });
        Assert.Equal(TorrentControlState.Present, TorrentControlMarkers.GetControlState(payload));
        Assert.True(TorrentControlMarkers.HasControlFile(payload));
    }

    [Fact]
    public void Present_MultiFileRoot_IsDetected()
    {
        var flat = Path.Combine(_root, "payload-a.bin");
        File.WriteAllBytes(flat, new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(_root, "gannet-root.aria2"), new byte[] { 0 });
        Assert.Equal(TorrentControlState.Present, TorrentControlMarkers.GetControlState(flat, "gannet-root"));
    }

    [Fact]
    public void Absent_PreallocatedPayload_IsReportedAsAbsent()
    {
        // A legitimately-completed payload may leave the full-size file behind
        // with NO control artefact (aria2 removed it on completion). The state
        // must be Absent (not "present" and not "inaccessible").
        var payload = Path.Combine(_root, "done.bin");
        File.WriteAllBytes(payload, new byte[8 * 1024]);
        Assert.Equal(TorrentControlState.Absent, TorrentControlMarkers.GetControlState(payload));
        Assert.False(TorrentControlMarkers.HasControlFile(payload));
    }

    [Fact]
    public void Absent_MissingEverything_OrNullTarget_IsAbsent()
    {
        Assert.Equal(TorrentControlState.Absent,
            TorrentControlMarkers.GetControlState(Path.Combine(_root, "nope.bin")));
        Assert.Equal(TorrentControlState.Absent, TorrentControlMarkers.GetControlState(null));
        Assert.False(TorrentControlMarkers.HasControlFile(null));
    }

    [Fact]
    public void MalformedRoot_IsNotTrusted_ToProducePresentDetection()
    {
        // Malformed roots are dropped from probing; the state must remain Absent
        // or Inaccessible, never Present.
        var flat = Path.Combine(_root, "payload-b.bin");
        File.WriteAllBytes(Path.Combine(_root, "escape-root.aria2"), new byte[] { 0 });
        Assert.True(TorrentControlMarkers.GetControlState(flat, "../escape-root") is TorrentControlState.Absent or TorrentControlState.Inaccessible);
        Assert.True(TorrentControlMarkers.GetControlState(flat, "nested\\escape-root") is TorrentControlState.Absent or TorrentControlState.Inaccessible);
        Assert.True(TorrentControlMarkers.GetControlState(flat, "nested/escape-root") is TorrentControlState.Absent or TorrentControlState.Inaccessible);
    }

    [Fact]
    public void Inaccessible_Marker_IsNotAbsence_OrPresent()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // ACL semantics; exercised on Windows hosts.
        }
        var payload = Path.Combine(_root, "payload-deny.bin");
        File.WriteAllBytes(payload + ".aria2", new byte[] { 0 });
        var denied = false;
        try
        {
            // Deny read rights to everyone including this user and administrators.
            var psi = new System.Diagnostics.ProcessStartInfo("icacls")
            {
                ArgumentList = { payload + ".aria2", "/deny", "Everyone:(R)" },
                WorkingDirectory = _root,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.WaitForExit(10000);
            denied = p.ExitCode == 0;
        }
        catch { return; }
        try
        {
            if (!denied) return; // infrastructure cannot express the denial; skip gracefully
            // Prove the denial is real; skip if it isn't (sandboxed environments).
            try { using var s = File.OpenRead(payload + ".aria2"); return; }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (Exception) { }
            Assert.Equal(TorrentControlState.Inaccessible,
                TorrentControlMarkers.GetControlState(payload));
            Assert.False(TorrentControlMarkers.HasControlFile(payload));
        }
        finally
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("icacls")
                {
                    ArgumentList = { payload + ".aria2", "/remove:d", "Everyone" },
                    WorkingDirectory = _root,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using var p = System.Diagnostics.Process.Start(psi)!;
                p.WaitForExit(10000);
            }
            catch { }
        }
    }
}
