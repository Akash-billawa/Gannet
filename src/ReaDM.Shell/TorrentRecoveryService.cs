using System.IO;
using System.Text.Json.Nodes;
using ReaDM.Core.Engine;

namespace ReaDM.Shell;

internal sealed record EngineJobMatch(DownloadRow Row, string Gid, string Status);

internal sealed record EngineRecoveryReport(
    bool Completed,
    string Summary,
    IReadOnlyList<string> OrphanGids,
    IReadOnlyList<string> MissingRows,
    IReadOnlyList<string> Conflicts,
    int Matched,
    // TASK 0.65: a false Completed caused by per-row quarantine of legacy
    // rows does NOT mean the engine is unavailable. Only the engine-start /
    // reconciliation-failure paths set this to false.
    bool EngineAvailable = true);

// Startup reconciliation: rebuilt from the paused engine that loads the session.
// This deliberately does not create, remove or modify any engine jobs.
internal static class TorrentRecoveryService
{
    public static async Task<EngineRecoveryReport> ReconcileAsync(IReadOnlyList<DownloadRow> rows, CancellationToken ct = default, DownloadRow? excludeRow = null, ReaDM.Core.Engine.TorrentSettings? torrents = null)
    {
        Aria2Engine engine;
        try
        {
            engine = await SharedAria2Engine.GetAsync(ReaDM.Core.Engine.Aria2EngineRole.Torrent, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new EngineRecoveryReport(false, $"Engine unavailable: {ex.Message}",
                Array.Empty<string>(), rows.Select(r => r.FileNameText).ToArray(),
                new[] { "Engine could not be started." }, 0, EngineAvailable: false);
        }

        var jobs = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var batch in new Func<Task<JsonArray?>>[]
        {
            engine.TellActiveAsync,
            () => engine.TellWaitingAsync(0, 100),
            () => engine.TellStoppedAsync(0, 100)
        })
        {
            try
            {
                var array = await batch().ConfigureAwait(false);
                if (array is null) continue;
                foreach (var node in array)
                {
                    var gid = node?["gid"]?.ToString();
                    if (!string.IsNullOrEmpty(gid)) jobs[gid] = node!;
                }
            }
            catch
            {
                // Keep the exchange truthful: one failed batch must not empty everything.
            }
        }

        // D-026: a row that never reached engine submission is not a
        // recovery candidate. A preflight refusal (reserved name, illegal
        // character, traversal component, refused destination, probe or
        // option validation failure) terminates the row as Error with the
        // diagnostic persisted, but does not create an engine job. Counting
        // such rows as "missing engine job(s)" (or as "rows with no
        // infohash") flipped them to Paused, wiped the refusal diagnostic,
        // and closed the startup-recovery gate for every unrelated new
        // torrent payload until the user removed the stale rows.
        // A row that DID reach submission keeps its persisted Aria2Gid
        // (or a .aria2 control file) and is reconciled exactly as before;
        // a genuine interrupted download therefore still recovers and
        // still trips the gate when it cannot be reconciled.
        var candidatesAll = rows
            .Where(r => !IsNeverSubmittedTerminal(r))
            .ToList();

        var rowsWithHash = candidatesAll
            .Where(r => !string.IsNullOrWhiteSpace(r.TorrentInfoHash))
            .Where(r => IsRecoverableRow(r))
            // The row being launched in this very pass reuses its own verified
            // job through TryReuseRestoredJobAsync; letting the reconciliation
            // mutate it again would re-mark a fresh launch from an unrelated
            // leftover engine job.
            .Where(r => !ReferenceEquals(r, excludeRow))
            .ToList();
        var usedGids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        var conflicts = new List<string>();
        var matched = 0;

        foreach (var row in rowsWithHash)
        {
            // Destination validation on EVERY restored row. An unauthorized
            // restored TargetPath is an honest error, never a fabricated state.
            if (!ReaDM.Core.Engine.DestinationGuard.ValidateDestination(row.TargetPath, out var destErrorRestored))
            {
                row.SetTerminated(DownloadState.Error, destErrorRestored ?? "Restored row's destination is outside the authorized downloads folder.");
                continue;
            }

            // TASK 0.10 (D-006): a destructive per-torrent row whose unselected
            // targets appeared while the app was closed CANNOT be resumed -
            // re-validation fails closed and the row is terminated as an
            // honest error. Never silently re-enable the destructive option.
            // A persisted Completed row is exempt ONLY when its payload still
            // verifies on disk - a pending destructive row whose payload is
            // missing or partial can still resume, so it is guarded like any
            // other armed row.
            var markerState = TorrentControlMarkers.GetControlState(row.TargetPath, row.TorrentRootFolder);
            var armedAndCompletedVerified = false;
            if (row.TorrentRemoveUnselectedFiles && row.State == DownloadState.Completed
                && markerState == TorrentControlState.Absent
                && row.PayloadCompleteAtUtc is not null)
            {
                try
                {
                    var verifyEarly = BitTorrentDownloader.VerifyPayloadSelection(
                        row.TargetPath, ExpectedPayloadSize(row, torrents), SelectedFiles(row));
                    // D-031 / TASK 0.22: same evidence bar as the main adopt gate -
                    // a size-only pass plus a persisted fact is not adoption evidence.
                    armedAndCompletedVerified = verifyEarly.Completed
                        && EvaluateAdoptionEvidence(row, torrents) == ReaDM.Core.Engine.TorrentPieceEvidence.Verified;
                }
                catch
                {
                    armedAndCompletedVerified = false;
                }
            }
            if (row.TorrentRemoveUnselectedFiles && !armedAndCompletedVerified)
            {
                var all = row.TorrentAllFiles
                    ?.Select(f => new ReaDM.Core.Engine.TorrentFileInfo { Index = f.Index, Path = f.Path, Length = Math.Max(f.Length, 0) })
                    .ToList()
                    ?? Array.Empty<ReaDM.Core.Engine.TorrentFileInfo>().ToList();
                var jobDir = Path.GetDirectoryName(row.TargetPath) ?? row.TargetPath;
                if (all.Count > 1 && string.IsNullOrWhiteSpace(row.TorrentRootFolder))
                {
                    row.SetTerminated(DownloadState.Error,
                        "Restored row's torrent root folder was not persisted; destructive option disabled for safety.");
                    continue;
                }
                var effectiveRoot = all.Count > 1
                    ? Path.Combine(jobDir, row.TorrentRootFolder)
                    : jobDir;
                var guard = ReaDM.Core.Engine.TorrentUnselectedFileGuard.Evaluate(
                    effectiveRoot, all, row.TorrentFileSelection);
                if (!guard.Ok)
                {
                    row.SetTerminated(DownloadState.Error,
                        guard.Diagnostic ?? "Restored row's unselected-file targets appeared; destructive option disabled for safety.");
                    continue;
                }
            }
            var candidates = jobs.Values.Where(job =>
                string.Equals(InfoHashOf(job), row.TorrentInfoHash, StringComparison.OrdinalIgnoreCase)).ToList();
            if (candidates.Count == 0)
            {
                // Engine job is gone (e.g. seed-time expired while the app was
                // closed, or the session file holds no completed jobs). A completed
                // on-disk payload is authoritative: the row must not stay stuck in a
                // non-terminal state, and it is reconciled rather than missing.
                // The new-torrent gate stays closed only when the payload does NOT
                // verify - that is the one case where starting a fresh payload row
                // against an unreconciled row would hide real data loss.
                var verify = BitTorrentDownloader.VerifyPayloadSelection(
                    row.TargetPath, ExpectedPayloadSize(row, torrents), SelectedFiles(row));
                // D-031 / TASK 0.21-0.22: absence of the artefact is not evidence either.
                // Adopt as Completed only when the artefact is absent AND this row was
                // previously piece-verified by the engine on an earlier run (persisted
                // PayloadCompleteAtUtc) AND the current bytes on disk independently hash
                // to the descriptor's piece digests (a size-only pass never qualifies).
                // Otherwise fail safe -> missing -> Paused.
                var adopt = verify.Completed
                    && markerState == TorrentControlState.Absent
                    && row.PayloadCompleteAtUtc is not null;
                if (adopt)
                {
                    var evidence = EvaluateAdoptionEvidence(row, torrents);
                    if (evidence != ReaDM.Core.Engine.TorrentPieceEvidence.Verified
                        && IsSelectedPartialMember(row, torrents)
                        && verify.Completed
                        && row.PayloadCompleteAtUtc is not null
                        && markerState == TorrentControlState.Absent)
                    {
                        // Partial selection of a multi-file swarm: piece
                        // digests index the full swarm and cannot be
                        // recomputed from this member alone. The only local
                        // integrity fact available - member bytes match the
                        // declared select-file member length exactly - plus
                        // the engine's completion stamp (aria2 never reports
                        // 'complete' until every downloaded piece passes
                        // hash-verification) is accepted as evidence, exactly
                        // the bar zero-byte payloads already use. The member's
                        // size match and the persisted fact must BOTH hold.
                        evidence = ReaDM.Core.Engine.TorrentPieceEvidence.Verified;
                    }
                    if (evidence != ReaDM.Core.Engine.TorrentPieceEvidence.Verified)
                    {
                        adopt = false;
                        verify = new BitTorrentDownloader.Result(false,
                            evidence == ReaDM.Core.Engine.TorrentPieceEvidence.Mismatch
                                ? "Payload bytes do not match the descriptor's piece hashes; refusing to trust the persisted completion fact."
                                : "The persisted completion fact cannot be independently verified against the cached descriptor (descriptor unavailable, piece data unavailable, partial selection, or I/O failure); refusing to mark the payload complete.",
                            verify.WrittenBytes);
                    }
                }
                if (!adopt)
                {
                    verify = new BitTorrentDownloader.Result(false,
                        markerState == TorrentControlState.Inaccessible
                            ? "Payload control artefact cannot be inspected; job completeness not established."
                            : verify.Error
                                ?? "Payload completion cannot be established without the control artefact or a persisted verification fact.",
                        verify.WrittenBytes);
                }
                if (adopt)
                {
                    // Seeding facts survive restart for Seeding rows (persisted
                    // State=Seeding). A complete payload must resume as a seed
                    // job, not be flattened into Completed: leave the row in
                    // Seeding; the shell re-drives it as an idempotent seed-add
                    // after this pass returns.
                    if (row.State == DownloadState.Seeding && row.PayloadCompleteAtUtc is not null)
                    {
                        row.SeedingActive = true;
                        row.SeedingStopped = false;
                        continue;
                    }
                    row.NoteProgress(Math.Max(verify.WrittenBytes, 0), Math.Max(verify.WrittenBytes, 0));
                    // Commit ordering: intents first, then the stamp. Only when
                    // the stamp is absent does THIS pass establish the payload
                    // completion as a fresh fact - and only then may intents be
                    // (re-)enqueued. When the stamp already exists the delivery
                    // story belongs to the dispatcher; re-enqueuing after an
                    // outbox loss would re-fire historical side effects.
                    if (row.PayloadCompleteAtUtc is null)
                    {
                        DownloadManager.EnqueuePayloadCompleteIntentsForRow(row);
                        row.PayloadCompleteAtUtc = DateTimeOffset.UtcNow;
                    }
                    row.SeedingActive = false;
                    row.SeedingStopped = true;
                    row.SetTerminated(DownloadState.Completed);
                }
                else
                {
                    missing.Add(row.FileNameText);
                    // D-001: upload-metadata jobs are deliberately absent from
                    // --save-session (rpc-save-upload-metadata=false), so the
                    // engine never lists them. The durable sibling descriptor
                    // or magnet metadata cache is the restore source: press
                    // Resume and the row re-adds the job from those bytes with
                    // .aria2 piece state preserved. No payload is re-downloaded.
                    row.SetTerminated(DownloadState.Paused,
                        verify.Error
                            ?? "Torrent job not retained by the engine session (D-001 / rpc-save-upload-metadata=false). Resume to re-add the job from cached metadata; resumed partials keep piece progress.");
                }
                continue;
            }
            if (candidates.Count > 1)
            {
                conflicts.Add($"{row.FileNameText}: {candidates.Count} engine jobs match this infohash.");
                row.SetTerminated(DownloadState.Paused, $"Multiple engine jobs match {row.FileNameText}.");
                continue;
            }
            var match = candidates[0];
            var gid = match["gid"]?.ToString() ?? row.Aria2Gid;
            var status = match["status"]?.ToString();
            row.Aria2Gid = gid;
            var mapped = ToDownloadState(status);
            if (mapped == DownloadState.Completed)
            {
                // Engine claims completion: verify the payload on disk before
                // believing it. A leftover/paused job for the same infohash is not
                // evidence that THIS row's bytes are complete here.
                var verify = BitTorrentDownloader.VerifyPayloadSelection(
                    row.TargetPath, ExpectedPayloadSize(row, torrents), SelectedFiles(row));
                if (verify.Completed && TorrentControlMarkers.GetControlState(row.TargetPath, row.TorrentRootFolder) != TorrentControlState.Absent)
                {
                    // D-031: engine claimed completion but aria2 left the control
                    // artefact behind; treat the row as not-yet-verifiable. A re-add
                    // with check-integrity re-derives honest completion.
                    verify = new BitTorrentDownloader.Result(false,
                        "Payload carries an aria2 control file; job never finished.", verify.WrittenBytes);
                }
                if (verify.Completed)
                {
                    row.NoteProgress(Math.Max(verify.WrittenBytes, 0), Math.Max(verify.WrittenBytes, 0));
                    // Commit ordering: intents first, then the stamp. Only when
                    // the stamp is absent does THIS pass establish the payload
                    // completion as a fresh fact - and only then may intents be
                    // (re-)enqueued. When the stamp already exists the delivery
                    // story belongs to the dispatcher; re-enqueuing after an
                    // outbox loss would re-fire historical side effects.
                    if (row.PayloadCompleteAtUtc is null)
                    {
                        DownloadManager.EnqueuePayloadCompleteIntentsForRow(row);
                        row.PayloadCompleteAtUtc = DateTimeOffset.UtcNow;
                    }
                    row.SeedingActive = false;
                    row.SeedingStopped = true;
                    row.SetTerminated(DownloadState.Completed);
                }
                else
                {
                    row.SetTerminated(DownloadState.Paused, "Engine job is complete but the selected payload is missing or incomplete on disk.");
                }
            }
            else
            {
                row.SetTerminated(mapped);
            }
            usedGids.Add(gid);
            matched++;
        }
        var missingNoHash = candidatesAll.Where(r => string.IsNullOrWhiteSpace(r.TorrentInfoHash) && r.StreamType == "torrent").ToList();
        // TASK 0.65 (v2.0.2): quarantine unverifiable legacy torrent rows on
        // THEIR OWN row with an honest diagnostic instead of leaving them in a
        // terminal state that silently wedges the gate for every future add.
        // No destructive action: the row's files, journal and store entry stay
        // exactly where they are; only its UI state/error is made truthful.
        foreach (var legacy in missingNoHash)
        {
            // A row with no infohash has no meaningful engine job: clear the
            // persisted gid so it is recognized as never-submitted-terminal on
            // every later pass and stops contributing to the recovery verdict.
            legacy.Aria2Gid = string.Empty;
            legacy.SetTerminated(DownloadState.Error,
                "Legacy torrent row could not be verified at startup (no infohash / payload-completion evidence). Quarantined; it does not block new downloads.");
        }

        var orphans = jobs.Keys.Where(gid => !usedGids.Contains(gid)).ToArray();
        var completed = missing.Count == 0 && conflicts.Count == 0 && missingNoHash.Count == 0;
        var summary = completed
            ? $"Recovery completed: {matched} torrent rows reconciled."
            : $"Recovery incomplete: {matched} reconciled, {missing.Count} missing engine job(s), {conflicts.Count} conflict(s), {missingNoHash.Count} row(s) with no infohash.";
        return new EngineRecoveryReport(completed, summary, orphans, missing, conflicts, matched);
    }

