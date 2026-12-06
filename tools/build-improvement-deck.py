"""Build the Gannet app-wide improvement deck.

Run: python tools/build-improvement-deck.py
Output: docs/presentation/Gannet-App-Improvement-Plan.pptx
"""

from pathlib import Path

from pptx import Presentation
from pptx.dml.color import RGBColor
from pptx.enum.text import MSO_ANCHOR, PP_ALIGN
from pptx.util import Emu, Inches, Pt

OUT = Path("docs/presentation/Gannet-App-Improvement-Plan.pptx")

BG = RGBColor(0x0E, 0x16, 0x21)
PANEL = RGBColor(0x16, 0x22, 0x2F)
PANEL_2 = RGBColor(0x1B, 0x2A, 0x3A)
TEXT = RGBColor(0xE6, 0xED, 0xF3)
MUTED = RGBColor(0x8F, 0xA3, 0xB8)
TEAL = RGBColor(0x2D, 0xD4, 0xBF)
AMBER = RGBColor(0xF5, 0x9E, 0x0B)
RED = RGBColor(0xEF, 0x44, 0x44)
GREEN = RGBColor(0x22, 0xC5, 0x5E)
BLUE = RGBColor(0x60, 0xA5, 0xFA)
WHITE = RGBColor(0xFF, 0xFF, 0xFF)

W, H = 13.333, 7.5

prs = Presentation()
prs.slide_width = Inches(W)
prs.slide_height = Inches(H)
BLANK = prs.slide_layouts[6]


def add_bg(slide):
    fill = slide.background.fill
    fill.solid()
    fill.fore_color.rgb = BG


def tx(slide, text, x, y, w, h, size=18, color=TEXT, bold=False,
       align=PP_ALIGN.LEFT, anchor=MSO_ANCHOR.TOP, italic=False, spacing=1.0):
    box = slide.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
    tf = box.text_frame
    tf.word_wrap = True
    tf.margin_left = 0
    tf.margin_right = 0
    tf.margin_top = 0
    tf.margin_bottom = 0
    tf.vertical_anchor = anchor
    p = tf.paragraphs[0]
    p.alignment = align
    p.line_spacing = spacing
    r = p.add_run()
    r.text = text
    r.font.name = "Segoe UI"
    r.font.size = Pt(size)
    r.font.bold = bold
    r.font.italic = italic
    r.font.color.rgb = color
    return box


def bullets(slide, items, x, y, w, h, size=18, color=TEXT, gap=8):
    box = slide.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
    tf = box.text_frame
    tf.word_wrap = True
    tf.margin_left = 0
    tf.margin_right = 0
    tf.margin_top = 0
    tf.margin_bottom = 0
    first = True
    for item in items:
        text = item[0]
        level = item[1] if len(item) > 1 else 0
        tint = item[2] if len(item) > 2 else color
        bold = item[3] if len(item) > 3 else False
        p = tf.paragraphs[0] if first else tf.add_paragraph()
        first = False
        p.level = level
        p.space_after = Pt(gap)
        p.line_spacing = 1.05
        prefix = "•  " if level == 0 else "–  "
        r = p.add_run()
        r.text = prefix + text
        r.font.name = "Segoe UI"
        r.font.size = Pt(size if level == 0 else size - 2)
        r.font.bold = bold
        r.font.color.rgb = tint
    return box


def panel(slide, x, y, w, h, fill=PANEL, line=None, radius=True):
    shape_type = 5 if radius else 1
    from pptx.enum.shapes import MSO_SHAPE
    shp = slide.shapes.add_shape(
        MSO_SHAPE.ROUNDED_RECTANGLE if radius else MSO_SHAPE.RECTANGLE,
        Inches(x), Inches(y), Inches(w), Inches(h))
    shp.fill.solid()
    shp.fill.fore_color.rgb = fill
    if line is None:
        shp.line.fill.background()
    else:
        shp.line.color.rgb = line
        shp.line.width = Pt(1)
    shp.shadow.inherit = False
    if radius:
        shp.adjustments[0] = 0.06
    return shp


