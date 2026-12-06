# 14 — Drop acceptance contract (basket and list drops)

Status: **implemented, pending manual (Sandbox) verification.**
Scope: FF-0002 (floating basket) and the main list's own drag-over path.
This document is the source of truth for *when a drop is accepted, when it is
rejected, and how rejection is surfaced*. Automated proof: fixture-injected
classification in `DropPayloadClassifierTests` (474/474 Core suite green at
implementation time) plus a Release build with zero warnings/errors. Focus,
z-order and drag visuals can only be proven in Windows Sandbox — see
`MANUAL-TESTS.md`, section FF-0002.

## 1. What research says (accept vs reject must never look alike)

Drop-target guidance that this design follows:

- **Distinct signifiers for accept and reject.** NN/G's drag-and-drop guidance
  treats the active drop zone as something the user must *recognize* (dotted
  border, highlight, "magnetic" preview). The corollary nobody should break:
  an inactive or invalid target must read as *different*, never as a dimmed
  version of "accept me". (https://www.nngroup.com/articles/drag-drop)
- **State names beat color guesses.** Design systems model dropzones with
  explicit states — dragged-over / disabled / updating — each with its own
  modifier class and copy ("Drop file here to upload", disabled styling for
  updating). One shared visual for "hover" and "will not take this" trains the
  wrong muscle. (Queensland Government Design System, File upload component;
  https://www.designsystem.qld.gov.au/components/file-upload)
- **Say why, and say what to do next.** Upload UX guidance: rejections should
  state the problem specifically (wrong type, wrong shape) and point at the
  next action, not a generic "Invalid file". (figr.design File Upload UX
  patterns; https://figr.design/blog/file-upload-ux)
- **Specific, non-technical copy.** Error copy rules: clear problem, clear
  next step, simple language; "Unsupported file type. Please upload a JPG,
  PNG, or PDF" beats "Invalid file." (https://www.linkedin.com/pulse/upload-file-ui-design-components-states-error-handling-done-caymc)
- **Validate at the moment of decision, not after.** Instant (pre-transfer)
  validation is when the user can still fix things — reject at drag-over /
  drop time, before anything enters the queue. (https://blog.filestack.com/file-upload-ui-patterns-improve-completion-rates)
- **OS cursor is part of the contract.** OLE drag-and-drop: `DragDropEffects.None`
  renders the "not allowed" cursor. The app is correct to combine it with its
  own visual shell, but the shell alone is not sufficient feedback.

### What Dropbox itself does (observed patterns, summarized honestly)

Researched via Dropbox community/help pages and general third-party
commentary. Where Dropbox's exact mechanics are not publicly documented, this
document records the *pattern*, not a claimed spec:

- Dropbox web presents a **full-window accept overlay with a solid dashed
  "drop to upload" signifier** when a legal payload is dragged over the app —
  the overlay changes the canvas completely rather than nudging a small
  control. (Dropbox help/center pages; community reports of the overlay.)
- Anything illegitimate gets the **OS "no" cursor** — Dropbox does not soften
  the native cursor with a custom half-affordance.
- Rejections arrive **after the fact as explicit, actionable messages**
  rather than silent no-ops (e.g. "can't upload folders" class failures are
  surfaced as errors the user can read, not eaten).
- Dropbox Desktop drag-out/drag-in relies on the same OLE rules: legal
  targets get the copy cursor, illegal ones get `none`.

The transferrable lesson applied here: **the basket must (a) never silently
drop a payload, (b) never present reject as a dimmed accept, (c) state the
specific reason at the point of decision, and (d) keep the native
copy/no-drop cursor truthful.**

## 2. Acceptance / rejection matrix

Applies identically to (i) floating basket drag-over/drop and (ii) the main
list's drag-over. `Show Start Download Dialog` setting only changes what
*accepted* links do next; it never changes whether something is accepted.

| # | Payload at drop time | Verdict | What happens |
|---|---|---|---|
| 1 | HTTP/HTTPS URL text (address bar, a link, pasted prose containing one) | **Accept → link intake** | If `Show Start Download Dialog` ON: File Info dialog opens (owned, foregrounded, focused). If OFF: implicit capture via the standard intake. |
| 2 | `.url` Internet shortcut, alone or with other `.url`s, at least one with a usable HTTP/HTTPS `URL=` | **Accept → link intake** | Same as (1). |
| 3 | Mixed: ≥1 regular existing file + ≥1 `.url` shortcut | **Accept → file copy** | Regular files go through Local File copy; shortcuts are skipped with a status note ("N .url shortcut(s) skipped…"). |
| 4 | All existing, non-directory, non-`.url` files (1..n) | **Accept → file copy** | `AddLocalFileCopyAsync` per file; status reports copied/failed. |
| 5 | Any path is a **directory** | **Reject** `FolderInDrop` | No item is added. Reason: folders not supported; drop the files inside. |
| 6 | Any path **no longer exists** (deleted between pick and drop) | **Reject** `MissingFile` | No item is added. Reason names the missing file. |
| 7 | Only `.url` shortcuts, none with a usable link (missing/locked/malformed) | **Reject** `ShortcutWithoutLink` | No item is added. Reason: shortcut has no readable HTTP/HTTPS link. |
| 8 | `ftp://`, `magnet:`, `smb://`, any non-HTTP(S) absolute URI as text | **Reject** `UnsupportedScheme` | No item is added. Reason names the scheme and points at manual add with a configured connection. |
| 9 | Plain text, no URL of any scheme | **Reject** `NotADownloadLink` | No item is added. Reason: not a download link. |
| 10 | Empty/unknown payload (no text, no FileDrop) | **Reject** `EmptyPayload` | No item is added. Reason: unsupported item. |
| 11 | **Any payload while a File Info dialog is open** | **Reject** `PendingDialog` | No item is added, nothing is queued, basket stays dimmed/locked. Reason: finish the pending dialog first. |

Rules behind the matrix:

- **URL takes precedence** over a co-present FileDrop payload (link wins),
  matching the historic intake contract.
- **No partial processing of a mixed-invalid FileDrop**: one bad item
  (missing/folder) rejects the whole payload with a specific reason — never
  "some files arrived, some vanished".
- `.url` parsing reuses `ClipboardUrlExtractor.TryExtractFirst`, the same
  policy as clipboard capture: HTTP/HTTPS only, 300 ms regex timeout,
  trailing punctuation trimmed. Shortcut parsing shares that exact rule so
  drops and clipboard never disagree about what a link is.
- The classifier is **pure** (`DropPayloadClassifier.Classify`): no WPF, no
  statics, provable by unit test.

## 3. How rejection is shown (the "when not" surface)

| Surface | Valid drag-over | Invalid drag-over | Pending dialog |
|---|---|---|---|
| Border | 2 px accent (`DropBasketAccentBrush`) | 2 px solid red (`DropBasketRejectBrush`) | 1 px red tint (`DropBasketBlockedBrush`) |
| Opacity | 0.9 | 0.85 | 0.55 |
| Tooltip | "Release to add to Gannet" | The specific reason, verbatim from the classifier | "Finish the pending File Info dialog before dropping another item" |
| OS cursor | Copy | **Not-allowed** (`DragDropEffects.None`) | **Not-allowed** |

Plus, on the drop itself:

- Status bar text = the specific reason (same string as the tooltip).
- Audible alert (`SystemSounds.Exclamation`) — failures are never silent.
- Basket returns to its resting state (idle, or dimmed if the pending
  dialog is still open).

On accept: the normal intake runs; the basket returns to idle. Nothing about
the accept path changed semantically — only its visuals were made
distinguishable from rejection.

Main list drag-over uses the same verdict for its Copy/None cursor; the list
has no accept/reject shell of its own (the OS cursor plus the list's own
drop handling remain the signifier).

## 4. Architecture

```
DropTargetWindow (OLE events)              MainWindow (list drop)
        │ verdict = EvaluateDrop(data)  ── ─┤
        ▼                                     ▼
DropPayloadClassifier.Classify(text, paths, pendingDialog)   [Gannet.Core, pure]
        │
        ├── Accepted → URL intake (CaptureUrl / OpenFileInfoDialog) | file copy (AddLocalFileCopyAsync)
        └── Rejected(DropRejection) → StatusLine reason + beep + basket Reject/Blocked visual
```

`CanHandleDrop` (paste into `DragOver` for both surfaces) is
`EvaluateDrop(data).Accepted` — one source of truth for cursor truthfulness
and for what `OfferDroppedData` will actually do. No second copy of the rules.

Files:

- `src/Gannet.Core/Drop/DropPayloadClassifier.cs` — rules + reasons.
- `src/Gannet.Core/Engine/ClipboardUrlExtractor.cs` — shared HTTP(S)-URL policy.
- `src/Gannet.Core.Tests/DropPayloadClassifierTests.cs` — 14 fixture cases.
- `src/Gannet.Shell/DropTargetWindow.xaml.cs` — basket visual state machine.
- `src/Gannet.Shell/ThemeManager.cs` — `DropBasketRejectBrush`, `DropBasketBlockedBrush`.
- `src/Gannet.Shell/MainWindow.xaml.cs` — `EvaluateDrop`, verdict-driven intake.

## 5. Deliberately out of scope

- Recursive folder import, `file://` URLs, FTP URLs dropped on the basket
  (rejected with `UnsupportedScheme`; FTP remains an Add-URL/connections
  concern — that matches the existing clipboard policy, which only
  auto-accepts HTTP/HTTPS).
- Permanent `Topmost` removal/behavior change for the basket (it is a
  floating target by design; not part of this fix).
- Changing download semantics, duplicate handling, or the Add Later eager-row
  flow.
- Registering Dropbox/Store integrations (owner decision).

## 6. Verification

- Core suite: **474/474** (459 baseline + 15 new classifier tests; one
  initial failure in `OtherSchemesAreRejectedWithReason` led to widening the
  scheme-detection regex from `scheme://` to `scheme:` with a 2+ letter
  minimum, so `magnet:` is rejected as `UnsupportedScheme` while `C:\` stays
  plain text).
- Release build: 0 warnings / 0 errors.
- **Manual (owner, Sandbox): NOT YET VERIFIED.** The matrix, the red reject
  visual, the blocked visual, and the pending-dialog interaction are
  implemented but must be confirmed by running `MANUAL-TESTS.md` FF-0002 on a
  fresh Sandbox. No FF-0002 closure or evidence claim is made by this build.

## 7. Drag-out and list selection (2026-12-05)

Drag-out is the reverse direction and follows the same "never lie" rule.

- **Only complete payloads leave the app.** A row is offered only while it is
  `Completed` or `Seeding`. Running and Paused rows may have a partial target
  on disk, so they are skipped instead of copied as a truncated file.
- **Copy only.** The OLE effect is `Copy`; a shell target can never move a
  completed download out of its folder and break the row.
- **Multi-row.** Pressing a row that belongs to a multi-row selection drags
  every selected row as one `FileDrop` list. The selection is snapshotted in
  `PreviewMouseLeftButtonDown`, before WPF collapses an Extended selection to
  the pressed row. Missing, duplicate and incomplete rows are dropped from the
  list.
- **Partial drops are visible.** If some selected rows cannot be offered, the
  status line says how many files are being dragged and how many were skipped.
  If none qualify, the gesture declines with a status message rather than
  silently doing nothing.
- **One OLE drag at a time.** The drag is begun after releasing mouse capture
  and is queued on the dispatcher, so a completed drag never leaves the list's
  press gesture armed for the next press (the reported second-drag hang).

List selection is Explorer-style:

- Press on empty list space, or **Alt+press a row** when the list has no empty
  space, and drag a rectangle. Every realized row the rectangle intersects is
  selected; rows selected before they scroll out of view remain selected.
- **Ctrl or Shift** keeps the pre-gesture selection and adds to it. **Esc**
  cancels the marquee and restores the pre-gesture selection. A plain
  empty-space press clears the selection explicitly.
- Near the top or bottom edge the list auto-scrolls while the rectangle is
  held there.
- On release the status line reports the selected count, and it is an
  automation live region (`Polite`) so the change is announced.

Interactive proof: `tools/verify-drag-drop-ui.ps1` seeds an isolated profile,
launches the real Release app, and drives UIA + Win32 input through 18 checks:
empty-space marquee, two consecutive multi-file drags into two Explorer
folders, SHA-256 equality and source preservation, Ctrl+marquee, Esc restore,
and two consecutive OLE file drops into the app. It asserts
`IsHungAppWindow` is false after every gesture. The URL/File Info dialog path
is still covered only by contract tests; the script requires an interactive
desktop.