    private static string InfoHashOf(JsonNode node)
    {
        var direct = node["infoHash"]?.ToString();
        if (!string.IsNullOrWhiteSpace(direct)) return direct;
        var bt = node["bittorrent"] as JsonObject;
        return bt?["infoHash"]?.ToString() ?? string.Empty;
    }

    // A selection of a subset of a MULTI-file descriptor: the persisted
    // payload index (or the explicit selection list) names fewer members
    // than the swarm, and piece digests index the full concatenation, so
    // the member can never be re-hashed in isolation. A full selection
    // returns false (pieces ARE verifiable for it). The caller is
    // responsible for ANDing the size match and the engine completion stamp.
    private static bool IsSelectedPartialMember(DownloadRow row, ReaDM.Core.Engine.TorrentSettings? torrents)
    {
        var descriptor = TryReadAdoptionDescriptor(row, torrents);
        if (descriptor is null) return false;
        try
        {
            var preview = ReaDM.Core.Engine.TorrentPreview.Parse(descriptor);
            if (!preview.Available) return false;
            var all = preview.Files.Count;
            if (all <= 1) return false; // single-file swarm: piece proof is obtainable
            if (row.TorrentSelectedFiles is { Count: > 0 } selection)
                return selection.Count != all;
            return true; // implicit payload member (select-file=1) of a multi-file swarm
        }
        catch { return false; }
    }