def accent_bar(slide, x, y, h, color=TEAL):
    from pptx.enum.shapes import MSO_SHAPE
    shp = slide.shapes.add_shape(MSO_SHAPE.RECTANGLE, Inches(x), Inches(y), Inches(0.06), Inches(h))
    shp.fill.solid()
    shp.fill.fore_color.rgb = color
    shp.line.fill.background()
    return shp


def header(slide, kicker, title, number):
    add_bg(slide)
    tx(slide, kicker.upper(), 0.7, 0.38, 10.5, 0.3, 11, TEAL, True)
    tx(slide, title, 0.7, 0.7, 11.9, 0.8, 30, WHITE, True)
    line = slide.shapes.add_shape(1, Inches(0.7), Inches(1.53), Inches(11.95), Emu(12000))
    line.fill.solid()
    line.fill.fore_color.rgb = PANEL_2
    line.line.fill.background()
    tx(slide, "Gannet · app-wide improvement review", 0.7, 7.12, 7, 0.25, 9, MUTED)
    tx(slide, f"{number:02d}", 12.1, 7.08, 0.5, 0.3, 10, MUTED, align=PP_ALIGN.RIGHT)


def notes(slide, text):
    slide.notes_slide.notes_text_frame.text = text


def table(slide, data, x, y, w, col_widths, row_h=0.42, font=12, header_font=11):
    rows, cols = len(data), len(data[0])
    shape = slide.shapes.add_table(rows, cols, Inches(x), Inches(y), Inches(w), Inches(row_h * rows))
    tbl = shape.table
    for i, cw in enumerate(col_widths):
        tbl.columns[i].width = Inches(cw)
    for r in range(rows):
        tbl.rows[r].height = Inches(row_h)
        for c in range(cols):
            cell = tbl.cell(r, c)
            cell.margin_left = Inches(0.10)
            cell.margin_right = Inches(0.08)
            cell.margin_top = Inches(0.03)
            cell.margin_bottom = Inches(0.03)
            cell.vertical_anchor = MSO_ANCHOR.MIDDLE
            cell.fill.solid()
            cell.fill.fore_color.rgb = PANEL if r > 0 else PANEL_2
            tf = cell.text_frame
            tf.word_wrap = True
            p = tf.paragraphs[0]
            p.alignment = PP_ALIGN.LEFT
            run = p.add_run()
            run.text = str(data[r][c])
            run.font.name = "Segoe UI"
            run.font.size = Pt(header_font if r == 0 else font)
            run.font.bold = r == 0
            run.font.color.rgb = TEAL if r == 0 else TEXT
    return tbl


def card(slide, x, y, w, h, number, label, color=TEAL):
    panel(slide, x, y, w, h, PANEL)
    tx(slide, number, x + 0.18, y + 0.12, w - 0.36, 0.55, 30, color, True)
    tx(slide, label, x + 0.18, y + 0.72, w - 0.36, h - 0.8, 11, MUTED)


# ---------------------------------------------------------------- slide 1
s = prs.slides.add_slide(BLANK)
add_bg(s)
accent_bar(s, 0.0, 0.0, 7.5, TEAL)
tx(s, "INTERNAL ENGINEERING REVIEW · DECEMBER 2026", 1.0, 1.15, 10, 0.3, 12, TEAL, True)
tx(s, "Gannet", 0.95, 1.55, 11, 1.1, 66, WHITE, True)
tx(s, "App-wide improvement plan", 0.98, 2.62, 11, 0.7, 32, TEXT)
tx(s, "Six areas · evidence from code, tests and release artifacts", 1.0, 3.45, 11, 0.4, 15, MUTED)
for i, (label, color) in enumerate([("SAFETY", RED), ("PROOF", AMBER), ("STRUCTURE", TEAL)]):
    panel(s, 1.0 + i * 2.45, 4.55, 2.2, 0.55, PANEL)
    tx(s, label, 1.0 + i * 2.45, 4.70, 2.2, 0.3, 10, color, True, PP_ALIGN.CENTER)
tx(s, "Prepared from a source audit, ROADMAP_REMAINING_TASKS.md, TASK-0.82 evidence and the shipped test/CI surface.",
   1.0, 5.55, 11.2, 0.7, 12, MUTED)
notes(s, "This deck is an evidence-based engineering review, not a feature pitch. Every claim is traceable to a file, test or artifact listed in the appendix.")

