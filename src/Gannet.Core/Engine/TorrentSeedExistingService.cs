using System.IO;
using System.Linq;

namespace Gannet.Core.Engine;

// TASK 0.60 (Feature F19 / C4, spec page 20 v2 gate / page 24 v2 exit
// criteria): Seed-Existing-Files flow.
//
// The contract (spec - "How Seed-Existing-Files Must Work End-to-End"):
//
//   * An operator who owns the COMPLETE payload on disk (no .aria2 control
//     file, ReverifyExistingData=Off globally) gets a clean adoption path
//     instead of a "File already exists" refusal, a duplicate " (1)" file,
//     or a verify-then-detach.
//   * Payload Presence Preflight (this class, ValidateExistingPayload): the
//     expected payload path(s) must exist on disk inside the user-chosen
//     existing-payload directory - at minimum one selected member for
//     multi-file torrents (the zero-length member rule applies only to
//     single-file descriptors); otherwise the job is refused in the UI
//     before anything reaches the engine.
//   * In-Place Adoption (never collision-rename): SeedExistingFiles jobs
//     bypass the " (1)" uniquifier and point at the existing payload.
//   * Mandatory Hash Verification (BuildSeedExistingOptions): every
//     SeedExistingFiles job emits check-integrity=true and NEVER emits
//     bt-seed-unverified - no unverified payload can bypass aria2's
//     SHA-1 piece verifier. If the effective seeding goal is NoSeed
//     (and the row carries no explicit per-row override), seed-time is
//     not forced to "0": the job promotes to seed-ratio=0.0 / UntilStopped
//     so the verified payload actively seeds.
public sealed record SeedExistingValidationResult(
    bool IsValid,
    string? ResolvedDirectory,
    string? TargetPath,
    int MatchedFileCount,
    int TotalFileCount,
    long MatchedBytes,
    string? ErrorMessage);

public static class TorrentSeedExistingService
{
    // Preview + candidate directory -> in-place adoption verdict.
    // candidateDirectory must be a safe absolute path that exists on disk;
    // nothing is created and no file is ever written by this call.
    public static SeedExistingValidationResult ValidateExistingPayload(
        TorrentPreviewResult preview,
        string? candidateDirectory,
        IReadOnlyList<int>? selectedFileIndices = null)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var fail = (string? dir, string reason) => new SeedExistingValidationResult(
            false, null, null, 0, 0, 0, reason);

        if (!preview.Available || preview.Files.Count == 0)
        {
            return fail(candidateDirectory, "The torrent metadata is not available for this link.");
        }

        if (string.IsNullOrWhiteSpace(candidateDirectory) || !Path.IsPathFullyQualified(candidateDirectory))
        {
            return fail(candidateDirectory, ExpectedMessage(preview, candidateDirectory));
        }

        string full;
        try
        {
            full = Path.GetFullPath(candidateDirectory);
        }
        catch
        {
            return fail(candidateDirectory, ExpectedMessage(preview, candidateDirectory));
        }

        if (!Directory.Exists(full))
        {
            return fail(full, ExpectedMessage(preview, full));
        }

        var selected = preview.Files
            .Where(f => selectedFileIndices is null
                || selectedFileIndices.Count == 0
                || selectedFileIndices.Contains(f.Index))
            .ToList();
        var total = selected.Count;
        if (total == 0)
        {
            return fail(full, "No files selected for this torrent.");
        }

        var matchedBytes = 0L;
        var matched = 0;
        var firstTarget = (string?)null;
        var singleFile = preview.Files.Count == 1;
        var rootFolder = singleFile ? null : Gannet.Core.Organization.DownloadOrganizer.SanitizeFileName(preview.Name, "torrent");
        // Mirror of the aria2 payload layout the app already uses: aria2
        // lays a multi-file torrent under <saveDir>/<rootFolder>/...; the
        // single-file case targets the file itself. When the operator
        // pointed at the root folder itself, the payload lives directly
        // inside it (the second candidate). The aria2 directory may also be
        // the parent (handled by the caller whenever the chosen directory IS
        // the root folder - the root folder's parent is then the aria2 dir).
        foreach (var file in selected)
        {
            foreach (var candidate in CandidatePaths(full, rootFolder, file))
            {
                if (candidate is null)
                {
                    continue;
                }

                FileInfo info;
                try
                {
                    info = new FileInfo(candidate);
                }
                catch
                {
                    continue;
                }

                if (!info.Exists)
                {
                    continue;
                }

                // Zero-length members exist and are legal; single-file rule:
                // a positive-length member must be positive on disk (a zero
                // file cannot verify); zero-length declared members match a
                // zero-length file.
                if (!singleFile && file.Length <= 0 && info.Length < 0)
                {
                    continue;
                }

                if (singleFile && file.Length > 0 && info.Length == 0)
                {
                    continue;
                }

                matched++;
                matchedBytes = checked(matchedBytes + info.Length);
                firstTarget ??= info.FullName;
                break;
            }
        }