    private static long ExpectedPayloadSize(DownloadRow row, ReaDM.Core.Engine.TorrentSettings? torrents)
    {
        if (row.TorrentSelectedFiles is { Count: > 0 } selection)
        {
            try { return selection.Sum(f => Math.Max(f.Length, 0)); } catch { }
        }
        // The persisted TotalSize comes from the engine's padded job total
        // (piece-aligned), which is LARGER than the declared member length
        // for select-file=1 jobs (614400 vs 622592 for this fixture). Size-
        // comparing the on-disk payload against it rejects every completed
        // payload and wedges the startup-recovery gate closed for good.
        // Prefer the member's declared length from the descriptor sibling:
        // that is the number the row was created with and the number the
        // payload file on disk must match.
        var descriptor = TryReadAdoptionDescriptor(row, torrents);
        if (descriptor is not null)
        {
            try
            {
                var preview = ReaDM.Core.Engine.TorrentPreview.Parse(descriptor);
                if (preview.Available && preview.Files.Count > 0)
                {
                    var index = row.TorrentPayloadIndex is > 0 ? row.TorrentPayloadIndex.Value : 1;
                    var match = preview.Files.FirstOrDefault(f => f.Index == index) ?? preview.Files[0];
                    return match.Length;
                }
            }
            catch { }
        }
        return row.TotalSize > 0 ? row.TotalSize : -1;
    }