# ---------------------------------------------------------------- slide 2
s = prs.slides.add_slide(BLANK)
header(s, "The verdict", "Capability is ahead of verifiability", 2)
tx(s, "Gannet is feature-rich. The release risk is not what it can do — it is what it claims to do without proof.",
   0.7, 1.72, 11.8, 0.65, 17, TEXT)
bullets(s, [
    ("Seven advanced features ship with incomplete telemetry, actuation or disclosure.", 0, TEXT, True),
    ("Six Shell files hold ~28,000 lines; one file holds 13,103 lines and 410 private methods.", 0, TEXT, True),
    ("3,519 tests exist, but 241 read source text instead of exercising behavior.", 0, TEXT, True),
], 0.7, 2.65, 11.8, 2.2, 17)
panel(s, 0.7, 5.05, 11.95, 1.25, PANEL, TEAL)
tx(s, "Recommendation: fix the safety claims first, freeze UI features long enough to refactor, then run the final soak on the shipped build.",
   1.0, 5.28, 11.3, 0.8, 17, WHITE, True)
notes(s, "Key finding: the gap is between shipped surface and proven behavior. Partial features include VPN Guard, Rules, Watchdog, Adaptive Peers, Health Score, Swarm Recovery and Piece Priority.")

# ---------------------------------------------------------------- slide 3
s = prs.slides.add_slide(BLANK)
header(s, "Method", "What was inspected", 3)
bullets(s, [
    ("Source: 200 Shell C# files, 75 XAML views, 341 test files, 3,519 [Fact]/[Theory] attributes.", 0),
    ("Roadmap: ROADMAP_REMAINING_TASKS.md §1A audit of half-completed tasks (0.82–0.89).", 0),
    ("Release evidence: TASK-0.82 RESULTS.md, S2 soak artifacts, phase-7 qualification soak.", 0),
    ("Operations: CI workflows, packaging, localization catalogs, accessibility attributes.", 0),
    ("Static metrics: line counts, private-method counts, source-reading test calls, RTL call sites.", 0),
], 0.7, 1.85, 7.0, 4.4, 16)
panel(s, 8.05, 1.85, 4.55, 4.35, PANEL)
tx(s, "Evidence discipline", 8.35, 2.08, 4.0, 0.35, 14, TEAL, True)
bullets(s, [
    ("No fabricated runtime numbers.", 0, MUTED),
    ("Pre-fix evidence is labelled pre-fix.", 0, MUTED),
    ("Absence of a signal is treated as Unknown, not zero.", 0, MUTED),
    ("Where code and roadmap disagree, code wins.", 0, MUTED),
], 8.35, 2.55, 3.95, 3.2, 13, MUTED)
notes(s, "The audit cross-checks roadmap claims against current code. For example, RulesHost supports a lane ID and hold reason, but DownloadManager still passes LaneId: null and does not supply a hold-reason provider in production.")

# ---------------------------------------------------------------- slide 4
s = prs.slides.add_slide(BLANK)
header(s, "Portfolio view", "Six areas, three risks that matter now", 4)
data = [
    ["Area", "Current state", "Risk"],
    ["Partial features", "7 advanced features are partial or limited", "HIGH"],
    ["Code structure", "~28k lines in six Shell files", "HIGH"],
    ["Release proof", "6h soak exists only on a pre-fix profile", "HIGH"],
    ["Test strategy", "High volume; brittle source-text contracts", "MEDIUM"],
    ["UX · a11y · i18n", "Keyboard marquee, RTL and dialogs incomplete", "MEDIUM"],
    ["Platform limits", "Documented; no hidden blockers", "LOW–MED"],
]
t = table(s, data, 0.7, 1.82, 11.95, [2.7, 7.0, 2.25], 0.55, 14, 12)
for r in (1, 2, 3):
    t.cell(r, 2).text_frame.paragraphs[0].runs[0].font.color.rgb = RED
for r in (4, 5):
    t.cell(r, 2).text_frame.paragraphs[0].runs[0].font.color.rgb = AMBER
for r in (6,):
    t.cell(r, 2).text_frame.paragraphs[0].runs[0].font.color.rgb = GREEN
notes(s, "Risk is release risk: likelihood of a user-visible failure or an unsupported claim, not code volume alone.")

