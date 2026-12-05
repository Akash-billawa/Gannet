using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.Doctor;
using Gannet.Core.Engine;
using Gannet.Core.Journal;

namespace Gannet.Shell;

// TASK 0.76 (D5): read-only Doctor host. Builds a snapshot from the active
// profile; no auto-fix, no engine mutation.
public sealed class DoctorService : IDisposable
{
    private readonly TorrentJournal _journal;

    public DoctorService()
    {
        _journal = new TorrentJournal(Path.Combine(ProfileRoot.JournalRoot, "observer-journal.db"));
        Baseline = new NetworkBaselineStore(Path.Combine(ProfileRoot.Root, "network-baseline.json"));
        OneTests = new DoctorOneTestRegistry();
    }

    public NetworkBaselineStore Baseline { get; }
    public DoctorOneTestRegistry OneTests { get; }

    public DoctorCard Card(string torrentId, DoctorContext context)
    {
        var card = DiagnosisRanker.BuildCard(torrentId, context);
        _journal.Append(JournalEvent.Create("doctor.evaluated",
            evidence: new { torrent_id = torrentId, diagnosis_count = card.diagnoses.Count,
                verdict_summary = card.verdictSummary }));
        return card;
    }

    public OneTestResult RunTest(string testId, DoctorContext context)
    {
        var r = OneTests.Run(testId, context);
        _journal.Append(JournalEvent.Create("doctor.one_test_run",
            evidence: new { test_id = testId, result = r.Passed, requires_autonomy = r.RequiresAutonomy }));
        return r;
    }

    public void Dispose() => _journal.Dispose();
}