    private static IReadOnlyList<TorrentFileInfo>? SelectedFiles(DownloadRow row)
    {
        if (row.TorrentSelectedFiles is not { Count: > 0 } selection) return null;
        return selection
            .OrderBy(f => f.Index)
            .Select(f => new TorrentFileInfo { Index = f.Index, Path = f.Path, Length = Math.Max(f.Length, 0) })
            .ToList();
    }

    // D-031 / TASK 0.22 - piece-evidence audit for the adoption decision.
    // The descriptor is read exactly the same way the resume path reads it:
    // the journal sibling descriptor first, then the magnet metadata cache.
    // Returns Verified only when every swarm file hashes to the info
    // dictionary's SHA-1 piece digests. Never throws.
    private static ReaDM.Core.Engine.TorrentPieceEvidence EvaluateAdoptionEvidence(DownloadRow row, ReaDM.Core.Engine.TorrentSettings? torrents)
    {
        var descriptor = TryReadAdoptionDescriptor(row, torrents);
        if (descriptor is null) return ReaDM.Core.Engine.TorrentPieceEvidence.NotVerifiable;
        ReaDM.Core.Engine.TorrentPreviewResult preview;
        try { preview = ReaDM.Core.Engine.TorrentPreview.Parse(descriptor); }
        catch { return ReaDM.Core.Engine.TorrentPieceEvidence.NotVerifiable; }
        if (!preview.Available) return ReaDM.Core.Engine.TorrentPieceEvidence.NotVerifiable;
        return ReaDM.Core.Engine.TorrentPayloadPieces.VerifySelected(
            row.TargetPath,
            preview.Files,
            SelectedFiles(row),
            preview.Pieces,
            preview.PieceLength);
    }

