using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Casebook;

// TASK 0.72 (Phase D): the 15 required aria2 exit/error-code entries, plus a
// placeholder for code 2 (owned by the TASK 0.73 resolver) and safe fallbacks
// for unmapped codes. Every required code maps without throwing; unknown codes
// fall to NeedsAttention{unmapped_code} with a forward-reference note.
public static class Aria2ErrorCodeCasebook
{
    public static readonly IReadOnlyDictionary<int, ErrorCodeEntry> Entries = Build();

    public static readonly int[] RequiredCodes =
    {
        9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 25, 26, 27, 28
    };

    public static ErrorCodeEntry Lookup(int code)
        => Entries.TryGetValue(code, out var e) ? e : Unmapped(code);

    public static ErrorCodeEntry Unmapped(int code) => new()
    {
        code = code,
        aria2_meaning = $"Unmapped aria2 code {code}",
        reaadm_class = "User",
        hold_reason = "needs_attention",
        doctor_cause = "Unmapped code (forward reference)",
        doctor_evidence_fields = new[] { "code", "errorMessage" },
        confidence = "Low",
        one_test = $"Casebook_Unmapped_{code}_FallsToNeedsAttention",
        autonomy_suggestion = "Suggest",
        feature = "F1"
    };

    private static IReadOnlyDictionary<int, ErrorCodeEntry> Build()
    {
        var list = new[]
        {
            E(9, "Not enough disk space", "Environment", "not_enough_space", "Target volume is full",
              new[]{"dir","free_bytes","totalLength"}, "Write past free space on a small volume", "High", "F22"),
            E(10, "Piece length different from control file", "Payload", "needs_attention",
              "Control file belongs to a different torrent", new[]{"infohash","control_len","expected"},
              "Hand-edit a .aria2 piece length", "Medium", "F1"),
            E(11, "Downloading same file at that moment", "User", "duplicate_download",
              "Same file already downloading", new[]{"existing_reaadm_id","dir"},
              "Add same file twice", "High", "F1"),
            E(12, "Downloading same info hash at that moment", "User", "duplicate_infohash",
              "Same torrent already present", new[]{"existing_reaadm_id","infohash"},
              "Add same magnet twice", "High", "F1"),
            E(13, "File already existed", "Payload", "file_exists",
              "Output file exists; user decision needed", new[]{"path","size_on_disk"},
              "Pre-create the output file", "High", "F1"),
            E(14, "Renaming file failed", "Payload", "rename_failed",
              "Rename failed (collision or permission)", new[]{"path","errno"},
              "Lock the target path, then complete", "Medium", "F22"),
            E(15, "Could not open existing file", "Environment", "file_open_failed",
              "Cannot open existing file", new[]{"path","errno"},
              "Deny read ACL on an existing partial", "High", "F22"),
            E(16, "Could not create new file / truncate", "Environment", "file_create_failed",
              "Cannot create or truncate file", new[]{"path","errno"},
              "Deny write ACL on the directory", "High", "F22"),
            E(17, "File I/O error", "Environment", "io_error", "Disk I/O error",
              new[]{"path","errno","volume"}, "Detach the volume mid-download", "Medium", "F22"),
            E(18, "Could not create directory", "Environment", "dir_create_failed",
              "Cannot create download directory", new[]{"dir","errno"},
              "Point dir at a read-only parent", "High", "F22"),
            E(19, "Name resolution failed", "Network", "dns_failure",
              "DNS failed for tracker/peer host", new[]{"host","resolver"},
              "Block DNS for a tracker host", "Medium", "F1"),
            E(25, "Could not parse bencoded file", "Payload", "corrupt_torrent",
              ".torrent unreadable", new[]{"path","parse_offset"},
              "Truncate a .torrent", "High", "F1"),
            E(26, ".torrent corrupted or missing info", "Payload", "corrupt_torrent",
              "Metadata corrupted or v2/hybrid (forward)", new[]{"path","markers"},
              "Feed a v2-only .torrent", "Medium", "F1"),
            E(27, "Magnet URI was bad", "User", "invalid_magnet", "Magnet string malformed",
              new[]{"magnet_prefix","reason"}, "Submit a magnet without xt=urn:btih:", "High", "F1"),
            E(28, "Bad/unrecognized option", "Configuration", "option_rejected",
              "Engine rejected an option", new[]{"option","value","engine_version"},
              "Send an unknown option via RPC", "High", "F22"),
            // TASK 0.73 (D-73-02): code 2 is owned by the Smart Magnet Resolver.
            // A BT stop timeout maps to Parked{no_metadata_source}, never Error;
            // the resolver's own persisted deadline is authoritative.
            E(2, "Timeout (resolver-owned)", "Transient", "no_metadata_source",
              "Metadata/operation timeout - mapped by the resolver to Parked, not Error", new[]{"code","elapsed_s","deadline_source"},
              "Casebook_Code2_MapsToParked_NotError", "High", "F3")
        };
        return list.ToDictionary(e => e.code);
    }

    private static ErrorCodeEntry E(int code, string meaning, string cls, string hold, string cause,
        string[] evidence, string test, string confidence, string feature) => new()
    {
        code = code, aria2_meaning = meaning, reaadm_class = cls, hold_reason = hold,
        doctor_cause = cause, doctor_evidence_fields = evidence, confidence = confidence,
        one_test = test, autonomy_suggestion = "Suggest", feature = feature
    };
}