# ---------------------------------------------------------------- slide 5
s = prs.slides.add_slide(BLANK)
header(s, "Area 1 · partial features", "Seven features are ahead of their evidence", 5)
data = [
    ["Feature", "What ships", "What is missing", "Risk"],
    ["VPN Guard", "Adapter loss → pause / restart", "200 ms killswitch; interface binding", "CRITICAL"],
    ["Rules (F18)", "Evaluate, act, edit, journal", "Lane/HoldReason; idle evaluation", "HIGH"],
    ["Watchdog (F25)", "Memory + connection pressure", "Disk free; gateway RTT", "HIGH"],
    ["Adaptive Peers", "Global concurrency ladder", "Per-peer RTT, choke, ban", "MEDIUM"],
    ["Health Score", "4-factor measured score", "Tracker health; swarm age", "MEDIUM"],
    ["Swarm Recovery", "Tracker substitution", "DHT rotation; PEX/LSD actions", "MEDIUM"],
    ["Piece Priority", "Rarest-first + head/tail", "Strict sequential", "LOW"],
]
t = table(s, data, 0.55, 1.72, 12.25, [2.35, 4.25, 4.45, 1.2], 0.5, 11.5, 10.5)
for r in range(1, 8):
    t.cell(r, 3).text_frame.paragraphs[0].runs[0].font.color.rgb = (
        RED if r == 1 else AMBER if r in (2, 3) else MUTED)
notes(s, "Sources: VpnGuardModel.cs honest-limits disclosure; RuleSnapshot/RulesHost and DownloadManager.cs:2498; ResourceSnapshot.cs fields; BalanceModel.cs disclosure; HealthModel.cs unknown factors; SwarmRecoveryModel.cs; PiecePriorityModel.cs.")

# ---------------------------------------------------------------- slide 6
s = prs.slides.add_slide(BLANK)
header(s, "Area 1 · safety", "VPN Guard: the label is stronger than the guarantee", 6)
panel(s, 0.7, 1.85, 6.4, 3.6, PANEL, RED)
tx(s, "What the code says", 1.0, 2.05, 5.8, 0.35, 13, RED, True)
bullets(s, [
    ("No 200 ms killswitch is achievable in v1.", 0, TEXT),
    ("Closure is a full engine restart: new PID, >1 s.", 0, TEXT),
    ("No socket- or interface-level binding exists.", 0, TEXT),
    ("Adapter loss is detected by the host, then routed through the Gate.", 0, TEXT),
], 1.0, 2.5, 5.75, 2.8, 14)
tx(s, "User expectation", 7.55, 1.85, 5.0, 0.3, 12, MUTED, True)
tx(s, "“VPN Guard” implies traffic cannot leak between adapter loss and pause.",
   7.55, 2.2, 4.9, 0.9, 17, WHITE, True)
tx(s, "Real behavior", 7.55, 3.25, 5.0, 0.3, 12, MUTED, True)
tx(s, "There is a restart-sized window where traffic can continue.",
   7.55, 3.6, 4.9, 0.9, 17, RED, True)
tx(s, "Fix now: rename or badge the feature, disclose the window, and add an explicit leak-window warning. Fix next: interface-bound engine start + adapter-loss leak test.",
   0.7, 5.7, 11.95, 0.8, 14, TEXT)
notes(s, "The disclosure is already written in VpnGuardModel.HonestLimitsDisclosure. The UI must surface it; a test must assert the disclosure. A 200 ms claim should be removed unless a socket-level mechanism is added.")

