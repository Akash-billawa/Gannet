using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Gannet.Core.Journal;
using Gannet.Core.Persistence;

namespace Gannet.Core.PiecePriority;

// TASK 0.87 (F6, §2.1 / R-87-05/06/07): versioned atomic store for the piece
// priority config + per-torrent engagements. Reuses the HealthStore/Store
// temp + File.Replace pattern. Missing, corrupt or newer-version documents are
// INERT + journal, never throwing and never silently clamping (G8 redaction).
public sealed class PiecePriorityStore
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOpts = AtomicFile.JsonOptions;

    private readonly string _path;
    private readonly TorrentJournal? _journal;
    private readonly object _gate = new();

    public PiecePriorityStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    public PiecePriorityState Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return PiecePriorityState.CreateDefault();
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return Invalid("empty_document");
                var doc = JsonSerializer.Deserialize<PiecePriorityState>(text, JsonOpts);
                if (doc is null) return Invalid("null_document");
                if (doc.Version > CurrentVersion) return Invalid("newer_version");
                var errors = doc.Config.Validate();
                if (errors.Count > 0) return Invalid(string.Join(";", errors));
                var engagements = doc.Engagements ?? new Dictionary<string, EngagementRecord>(StringComparer.OrdinalIgnoreCase);
                return new PiecePriorityState(doc.Version, doc.Config, engagements);
            }
            catch (Exception ex)
            {
                return Invalid(ex.GetType().Name);
            }
        }
    }

    public bool TrySave(PiecePriorityState state)
    {
        lock (_gate)
        {
            try
            {
                var toWrite = new PiecePriorityState(
                    Math.Max(state.Version, CurrentVersion), state.Config, state.Engagements);
                var errors = toWrite.Config.Validate();
                if (errors.Count > 0)
                {
                    _journal?.Append(JournalEvent.Create("piece.invalid_store",
                        evidence: new { event_kind = "save_rejected", reason = string.Join(";", errors),
                            path_redacted = JournalRedactor.RedactPath(_path) }));
                    return false;
                }
                AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(toWrite, JsonOpts));
                _journal?.Append(JournalEvent.Create("piece.config_changed",
                    evidence: new { event_kind = "saved", version = toWrite.Version,
                        engagement_count = toWrite.Engagements.Count,
                        path_redacted = JournalRedactor.RedactPath(_path) }));
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("piece.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name,
                        path_redacted = JournalRedactor.RedactPath(_path) }));
                return false;
            }
        }
    }

    private PiecePriorityState Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("piece.invalid_store",
            evidence: new { event_kind = "load_inert", reason, path_redacted = JournalRedactor.RedactPath(_path) }));
        // Inert: master off, version 0, no applies. Never a silent clamp.
        var inertConfig = PiecePriorityConfig.Default with { MasterEnabled = false };
        return new PiecePriorityState(0, inertConfig,
            new Dictionary<string, EngagementRecord>(StringComparer.OrdinalIgnoreCase));
    }
}
