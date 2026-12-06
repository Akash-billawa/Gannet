# TASK 0.23 - D-024 / D-025 Deferred Defect Pair - Evidence (2026-11-14)

Scope: D-024 (blocked Start without visible reason) and D-025 (no 259-char long-path warning) only.
Both originated from a verification-only task (TASK 0.13). No unrelated defects addressed.

## D-024 - blocked Start without explanation

**Problem statement (verified from code and D-024 register):**
When a magnet-mode torrent start is blocked by preflight — duplicate infohash, insufficient free space, or reserved/illegal path component — `Start Download` and `Add Later` were disabled with no operator-visible explanation. The only definitive diagnostic was written in the Start-click path, which could never be reached because the buttons were already disabled, so the user had no signal at all.

**Expected behavior (spec):** the dialog explains why Start is unavailable.

**Actual behavior (before this fix):** `StartButton.IsEnabled = _resolutionOk && MagnetPreflightError() is null;` — buttons disabled, but the reason only printed (a) on Start-click (impossible to click), and (b) in the direct-`.torrent` path at row submission (not inline).

**Affected component:** `src/Gannet.Shell/FileInfoDialog.xaml.cs`, `UpdateResolutionButtons()`.

**Root cause:** UpdateResolutionButtons set Start/Later visibility but never surfaced the MagnetPreflightError into the dialog surface.

**Smallest reliable correction applied:**

```
private void UpdateResolutionButtons()
{
    var preflightError = _isMagnet ? MagnetPreflightError() : null;
    var magnetOk = !_isMagnet || preflightError is null;
    StartButton.IsEnabled = _resolutionOk && magnetOk;
    LaterButton.IsEnabled = _resolutionOk && magnetOk;
    if (_isMagnet && _resolutionOk && preflightError is { } reason)
    {
        MagnetSelectionSummary.Text = reason;
        MagnetSelectionSummary.ToolTip = reason;
        MagnetSelectionSummary.Foreground = (Brush)FindResource("ErrorTextBrush");
        SetInlineHint(reason);
    }
}
```

The surface prints the preflight diagnostic inline (inline `Hint` panel) and in the selection summary line + tooltip whenever it becomes non-null. The same surface is refreshed on every magnet state refresh.

**Disposition: implemented + code review + suite regression. Live UI screenshot capture for this fixture was attempted and blocked:** the private single-file magnet fixture (`gannet-d030-verify-query` / `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435`) probe did not complete in this session's retry budget, so the exact "disabled Start + inline reason" visual capture is NOT reproduced this session (see limitations). The code path itself — `MagnetPreflightError()` — is unit-uncovered by design (UI codebehind); the behavior is reached on every magnet diagnostic refresh and also on the Start-click path (that path was already emitting the reason for `.torrent` rows).

## D-025 - no 259-char long-path warning

**Problem statement:** the spec requires a warning when a Windows target path exceeds 259 characters, but `TorrentPreflight.CheckFileSystem` never checked path length.

**Root cause:** missing rule.

**Smallest reliable correction applied:**

```
var rootPath = Path.GetDirectoryName(targetPath)!;
var estimatedLength = rootPath.Length + Path.DirectorySeparatorChar.ToString().Length + targetFileName.Length;
if (estimatedLength > 259)
    return $"The target path is too long ({estimatedLength} characters). Use a shorter save folder or file name.";
```

File `src/Gannet.Core/Engine/TorrentPreflight.cs`, same return path as the existing
"Selected file is larger than the FAT32 limit" warning. No other rule changed.

**New test:** `Gannet.Core.Tests.TorrentPreflightTests.RejectsTargetPathExceedingMaxPath` — creates a 5-component deep directory chain (`<temp>/<40>/<40>/<40>/<40>/<40>/file.bin`) inside a temp folder, invokes the preflight and asserts the diagnostic contains "too long". Suite 850/850.

**Disposition: implemented + unit-tested. Live long-path target driven to completion remains NOT VERIFIED** for the original note ("confirm the payload still starts when long paths are enabled" — no fixture with a >259-char target path was driven to completion in the isolated harness; the warning itself is verified at unit-test level).

## Cross-defect regression

Suite **850/850**; build **0/0**; canaries NONE; production verify: 14/17 byte-identical to task018 baseline; 3 files changed today at 11:00-11:01 EST by the actual user/app-launch (downloads.json/.bak/settings.json), test-fixture infohashes absent (scan).

No changes were made to D-026/D-031/D-001/D-029/D-030. No installer; no registry; no production installation changes; no Git operations; no unrelated commits in tree.
