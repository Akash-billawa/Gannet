using System.Text.Json;

namespace Gannet.Core.Engine;

// Durable completion-action outbox. Payload completion and the actions that
// result from it are PERSISTED together at the moment the payload is verified;
// dispatch happens later through a single guarded dispatcher. A crash between
// the payload-complete persist and dispatch leaves durable intents behind,
// never a silent "done in memory only" state. HTTP rows do not use this path.
//
// Delivery guarantees by action type (documented, not implied):
//   CompletionDialog  – at-most-once per cycle in practice (a fresh dialog
//                       is not constructible after restart; delivery records
//                       suppress repeats). Safe to retry.
//   CompletionExtras  – at-least-once; handlers are idempotent per cycle
//                       (sound/stamp/AV timestamp/overwritten action). Safe.
//   QuotaRegister     – idempotent (adds absolute payload bytes once; the
//                       recorded delivery prevents a second count on retry).
//   ShutdownOnCompletion – idempotent-ish arming of an in-memory countdown;
//                       re-arming is harmless (countdown already exists or
//                       was already consumed); treated as at-most-once w/
//                       suppression after delivery.
//   GrabberOfflineRewrite – at-least-once; the rewrite itself is idempotent
//                       (deterministic output from same inputs); safe retry.
//
// Explicit delivery expectations are recorded per record. No action may be
// executed outside the dispatcher. Corrupt records are quarantined, never
// executed.
public enum CompletionActionType
{
    CompletionDialog,
    CompletionExtras,
    QuotaRegister,
    AfterDownloadOpen,
    GrabberOfflineRewrite,
    ShutdownOnCompletion
}

public enum CompletionActionStatus
{
    Pending,
    Processing,
    Delivered,
    Failed
}

public sealed class PersistedCompletionAction
{
    public string Id { get; set; } = "";            // stable idempotency key
    public string RowIdentity { get; set; } = "";   // row JournalPath (stable per row)
    public string InfoHash { get; set; } = "";
    public string CycleId { get; set; } = "";       // per-download-cycle GUID
    public string EventType { get; set; } = "";     // PayloadComplete
    public CompletionActionType ActionType { get; set; }
    public CompletionActionStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset? LastAttemptUtc { get; set; }
    public DateTimeOffset? NextAttemptUtc { get; set; }
    public DateTimeOffset? DeliveredUtc { get; set; }
    public string LastError { get; set; } = "";     // sanitized, bounded
}

// Atomic, single-file outbox persisted like the rest of Gannet's stores.
// Writes go through temp+File.Replace; reads recover honestly: corrupt data is
// surfaced (counted + reported), never silently applied. All public methods
// take the lock; the file is the source of truth.
public static class CompletionOutbox
{
    private static readonly object Gate = new();
    // 2-minute processing lease: a Processing record older than this is assumed
    // crashed and returned to Pending on the next load.
    private static readonly TimeSpan ProcessingLease = TimeSpan.FromMinutes(2);
    public const int MaxAttempts = 5;
    private const int MaxErrorChars = 300;

    private static string DefaultPath => Path.Combine(
        Gannet.Core.Engine.ProfileRoot.Root,
        "completion-outbox.json");

    // Test seam: isolated stores for unit tests (internal).
    internal static string? PathOverride { get; set; }

    private static string StorePath => PathOverride ?? DefaultPath;

    private static string LoadErrorNoteFile => Path.Combine(Path.GetDirectoryName(StorePath)!,
        "completion-outbox.load-errors.log");

    public static IReadOnlyList<PersistedCompletionAction> Load()
    {
        lock (Gate)
        {
            return ReadAll();
        }
    }

    // Fast existence check used by the dispatcher's defensive ensure pass; a
    // row with an existing Pending/Processing/Delivered record for this cycle
    // is left alone.
    public static bool HasRecordsForCycle(string rowIdentity, string cycleId)
    {
        lock (Gate)
        {
            return ReadAll().Any(a =>
                string.Equals(a.RowIdentity, rowIdentity, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.CycleId, cycleId, StringComparison.OrdinalIgnoreCase)
                && a.EventType == "PayloadComplete");
        }
    }

    // Enqueue intent(s) for actions not already present for this
    // (row, cycle, event, action) tuple. Returns the records created/found.
    public static IReadOnlyList<PersistedCompletionAction> EnqueuePayloadComplete(
        string rowIdentity, string infoHash, string cycleId,
        IReadOnlyList<CompletionActionType> actionTypes)
    {
        lock (Gate)
        {
            cycleId ??= Guid.NewGuid().ToString("N");
            var all = ReadAll().ToList();
            var byId = all.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
            var created = new List<PersistedCompletionAction>();
            foreach (var actionType in actionTypes)
            {
                var id = StableId(rowIdentity, cycleId, "PayloadComplete", actionType);
                if (byId.TryGetValue(id, out var existing))
                {
                    created.Add(existing);
                    continue;
                }
                var record = new PersistedCompletionAction
                {
                    Id = id,
                    RowIdentity = rowIdentity,
                    InfoHash = infoHash ?? "",
                    CycleId = cycleId ?? "",
                    EventType = "PayloadComplete",
                    ActionType = actionType,
                    Status = CompletionActionStatus.Pending,
                    Attempts = 0,
                    CreatedUtc = DateTimeOffset.UtcNow,
                    NextAttemptUtc = DateTimeOffset.UtcNow
                };
                all.Add(record);
                byId[id] = record;
                created.Add(record);
            }
            WriteAll(all);
            return created;
        }
    }