        if (matched == 0)
        {
            return fail(full, ExpectedMessage(preview, full));
        }

        // TargetPath semantics mirror DownloadRow: a single-file row targets
        // the payload file; a multi-file row targets the root folder. The
        // aria2 dir is the candidate directory itself in both cases (when
        // the user pointed at the root folder, the parent is the aria2 dir
        // and the root-folder candidate already resolved members directly).
        if (singleFile)
        {
            return new SeedExistingValidationResult(
                true, full, firstTarget, matched, total, matchedBytes, null);
        }

        var root = rootFolder ?? "";
        // Multi-file: ResolvedDirectory = the aria2 --dir (the parent of the
        // chosen directory when the user pointed directly at the root folder
        // itself, otherwise the directory itself). TargetPath = the root
        // folder path (the row's multi-file TargetPath semantic).
        var fullTrim = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var isRoot = string.Equals(Path.GetFileName(fullTrim), root, StringComparison.OrdinalIgnoreCase);
        var resolvedDir = isRoot ? Path.GetDirectoryName(fullTrim) ?? full : full;
        var target = isRoot ? fullTrim : Path.Combine(full, root);
        return new SeedExistingValidationResult(true, resolvedDir, target, matched, total, matchedBytes, null);
    }

    // ApplySeedExistingOptions: job-level enforcement at option-map build.
    //   * check-integrity=true, ALWAYS - regardless of the global
    //     ReverifyExistingData mode;
    //   * bt-seed-unverified is never emitted - the key is REMOVED, so a
    //     caller that pre-seeded it cannot smuggle it through;
    //   * if the effective seeding goal is NoSeed (and the row carries no
    //     explicit override), seed-time=0 is replaced by seed-ratio=0.0
    //     (UntilStopped) so the verified payload actively seeds.
    public static void BuildSeedExistingOptions(
        IDictionary<string, string> baseOptions,
        TorrentSeedGoalMode configuredGlobalSeedGoal,
        TorrentPerTorrentOverrides? rowOverrides)
    {
        ArgumentNullException.ThrowIfNull(baseOptions);
        baseOptions["check-integrity"] = "true";
        baseOptions.Remove("bt-seed-unverified");
        if (configuredGlobalSeedGoal == TorrentSeedGoalMode.NoSeed && rowOverrides?.SeedGoal is null)
        {
            baseOptions.Remove("seed-time");
            baseOptions["seed-ratio"] = "0.0";
        }
    }

    private static IEnumerable<string?> CandidatePaths(string full, string? rootFolder, TorrentFileInfo file)
    {
        var member = MemberSegments(file.Path);
        if (rootFolder is null)
        {
            yield return SafeCombine(full, member);
            yield break;
        }

        yield return SafeCombine(full, new[] { rootFolder }.Concat(member).ToArray());

        // The user pointed directly INSIDE the torrent's root folder (or at
        // it): <dir>\<memberRelPath> with dir == the root folder itself.
        if (string.Equals(Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                rootFolder, StringComparison.OrdinalIgnoreCase))
        {
            yield return SafeCombine(full, member);
        }
    }

    private static string[] MemberSegments(string memberPath)
    {
        var parts = memberPath.Split('/', '\\');
        var clean = new List<string>(parts.Length);
        foreach (var p in parts)
        {
            var s = p.Trim();
            if (s.Length == 0 || s == "." || s == "..")
            {
                continue;
            }

            clean.Add(s);
        }

        return clean.ToArray();
    }

    private static string? SafeCombine(string root, string[] segments)
    {
        try
        {
            var path = root;
            foreach (var s in segments)
            {
                path = Path.Combine(path, s);
            }

            return Path.GetFullPath(path);
        }
        catch
        {
            return null;
        }
    }

    private static string ExpectedMessage(TorrentPreviewResult preview, string? candidateDirectory)
    {
        var expected = preview.Files.Count == 1
            ? Path.GetFileName(preview.Files[0].Path)
            : Gannet.Core.Organization.DownloadOrganizer.SanitizeFileName(preview.Name, "torrent") + "\\...";
        return $"No matching payload files found in '{candidateDirectory}'. Expected '{expected}'.";
    }
}
