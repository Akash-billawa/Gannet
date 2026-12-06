# DP-73-10 - observed

PASS 2026-11-28 (live). The real cache `blobs` directory was replaced by a file; `OnMetadataResolved` returned false and parked with `metadata_cache_failed`, `RequestRelease` was refused, journal `metadata.cache_failed` was written, and the gated `ContinueWithoutCache` moved the attempt to `Scanned` with the override event. See `../../R-73-02-live-2026-11-28.md`.