# ---------------------------------------------------------------- slide 7
s = prs.slides.add_slide(BLANK)
header(s, "Area 1 · automation", "Rules and Watchdog are wired — but not fully fed", 7)
panel(s, 0.7, 1.85, 5.8, 4.1, PANEL)
tx(s, "Rules (F18)", 0.98, 2.05, 5.2, 0.35, 15, TEAL, True)
bullets(s, [
    ("Production poll passes LaneId: null (DownloadManager.cs:2498).", 0, TEXT),
    ("No hold-reason provider is supplied in production.", 0, TEXT),
    ("Evaluation only runs while a torrent is polled; an environment-only rule never fires at idle.", 0, TEXT),
    ("Fix: pass the lane + hold reason; add an idle evaluation tick or state the scope in the UI.", 0, MUTED),
], 0.98, 2.5, 5.2, 3.2, 13)
panel(s, 6.85, 1.85, 5.8, 4.1, PANEL)
tx(s, "Watchdog (F25)", 7.13, 2.05, 5.2, 0.35, 15, TEAL, True)
bullets(s, [
    ("Measures connections, active count, leechers, working set.", 0, TEXT),
    ("No disk-free signal → cannot prevent disk fill.", 0, TEXT),
    ("No gateway RTT → cannot react to bufferbloat.", 0, TEXT),
    ("Fix: add DriveInfo free space as a hold signal; add RTT as a bounded follow-up.", 0, MUTED),
], 7.13, 2.5, 5.2, 3.2, 13)
notes(s, "The evaluator supports lane and hold reason, so this is a wiring fix, not a new feature. Watchdog's ResourceSnapshot record simply has no disk/RTT fields; adding disk free space is a contained Core + host change.")

# ---------------------------------------------------------------- slide 8
s = prs.slides.add_slide(BLANK)
header(s, "Area 2 · structure", "The main window is now a monolith", 8)
card(s, 0.7, 1.85, 2.85, 1.25, "13,103", "lines · MainWindow.xaml.cs", RED)
card(s, 3.7, 1.85, 2.85, 1.25, "410", "private methods · MainWindow", AMBER)
card(s, 6.7, 1.85, 2.85, 1.25, "5,261", "lines · DownloadManager.cs", AMBER)
card(s, 9.7, 1.85, 2.95, 1.25, "0", "TODO/FIXME markers in src/", MUTED)
bullets(s, [
    ("FileInfoDialog is 3,123 lines; SettingsDialog is 2,730; Shell has 75 XAML files.", 0),
    ("Every UI change touches shared state, dispatcher ordering and event wiring in one class.", 0),
    ("Source-text tests make refactoring look riskier than it is — and hide real behavior gaps.", 0),
    ("0 markers do not mean 0 debt; it means the debt is undocumented and invisible to tooling.", 0),
], 0.7, 3.45, 11.9, 2.4, 15)
panel(s, 0.7, 5.9, 11.95, 0.75, PANEL, TEAL)
tx(s, "Target: extract drag/drop, queue, sensor panels and dialog hosting into controllers; bring MainWindow under 5,000 lines before the next feature wave.",
   0.95, 6.06, 11.45, 0.45, 13, WHITE, True)
notes(s, "The six largest Shell files total ~28,000 lines. MainWindow alone is 595 KB. The drag/marquee work already showed the pattern: pure math extracted to DragSelection.cs with unit tests, while the state machine stayed behind.")

# ---------------------------------------------------------------- slide 9
s = prs.slides.add_slide(BLANK)
header(s, "Area 3 · release proof", "The 6-hour soak is real — but pre-fix", 9)
card(s, 0.7, 1.8, 2.8, 1.1, "6.02 h", "wall clock · TASK 0.82", TEAL)
card(s, 3.65, 1.8, 2.8, 1.1, "361", "ticks · 0 idle RPC", TEAL)
card(s, 6.6, 1.8, 2.8, 1.1, "0.0216%", "CPU of one core", GREEN)
card(s, 9.55, 1.8, 3.1, 1.1, "207.3", "KiB/day · under 256 budget", GREEN)
bullets(s, [
    ("14/14 boundary crossings applied with engine read-back; working set decreased over the run.", 0),
    ("But the run used the pre-fix 60 s tick profile. The shipped 1 s driver has not been soaked.", 0, AMBER),
    ("R-82-04 is deferred by owner directive, not waived. S2-conforming.json is currently a 0.04 h smoke — do not cite it.", 0, AMBER),
    ("Main Queue: 101/101 queue tests, including a new Main Queue drain/protection test; no UI Start/Stop test yet.", 0),
], 0.7, 3.15, 11.9, 2.4, 14)
panel(s, 0.7, 5.75, 11.95, 0.8, PANEL, AMBER)
tx(s, "Release gate: one ≥6 h run on the shipped 1 s-driver build, with the artifact filed against the exact commit.",
   0.95, 5.94, 11.45, 0.45, 14, WHITE, True)