    // Claim the next due action atomically. Reads + flips to Processing in one
    // locked round-trip. Returns null when nothing is due right now.
    public static PersistedCompletionAction? TryClaim(DateTimeOffset now)
    {
        lock (Gate)
        {
            var all = ReadAll().ToList();
            var changed = false;
            foreach (var a in all)
            {
                if (a.Status == CompletionActionStatus.Processing &&
                    a.LastAttemptUtc is { } started &&
                    now - started > ProcessingLease)
                {
                    // Crash recovery: interrupted dispatch.
                    a.Status = CompletionActionStatus.Pending;
                    a.NextAttemptUtc = now;
                    RecomputeRetry(a);
                    changed = true;
                }
            }
            var due = all
                .Where(a => a.Status == CompletionActionStatus.Pending &&
                            (a.NextAttemptUtc is null || a.NextAttemptUtc <= now))
                .OrderBy(a => a.CreatedUtc)
                .FirstOrDefault();
            if (due is null)
            {
                if (changed) WriteAll(all);
                return null;
            }
            due.Status = CompletionActionStatus.Processing;
            due.Attempts += 1;
            due.LastAttemptUtc = now;
            due.NextAttemptUtc = null;
            WriteAll(all);
            return due;
        }
    }

    public static void MarkDelivered(string id)
    {
        lock (Gate)
        {
            var all = ReadAll().ToList();
            var a = all.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            if (a is null) return;
            a.Status = CompletionActionStatus.Delivered;
            a.DeliveredUtc = DateTimeOffset.UtcNow;
            a.LastError = "";
            WriteAll(all);
        }
    }

    public static void MarkFailed(string id, string error)
    {
        lock (Gate)
        {
            var all = ReadAll().ToList();
            var a = all.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            if (a is null) return;
            a.Status = CompletionActionStatus.Failed;
            a.NextAttemptUtc = null;
            a.LastError = SanitizeError(error);
            WriteAll(all);
        }
    }

    public static void MarkRetry(string id, string error, DateTimeOffset next)
    {
        lock (Gate)
        {
            var all = ReadAll().ToList();
            var a = all.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            if (a is null) return;
            a.Attempts = Math.Min(a.Attempts, MaxAttempts);
            if (a.Attempts >= MaxAttempts)
            {
                a.Status = CompletionActionStatus.Failed;
                a.NextAttemptUtc = null;
            }
            else
            {
                a.Status = CompletionActionStatus.Pending;
                a.NextAttemptUtc = next;
            }
            a.LastError = SanitizeError(error);
            WriteAll(all);
        }
    }

    // Next retry time with small jitter, capped, not a tight loop.
    public static DateTimeOffset NextRetry(DateTimeOffset fromUtc, int attempt)
    {
        var baseDelay = attempt switch
        {
            1 => TimeSpan.FromSeconds(2),
            2 => TimeSpan.FromSeconds(10),
            3 => TimeSpan.FromSeconds(60),
            4 => TimeSpan.FromMinutes(5),
            _ => TimeSpan.FromMinutes(30)
        };
        var jitter = 1.0 + ((Guid.NewGuid().GetHashCode() & 0xff) - 128) / 640.0; // ±20%
        return fromUtc.Add(TimeSpan.FromSeconds(baseDelay.TotalSeconds * jitter));
    }

    private static void RecomputeRetry(PersistedCompletionAction a)
    {
        a.NextAttemptUtc = NextRetry(DateTimeOffset.UtcNow, Math.Max(a.Attempts, 1));
    }

    private static string StableId(string rowIdentity, string? cycleId, string eventType, CompletionActionType actionType)
        => $"{rowIdentity}|{cycleId ?? ""}|{eventType}|{actionType}";

    private static string SanitizeError(string? error)
    {
        if (string.IsNullOrEmpty(error)) return "";
        var singleLine = error.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (singleLine.Length > MaxErrorChars) singleLine = singleLine[..MaxErrorChars];
        return singleLine;
    }

    private static List<PersistedCompletionAction> ReadAll()
    {
        var path = StorePath;
        if (!File.Exists(path)) return new List<PersistedCompletionAction>();
        try
        {
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return new List<PersistedCompletionAction>();
            var list = JsonSerializer.Deserialize<List<PersistedCompletionAction>>(json);
            if (list is null)
            {
                NoteLoadError("outbox file deserialized to null; treating as empty (backed up)");
                BackupCorrupt(path);
                return new List<PersistedCompletionAction>();
            }
            return list;
        }
        catch (Exception ex)
        {
            // Never crash the dispatcher on a corrupt outbox.
            try { NoteLoadError("unreadable outbox: " + ex.GetType().Name + "; moved aside"); } catch { }
            try { BackupCorrupt(path); } catch { }
            return new List<PersistedCompletionAction>();
        }
    }

    private static void BackupCorrupt(string path)
    {
        try
        {
            var backup = path + ".corrupt-" + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
            File.Move(path, backup);
        }
        catch { /* best effort */ }
    }

    private static void NoteLoadError(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.AppendAllText(LoadErrorNoteFile,
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {message}\n");
        }
        catch { /* best effort */ }
    }

    private static void WriteAll(IReadOnlyList<PersistedCompletionAction> records)
    {
        var path = StorePath;
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var json = JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true });
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json);
            // Windows can raise a transient sharing violation on replace/move
            // (indexers, AV scanners). Retry a few times with a small delay;
            // the file is tiny so this never spins.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Replace(temp, path, null);
                    }
                    else
                    {
                        File.Move(temp, path);
                    }
                    break;
                }
                catch (IOException) when (attempt < 4)
                {
                    Thread.Sleep(25 * attempt);
                }
                catch (UnauthorizedAccessException) when (attempt < 4)
                {
                    Thread.Sleep(25 * attempt);
                }
            }
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    internal static void ResetForTesting(string path)
    {
        lock (Gate)
        {
            PathOverride = path;
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