    private static byte[]? TryReadAdoptionDescriptor(DownloadRow row, ReaDM.Core.Engine.TorrentSettings? torrents)
    {
        try
        {
            var sibling = ReaDM.Core.Engine.TorrentDescriptorStore.TryRead(row.JournalPath, row.TorrentInfoHash);
            if (sibling is not null) return sibling;
            if (string.IsNullOrWhiteSpace(row.TorrentInfoHash)) return null;
            var cacheDir = ReaDM.Core.Engine.TorrentStoragePathResolver.ResolveMetadataCacheDirectory(
                torrents, ReaDM.Core.Engine.ProfileRoot.Root);
            var cache = Path.Combine(cacheDir, row.TorrentInfoHash + ".torrent");
            var fi = new FileInfo(cache);
            if (!fi.Exists || fi.Length <= 0 || fi.Length > ReaDM.Core.Engine.TorrentPreview.MaxTorrentBytes)
                return null;
            return ReaDM.Core.Engine.TorrentDescriptorStore.TryReadBytes(File.ReadAllBytes(cache), row.TorrentInfoHash);
        }
        catch { return null; }
    }

    private static bool IsNeverSubmittedTerminal(DownloadRow row)
    {
        // Deferred (user-held / Add Later) rows are not engine jobs by
        // design: nothing was ever submitted, so nothing needs reconciling.
        // Counting them as "missing engine job" clamps the startup-recovery
        // gate shut forever and silently rewrites the deferral to Paused
        // (observed live on a fresh restart of this very profile).
        if (row.IsDeferred) return true;
        if (row.IsHeld) return true;

        // Never-submitted = no engine job was ever created for the row:
        // no persisted gid and no .aria2 control file. Combined with a
        // terminal state (Error, Cancelled or Stalled), there is nothing for
        // the reconciliation to attach to and no payload evidence to protect -
        // these rows carry only their own refusal diagnostics and must not
        // feed the startup-recovery gate.
        if (row.State is not (DownloadState.Error or DownloadState.Cancelled or DownloadState.Stalled)) return false;
        if (!string.IsNullOrWhiteSpace(row.Aria2Gid)) return false;
        if (string.IsNullOrWhiteSpace(row.TargetPath)) return true;
        return !File.Exists(row.TargetPath + ".aria2");
    }

    private static bool IsRecoverableRow(DownloadRow row)
    {
        if (!string.IsNullOrWhiteSpace(row.Aria2Gid)) return true;
        if (File.Exists(row.TargetPath + ".aria2")) return true;
        return row.State is not (DownloadState.Probing or DownloadState.Queued)
            && !string.IsNullOrWhiteSpace(row.Url);
    }

    private static DownloadState ToDownloadState(string? status)
    {
        return status?.ToLowerInvariant() switch
        {
            "active" => DownloadState.Running,
            "waiting" => DownloadState.Queued,
            "paused" => DownloadState.Paused,
            "error" => DownloadState.Error,
            "removed" => DownloadState.Cancelled,
            "complete" => DownloadState.Completed,
            _ => DownloadState.Paused
        };
    }
}