notes(s, "Measured pre-fix: 6.019971h, 361 ticks, 14 applies, 0 idle RPC, CPU 0.0216%, WS 13.8 MB → 13.26 MB, journal 207.3 KiB/day (physical, post-correction). The audit explicitly says these numbers must not cover the shipped 1s driver.")

# ---------------------------------------------------------------- slide 10
s = prs.slides.add_slide(BLANK)
header(s, "Area 4 · testing", "High volume, uneven proof", 10)
card(s, 0.7, 1.82, 2.8, 1.15, "3,519", "test attributes", TEAL)
card(s, 3.65, 1.82, 2.8, 1.15, "341", "test files", TEAL)
card(s, 6.6, 1.82, 2.8, 1.15, "241", "source-text reads", RED)
card(s, 9.55, 1.82, 3.1, 1.15, "2", "CI workflows", AMBER)
bullets(s, [
    ("96 test files use File.ReadAllText; several “UI tests” assert that strings exist in MainWindow.xaml.cs.", 0),
    ("No CI coverage for Main Queue Start/Stop, pause/resume, scheduler or restart persistence.", 0),
    ("Drag/drop live suite is manual and flaky under synthetic input; schedule and QR tests have flaked.", 0),
    ("Keep source contracts for invariants. Move the top user paths to behavior/integration tests.", 0, MUTED),
], 0.7, 3.25, 11.9, 2.5, 14)
panel(s, 0.7, 5.85, 11.95, 0.7, PANEL, TEAL)
tx(s, "First conversion targets: queue controls, main-window selection/drag, File Info dialog, scheduler boundary behavior.",
   0.95, 6.0, 11.45, 0.4, 13, WHITE, True)
notes(s, "The test suite is large, but behavior coverage is concentrated in Core. Shell tests often read source because constructing the window is hard. That is a design symptom, not just a test-style choice.")

# ---------------------------------------------------------------- slide 11
s = prs.slides.add_slide(BLANK)
header(s, "Area 5 · UX, accessibility, i18n", "Broad surface, incomplete edges", 11)
bullets(s, [
    ("1,409 localization keys across 5 languages; 75 XAML views.", 0),
    ("RTL: only 4 real flow-direction call sites; documentation says RTL is not offered.", 0, AMBER),
    ("Secondary dialog bodies and error wording remain English; number/date/currency formatting is not locale-specific.", 0, AMBER),
    ("Keyboard: Ctrl+A, Space, Enter, Delete work. Marquee selection is mouse-only; the status line is the only live region.", 0),
    ("Accessibility names are widespread (203 in Settings, 71 in MainWindow), but keyboard equivalence and announcements lag.", 0, MUTED),
], 0.7, 1.85, 11.9, 3.6, 15)
panel(s, 0.7, 5.35, 5.9, 1.4, PANEL)
tx(s, "Do next", 0.95, 5.5, 5.3, 0.3, 12, TEAL, True)
tx(s, "Keyboard marquee + RTL smoke test + localize the File Info and Settings dialogs.",
   0.95, 5.85, 5.35, 0.75, 13, TEXT)
panel(s, 6.75, 5.35, 5.9, 1.4, PANEL)
tx(s, "Do not claim", 7.0, 5.5, 5.3, 0.3, 12, AMBER, True)
tx(s, "“Fully localized” or “accessible” until the keyboard path, RTL and dialog copy are covered.",
   7.0, 5.85, 5.35, 0.75, 13, TEXT)
notes(s, "Localization is real for the main window and five catalogs. The gap is RTL, secondary dialogs, formatting and keyboard parity. The docs already disclose the RTL and secondary-dialog limits, which is the right starting point.")

