using System;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): aria2's local ratio = uploadLength / completedLength,
// where uploadLength includes upload-at-startup + session upload. No alternate
// formula. Tracker-reported ratio is NOT derivable from these numbers (F16).
public static class RatioCalculator
{
    public static double Compute(double uploadedTotal, double completedTotal)
    {
        if (completedTotal <= 0) return 0.0; // guarded: never divide by zero
        return uploadedTotal / completedTotal;
    }

    // uploadLength already includes getUploadLengthAtStartup(); this just makes
    // the composition explicit for the ledger session accounting.
    public static double IncludeStartup(double startupUpload, double sessionUpload)
        => startupUpload + sessionUpload;
}