# ---------------------------------------------------------------- slide 12
s = prs.slides.add_slide(BLANK)
header(s, "Area 6 · platform & operations", "Known limits are acceptable — if they stay visible", 12)
data = [
    ["Limit", "Impact", "Posture"],
    ["No cleartext HTTP/2 (h2c)", "Plain HTTP stays HTTP/1.1", "Document"],
    ["No FTPS / SFTP / recursive FTP mirror", "FTP is download + listing only", "Document"],
    ["Update check has no public feed", "Opt-in check cannot ship as-is", "Owner decision"],
    ["Old test profiles are not pruned", "Temp disk growth over time", "Add cleanup"],
    ["Graft index is stale", "Code navigation points at old paths", "Regenerate"],
    ["Roadmap/test counts drift", "Planning data loses trust", "Refresh with release"],
]
table(s, data, 0.7, 1.78, 11.95, [4.4, 5.4, 2.15], 0.55, 13, 11)
tx(s, "None of these is a hidden blocker. The risk is presenting a documented limit as a delivered capability.",
   0.7, 5.92, 11.9, 0.5, 14, MUTED, True)
notes(s, "These are explicitly listed in the changelog and roadmap. The action is operational discipline: keep the limits in the release notes and do not let the roadmap's stale counts drive commitments.")

# ---------------------------------------------------------------- slide 13
s = prs.slides.add_slide(BLANK)
header(s, "Priority", "What to do, in order", 13)
data = [
    ["When", "Work", "Why"],
    ["Now · 0–2 weeks", "VPN disclosure + Rules lane/hold + Watchdog disk", "Closes the highest-risk honesty gaps"],
    ["Now · 0–2 weeks", "Main Queue UI Start/Stop + restart test", "Proves the queue users actually use"],
    ["Next · 30–60 days", "Extract 5 controllers from MainWindow", "Makes every later change cheaper"],
    ["Next · 30–60 days", "Convert top 20 source-text tests to behavior", "Turns tests into regression proof"],
    ["Next · 60–90 days", "RTL + keyboard marquee + dialog localization", "Closes the UX/accessibility gap"],
    ["Release gate", "≥6 h soak on shipped 1 s driver", "Satisfies R-82-04 without reinterpretation"],
    ["Later", "Peers, health, swarm, sequential; FTPS/SFTP/h2c", "Feature depth after the foundation"],
]
table(s, data, 0.55, 1.72, 12.25, [2.1, 6.0, 4.15], 0.55, 12, 10.5)
notes(s, "Sequencing matters: the safety disclosure and Rules/Watchdog fixes are small and high-value; the refactor should not wait for the final soak, but the soak must run before release.")

# ---------------------------------------------------------------- slide 14
s = prs.slides.add_slide(BLANK)
header(s, "Execution", "A 90-day workstream plan", 14)
streams = [
    ("A · Safety truth", "Weeks 1–3", "VPN badge + leak-window test · Rules lane/hold · Watchdog disk pressure", RED),
    ("B · Queue proof", "Weeks 1–4", "Main Queue UI Start/Stop, pause/resume, scheduler, restart persistence", AMBER),
    ("C · Refactor", "Weeks 4–8", "Extract drag/drop, queue, sensors, dialogs, navigation from MainWindow", TEAL),
    ("D · Test conversion", "Weeks 4–10", "20 source-text tests → behavior tests; flake budget; CI UI job", BLUE),
    ("E · UX/i18n", "Weeks 6–12", "RTL smoke, keyboard marquee, File Info/Settings localization", GREEN),
]
y = 1.8
for name, when, detail, color in streams:
    panel(s, 0.7, y, 11.95, 0.88, PANEL)
    accent_bar(s, 0.7, y, 0.88, color)
    tx(s, name, 0.95, y + 0.12, 2.5, 0.3, 14, color, True)
    tx(s, when, 0.95, y + 0.46, 2.5, 0.25, 10, MUTED)
    tx(s, detail, 3.65, y + 0.20, 8.7, 0.5, 12, TEXT)
    y += 1.0
notes(s, "Workstream A and B can run in parallel. C should start once A/B land, because both touch MainWindow; freeze new MainWindow features during C.")

# ---------------------------------------------------------------- slide 15
s = prs.slides.add_slide(BLANK)
header(s, "Decisions", "Three calls the owner must make", 15)
items = [
    ("1", "Finish or label?", "Recommendation: label VPN Guard now; finish VPN interface binding, Rules wiring and Watchdog disk in the next cycle."),
    ("2", "Freeze UI features for the refactor?", "Recommendation: 4-week freeze on MainWindow features while controllers are extracted."),
    ("3", "Accept a manual UI gate?", "Recommendation: invest in a deterministic harness; manual-only proof will not survive release cadence."),
]
y = 1.85
for num, title, body in items:
    panel(s, 0.7, y, 11.95, 1.4, PANEL)
    tx(s, num, 0.95, y + 0.26, 0.6, 0.6, 28, TEAL, True)
    tx(s, title, 1.65, y + 0.18, 4.0, 0.35, 15, WHITE, True)
    tx(s, body, 1.65, y + 0.60, 10.6, 0.65, 12, MUTED)
    y += 1.55
notes(s, "These are the decisions that unblock the plan. Without them, the default is to keep adding features on top of unproven ones.")

# ---------------------------------------------------------------- slide 16
s = prs.slides.add_slide(BLANK)
header(s, "Definition of done", "Measure the improvement, not the activity", 16)
data = [
    ["Metric", "Target"],
    ["Safety claims with disclosure + test", "100% (VPN, Rules, Watchdog)"],
    ["Main Queue UI scenarios", "8/8 (start, stop, pause, resume, schedule, restart)"],
    ["MainWindow.xaml.cs", "< 5,000 lines"],
    ["Source-text test files", "< 50 (from 96)"],
    ["Consecutive flake-free full runs", "20"],
    ["Shipped-build soak", "≥ 6 h, 0 idle RPC, budgets met"],
    ["RTL + keyboard marquee", "Smoke-tested on all 5 locales"],
]
table(s, data, 0.7, 1.82, 11.9, [7.2, 4.7], 0.52, 14, 11)
tx(s, "If a metric cannot be measured from an artifact, it is not a release criterion.",
   0.7, 6.15, 11.9, 0.4, 13, MUTED, True)
notes(s, "These targets are intentionally few. They cover the three high risks and the two medium ones without turning the plan into a wish list.")

# ---------------------------------------------------------------- slide 17
s = prs.slides.add_slide(BLANK)
header(s, "Appendix", "Evidence index", 17)
col1 = [
    ("ROADMAP_REMAINING_TASKS.md", "§1A half-completed audit"),
    ("docs/evidence/TASK-0.82/RESULTS.md", "6.02 h soak + R-82-04 ledger"),
    ("docs/evidence/TASK-0.82/integration/", "S2 artifacts + journal audit"),
    ("src/Gannet.Core/VpnGuard/VpnGuardModel.cs", "200 ms disclosure"),
    ("src/Gannet.Shell/DownloadManager.cs", "RulesPollObservation · line 2498"),
    ("src/Gannet.Core/Watchdog/ResourceSnapshot.cs", "signal fields"),
]
col2 = [
    ("src/Gannet.Shell/MainWindow.xaml.cs", "13,103 lines · 410 methods"),
    ("src/Gannet.Core/Rules/RuleEvaluator.cs", "three-valued fact evaluation"),
    ("src/Gannet.Core/Health/HealthModel.cs", "tracker/swarm-age unknown"),
    ("src/Gannet.Core/Balance/BalanceModel.cs", "global-only disclosure"),
    ("src/Gannet.Core/PiecePriority/PiecePriorityModel.cs", "sequential deferred"),
    (".github/workflows/", "2 workflows · UI manual"),
]
for i, (path, detail) in enumerate(col1):
    tx(s, path, 0.7, 1.8 + i * 0.78, 5.7, 0.3, 10, TEAL, True)
    tx(s, detail, 0.7, 2.06 + i * 0.78, 5.7, 0.3, 9, MUTED)
for i, (path, detail) in enumerate(col2):
    tx(s, path, 6.8, 1.8 + i * 0.78, 5.8, 0.3, 10, TEAL, True)
    tx(s, detail, 6.8, 2.06 + i * 0.78, 5.8, 0.3, 9, MUTED)
tx(s, "Generated 2026-12-05 · source audit only · no runtime benchmark claimed beyond cited artifacts.",
   0.7, 6.7, 11.9, 0.3, 10, MUTED, italic=True)
notes(s, "Every slide maps back to one of these files. The deck deliberately avoids unsourced numbers.")

OUT.parent.mkdir(parents=True, exist_ok=True)
prs.save(OUT)
print(f"wrote {OUT} ({OUT.stat().st_size} bytes, {len(prs.slides)} slides)")
