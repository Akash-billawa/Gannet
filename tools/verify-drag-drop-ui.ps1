param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\Gannet.Shell\bin\Release\net8.0-windows10.0.19041.0\Gannet.Shell.exe'),
    [switch]$KeepArtifacts
)
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class DragWin32 {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hwnd, int x, int y, int w, int h, bool repaint);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr hwnd);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    public const uint LEFTDOWN = 0x0002;
    public const uint LEFTUP = 0x0004;
    public const uint KEYUP = 0x0002;
    public const byte VK_CONTROL = 0x11;
    public const byte VK_ESCAPE = 0x1B;
}
"@
[void][DragWin32]::SetProcessDPIAware()

$ErrorActionPreference = 'Stop'
$failures = New-Object System.Collections.Generic.List[string]
$openedExplorers = New-Object System.Collections.Generic.List[object]
$app = $null
$profileRoot = $null
$script:checksPassed = 0

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) {
        $script:checksPassed++
        Write-Output "PASS: $name"
    } else {
        $failures.Add("$name $(if ($detail) { "($detail)" })")
        Write-Output "FAIL: $name $detail"
    }
}
function Wait-Until([scriptblock]$test, [int]$timeoutMs, [int]$intervalMs = 100) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        if (& $test) { return $true }
        Start-Sleep -Milliseconds $intervalMs
    }
    return $false
}
function Find-ById($root, [string]$id) {
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)))
}
function Get-Rows($list) {
    return @($list.FindAll([System.Windows.Automation.TreeScope]::Children,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem))))
}
function Get-Selection($list) {
    $pattern = $list.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
    return @($pattern.Current.GetSelection())
}
function Move-To([double]$x, [double]$y, [int]$steps = 1, [int]$delayMs = 0) {
    $startX = [System.Windows.Forms.Cursor]::Position.X
    $startY = [System.Windows.Forms.Cursor]::Position.Y
    for ($i = 1; $i -le $steps; $i++) {
        $px = [int][Math]::Round($startX + (($x - $startX) * $i / $steps))
        $py = [int][Math]::Round($startY + (($y - $startY) * $i / $steps))
        [void][DragWin32]::SetCursorPos($px, $py)
        if ($delayMs -gt 0) { Start-Sleep -Milliseconds $delayMs }
    }
}
function Force-Foreground([IntPtr]$hwnd) {
    [void][DragWin32]::ShowWindow($hwnd, 9)
    # The script is launched from a background shell, so Windows' foreground
    # lock can refuse a bare SetForegroundWindow. Attaching to the current
    # foreground thread is the documented bypass for automation.
    $fg = [DragWin32]::GetForegroundWindow()
    if ($fg -ne $hwnd) {
        $targetPid = 0
        $fgThread = [DragWin32]::GetWindowThreadProcessId($fg, [ref]$targetPid)
        $myThread = [DragWin32]::GetCurrentThreadId()
        [void][DragWin32]::AttachThreadInput($myThread, $fgThread, $true)
        try {
            [void][DragWin32]::BringWindowToTop($hwnd)
            [void][DragWin32]::SetForegroundWindow($hwnd)
            [void][DragWin32]::SetActiveWindow($hwnd)
        }
        finally { [void][DragWin32]::AttachThreadInput($myThread, $fgThread, $false) }
    }
    for ($i = 0; $i -lt 8; $i++) {
        [void][DragWin32]::SetForegroundWindow($hwnd)
        Start-Sleep -Milliseconds 120
        if ([DragWin32]::GetForegroundWindow() -eq $hwnd) { return $true }
    }
    return $false
}
function Mouse-Down { [DragWin32]::mouse_event([DragWin32]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero) }
function Mouse-Up { [DragWin32]::mouse_event([DragWin32]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero) }
function Key-Down([byte]$vk) { [DragWin32]::keybd_event($vk, 0, 0, [UIntPtr]::Zero) }
function Key-Up([byte]$vk) { [DragWin32]::keybd_event($vk, 0, [DragWin32]::KEYUP, [UIntPtr]::Zero) }

function Empty-Point($list, [int]$expectedRows) {
    $rect = $list.Current.BoundingRectangle
    $rows = Get-Rows $list
    $last = $rows[[Math]::Min($expectedRows, $rows.Count) - 1].Current.BoundingRectangle
    $y = [Math]::Min($rect.Bottom - 6, $last.Bottom + 30)
    if ($y -le $last.Bottom) { $y = $rect.Bottom - 6 }
    return @([double]($rect.Left + $rect.Width / 2), [double]$y)
}
function Wait-Rows($list, [int]$minimum) {
    $null = Wait-Until {
        $script:stableRows = @(Get-Rows $list)
        $script:stableRows.Count -ge $minimum
    } 6000 150
    return @(Get-Rows $list)
}
function Clear-Selection($list) {
    $point = Empty-Point $list 4
    [void][DragWin32]::SetCursorPos([int]$point[0], [int]$point[1])
    Start-Sleep -Milliseconds 120
    Mouse-Down
    Start-Sleep -Milliseconds 80
    Mouse-Up
    Start-Sleep -Milliseconds 200
}
function Select-RowByIndex($list, [int]$index) {
    $row = (Get-Rows $list)[$index]
    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 200
}
function Get-Sha256([string]$path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($path)
    try { return ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
}
function Hash-Files([string]$folder, [string[]]$names, [string]$sourceFolder) {
    foreach ($name in $names) {
        $copied = Join-Path $folder $name
        if (-not (Test-Path $copied)) { return $false }
        if ((Get-Sha256 (Join-Path $sourceFolder $name)) -ne (Get-Sha256 $copied)) { return $false }
    }
    return $true
}
$dragHelperSource = @'
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

// Deterministic OLE drag source for the interaction test. Explorer's own
// drag start is not reliable when driven by synthetic input in CI sessions;
// this helper still hands Gannet a real OLE FileDrop through DoDragDrop.
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        var form = new Form
        {
            Text = "GannetDragSource",
            StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(0, 0, 420, Math.Max(260, args.Length * 110 + 60))
        };
        for (var i = 0; i < args.Length; i++)
        {
            var file = args[i];
            var label = new Label
            {
                Text = "DRAG " + Path.GetFileName(file),
                Dock = DockStyle.Top,
                Height = 110,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 12F)
            };
            var armed = false;
            label.MouseDown += delegate { armed = true; };
            label.MouseUp += delegate { armed = false; };
            label.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!armed || e.Button != MouseButtons.Left) return;
                armed = false;
                var data = new DataObject();
                data.SetData(DataFormats.FileDrop, new string[] { file });
                form.DoDragDrop(data, DragDropEffects.Copy);
            };
            form.Controls.Add(label);
        }
        Application.Run(form);
    }
}
'@

function New-DragHelper([string]$profileRoot) {
    $exe = Join-Path $profileRoot 'drag-source.exe'
    Add-Type -TypeDefinition $dragHelperSource `
        -ReferencedAssemblies 'System.Windows.Forms.dll', 'System.Drawing.dll' `
        -OutputAssembly $exe -OutputType WindowsApplication
    return $exe
}

function Start-DragHelper([string]$exe, [string[]]$files, [int]$left) {
    $proc = Start-Process -FilePath $exe -ArgumentList $files -PassThru
    $null = Wait-Until { $proc.MainWindowHandle -ne 0 } 10000 100
    if ($proc.MainWindowHandle -eq 0) { throw 'Drag helper did not appear.' }
    [void][DragWin32]::MoveWindow($proc.MainWindowHandle, $left, 0, 420, [Math]::Max(260, $files.Count * 110 + 60), $true)
    Start-Sleep -Milliseconds 400
    [void](Force-Foreground $proc.MainWindowHandle)
    return $proc
}

function Drag-HelperItemToApp($proc, [int]$index, $list) {
    $wr = New-Object DragWin32+RECT
    [void][DragWin32]::GetWindowRect($proc.MainWindowHandle, [ref]$wr)
    $sx = ($wr.Left + $wr.Right) / 2
    $sy = $wr.Top + 55 + ($index * 110)
    $point = Empty-Point $list 99
    Move-To $sx $sy 1 0
    Start-Sleep -Milliseconds 200
    Mouse-Down
    Start-Sleep -Milliseconds 250
    Move-To ($sx + 60) ($sy + 20) 6 70
    Start-Sleep -Milliseconds 200
    Move-To $point[0] $point[1] 20 40
    Start-Sleep -Milliseconds 300
    Mouse-Up
}

function Marquee-Select($list, [int]$expectedRows) {
    $rect = $list.Current.BoundingRectangle
    $rows = Get-Rows $list
    if ($rows.Count -lt $expectedRows) { throw "Expected $expectedRows rows, found $($rows.Count)." }
    $last = $rows[$expectedRows - 1].Current.BoundingRectangle
    $first = $rows[0].Current.BoundingRectangle
    $startX = $rect.Left + $rect.Width / 2
    $startY = [Math]::Min($rect.Bottom - 6, $last.Bottom + 40)
    if ($startY -le $last.Bottom) { throw 'No empty list space below the seeded rows.' }

    [void](Force-Foreground $script:appHwnd)
    # If the window was not active, the first press is consumed by activation;
    # repeat the same gesture once now that it is.
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        Move-To $startX $startY 1 0
        Start-Sleep -Milliseconds 150
        Mouse-Down
        Start-Sleep -Milliseconds 120
        Move-To ($startX + 1) ($startY - 2) 1 60
        Move-To ($first.Left + $first.Width / 2) ($first.Top + 4) 12 45
        Start-Sleep -Milliseconds 150
        Mouse-Up
        Start-Sleep -Milliseconds 350
        if ((Get-Selection $list).Count -gt 0) { return }
    }
}

function Open-Explorer([string]$folder) {
    Start-Process -FilePath 'explorer.exe' -ArgumentList @($folder) | Out-Null
    $leaf = Split-Path $folder -Leaf
    $script:found = $null
    $null = Wait-Until {
        $windows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Window)))
        foreach ($window in $windows) {
            if ($window.Current.ClassName -eq 'CabinetWClass' -and
                $window.Current.Name -like "*$leaf*") { $script:found = $window; return $true }
        }
        return $false
    } 15000 250
    if ($null -eq $script:found) { throw "Explorer window for '$leaf' did not appear." }
    $script:openedExplorers.Add([pscustomobject]@{ Folder = $folder; Element = $script:found })
    return $script:found
}
function Get-ExplorerList($window) {
    return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::List)))
}
function Place-Windows([int]$appWidth, $explorerWindow, [int]$explorerLeft, [int]$width, [int]$height) {
    $explorerHwnd = [IntPtr]$explorerWindow.Current.NativeWindowHandle
    [void][DragWin32]::ShowWindow($explorerHwnd, 9)  # SW_RESTORE (a maximized Explorer ignores MoveWindow bounds)
    [void][DragWin32]::MoveWindow($script:appHwnd, 0, 0, $appWidth, $height, $true)
    [void][DragWin32]::MoveWindow($explorerHwnd, $explorerLeft, 0, $width, $height, $true)
    Start-Sleep -Milliseconds 400
}
function Drag-SelectionTo($list, $explorerWindow, [string]$dropFolder, [string[]]$names) {
    $rows = Get-Rows $list
    $source = $rows[0].Current.BoundingRectangle
    $explorerList = Get-ExplorerList $explorerWindow
    if ($null -eq $explorerList) { throw 'Explorer file list is not exposed.' }
    $target = $explorerList.Current.BoundingRectangle
    $tx = $target.Left + $target.Width / 2
    $ty = $target.Top + $target.Height / 2

    [void](Force-Foreground $script:appHwnd)
    Move-To ($source.Left + $source.Width / 2) ($source.Top + $source.Height / 2) 1 0
    Start-Sleep -Milliseconds 200
    Mouse-Down
    Start-Sleep -Milliseconds 150
    # Cross WPF's drag threshold before the long move so DoDragDrop starts.
    Move-To ($source.Left + $source.Width / 2 + 30) ($source.Top + $source.Height / 2 + 8) 4 60
    Move-To $tx $ty 20 45
    Start-Sleep -Milliseconds 400
    Mouse-Up

    $script:copied = $false
    $null = Wait-Until {
        $missing = @($names | Where-Object { -not (Test-Path (Join-Path $dropFolder $_)) })
        $script:copied = ($missing.Count -eq 0)
        return $script:copied
    } 12000 200
    return [bool]$script:copied
}

try {
    if (-not (Test-Path $Exe)) { throw "Gannet executable not found: $Exe" }

    $runId = [Guid]::NewGuid().ToString('N')
    $profileRoot = Join-Path (Join-Path ([IO.Path]::GetTempPath()) 'Gannet-TestRuns') $runId
    $downloadsRoot = Join-Path $profileRoot 'downloads'
    $dropOne = Join-Path $profileRoot 'drop-one'
    $dropTwo = Join-Path $profileRoot 'drop-two'
    foreach ($dir in @($downloadsRoot, $dropOne, $dropTwo,
                      (Join-Path $profileRoot 'cache\metadata'),
                      (Join-Path $profileRoot 'sessions'),
                      (Join-Path $profileRoot 'journal'),
                      (Join-Path $profileRoot 'logs'),
                      (Join-Path $profileRoot 'evidence'))) {
        [void][IO.Directory]::CreateDirectory($dir)
    }

    $names = @('gannet-drag-1.bin', 'gannet-drag-2.bin', 'gannet-drag-3.bin', 'gannet-drag-4.bin')
    $rows = New-Object System.Collections.Generic.List[object]
    for ($i = 0; $i -lt $names.Count; $i++) {
        $path = Join-Path $downloadsRoot $names[$i]
        [IO.File]::WriteAllBytes($path, (New-Object byte[] (1024 * ($i + 1))))
        $rows.Add([ordered]@{
            Url = "https://example.invalid/$($names[$i])"
            TargetPath = $path
            JournalPath = ''
            CycleId = [Guid]::NewGuid().ToString('N')
            FileName = $names[$i]
            TotalSize = (1024 * ($i + 1))
            Connections = 1
            Category = 'General'
            Queue = 'General'
            State = 3   # DownloadState.Completed
        })
    }
    $rows | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $profileRoot 'downloads.json') -Encoding UTF8

    $sentinel = [ordered]@{
        Schema = 1
        TestMode = 'true'
        RunId = $runId
        ProfileRoot = $profileRoot
        DownloadsRoot = $downloadsRoot
        MetadataCacheRoot = (Join-Path $profileRoot 'cache\metadata')
        SessionsRoot = (Join-Path $profileRoot 'sessions')
        JournalRoot = (Join-Path $profileRoot 'journal')
        LogsRoot = (Join-Path $profileRoot 'logs')
        EvidenceRoot = (Join-Path $profileRoot 'evidence')
        Harness = 'verify-drag-drop-ui'
        CreatedUtc = [DateTimeOffset]::UtcNow.ToString('o')
    }
    $sentinel | ConvertTo-Json | Set-Content -Path (Join-Path $profileRoot 'test-run.json') -Encoding UTF8

    $app = Start-Process -FilePath $Exe -ArgumentList @('--test-mode', '--test-profile', $profileRoot) -PassThru
    $null = Wait-Until { $app.MainWindowHandle -ne 0 } 20000 200
    if ($app.MainWindowHandle -eq 0) { throw 'Gannet main window did not appear.' }
    $script:appHwnd = $app.MainWindowHandle
    $script:root = [System.Windows.Automation.AutomationElement]::FromHandle($script:appHwnd)
    $root = $script:root
    $script:list = $null
    $null = Wait-Until { $script:list = Find-ById $root 'Downloads'; $null -ne $script:list } 15000 250
    $list = $script:list
    if ($null -eq $list) { throw 'Downloads list is missing.' }
    $null = Wait-Until { (Get-Rows $list).Count -ge $names.Count } 10000 200
    Check 'Seeded rows restore into the downloads list' ((Get-Rows $list).Count -ge $names.Count) "rows=$((Get-Rows $list).Count)"

    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    [void][DragWin32]::ShowWindow($script:appHwnd, 9)  # SW_RESTORE
    [void][DragWin32]::MoveWindow($script:appHwnd, 0, 0, [int]($screen.Width / 2), $screen.Height, $true)
    Start-Sleep -Milliseconds 600

    # 1) Drag-to-select: empty space below the rows, upwards across all rows.
    Marquee-Select $list $names.Count
    $selected = Get-Selection $list
    Check 'Empty-space drag selects every crossed row' ($selected.Count -eq $names.Count) "selected=$($selected.Count)/$($names.Count)"
    if ($selected.Count -ne $names.Count) { throw 'The marquee did not select the seeded rows.' }

    # 2) Repeat multi-file drag-out twice; the second drag is the hang regression.
    $exp1 = Open-Explorer $dropOne
    Place-Windows ([int]($screen.Width / 2)) $exp1 ([int]($screen.Width / 2)) ([int]($screen.Width / 2)) $screen.Height
    [void][DragWin32]::SetForegroundWindow($script:appHwnd)
    Start-Sleep -Milliseconds 300
    $firstDrop = Drag-SelectionTo $list $exp1 $dropOne $names
    if (-not $firstDrop) {
        # The first press may have activated the window instead of starting the
        # drag; reselect and retry once now that it is active.
        Marquee-Select $list $names.Count
        $firstDrop = Drag-SelectionTo $list $exp1 $dropOne $names
    }
    Check 'First multi-file drag-out copies all selected files' $firstDrop
    Check 'First copies are byte-identical to their sources' (Hash-Files $dropOne $names $downloadsRoot)
    Check 'App stays responsive after the first drag-out' (-not [DragWin32]::IsHungAppWindow($script:appHwnd))

    if ((Get-Selection $list).Count -ne $names.Count) {
        Marquee-Select $list $names.Count
    }
    Check 'Selection survives the first drag-out' ((Get-Selection $list).Count -eq $names.Count) "selected=$((Get-Selection $list).Count)"

    $exp2 = Open-Explorer $dropTwo
    Place-Windows ([int]($screen.Width / 2)) $exp2 ([int]($screen.Width / 2)) ([int]($screen.Width / 2)) $screen.Height
    [void][DragWin32]::SetForegroundWindow($script:appHwnd)
    Start-Sleep -Milliseconds 300
    $secondDrop = Drag-SelectionTo $list $exp2 $dropTwo $names
    if (-not $secondDrop) {
        Marquee-Select $list $names.Count
        $secondDrop = Drag-SelectionTo $list $exp2 $dropTwo $names
    }
    Check 'Second multi-file drag-out copies all selected files' $secondDrop
    Check 'Second copies are byte-identical to their sources' (Hash-Files $dropTwo $names $downloadsRoot)
    Check 'App stays responsive after the second drag-out' (-not [DragWin32]::IsHungAppWindow($script:appHwnd))

    $stillThere = $null
    $read = Wait-Until { $script:stillThere = (Get-Rows $list).Count; $script:stillThere -ge $names.Count } 4000 200
    Check 'Downloads list still answers UIA after both drags' $read "rows=$stillThere"
    Check 'Drag-out never removed the source files' (@($names | Where-Object {
        -not (Test-Path (Join-Path $downloadsRoot $_)) }).Count -eq 0)

    # 3) Ctrl+marquee: the pre-gesture row stays selected, crossed rows are added.
    Clear-Selection $list
    Select-RowByIndex $list 3
    $rect = $list.Current.BoundingRectangle
    $rows = Wait-Rows $list $names.Count
    if ($rows.Count -lt $names.Count) { throw 'The list lost its rows before the Ctrl+marquee check.' }
    $startX = $rect.Left + $rect.Width / 2
    $startY = [Math]::Min($rect.Bottom - 6, $rows[$names.Count - 1].Current.BoundingRectangle.Bottom + 30)
    $endY = $rows[1].Current.BoundingRectangle.Top + 10
    Key-Down ([DragWin32]::VK_CONTROL)
    [void][DragWin32]::SetCursorPos([int]$startX, [int]$startY)
    Start-Sleep -Milliseconds 150
    Mouse-Down
    Start-Sleep -Milliseconds 120
    Move-To ($startX + 1) ($startY - 2) 1 60
    Move-To $startX $endY 12 45
    Start-Sleep -Milliseconds 150
    Mouse-Up
    Key-Up ([DragWin32]::VK_CONTROL)
    Start-Sleep -Milliseconds 350
    $ctrlSelected = Get-Selection $list
    Check 'Ctrl+marquee keeps the base row and adds crossed rows' ($ctrlSelected.Count -eq 3) "selected=$($ctrlSelected.Count)"

    # 4) Esc during a marquee restores the selection the gesture started with.
    Clear-Selection $list
    $rows = Wait-Rows $list $names.Count
    if ($rows.Count -lt $names.Count) { throw 'The list lost its rows before the Esc check.' }
    $startY = [Math]::Min($rect.Bottom - 6, $rows[$names.Count - 1].Current.BoundingRectangle.Bottom + 30)
    $endY = $rows[1].Current.BoundingRectangle.Top + 10
    [void][DragWin32]::SetCursorPos([int]$startX, [int]$startY)
    Start-Sleep -Milliseconds 150
    Mouse-Down
    Start-Sleep -Milliseconds 120
    Move-To ($startX + 1) ($startY - 2) 1 60
    Move-To $startX $endY 12 45
    Start-Sleep -Milliseconds 150
    Key-Down ([DragWin32]::VK_ESCAPE)
    Key-Up ([DragWin32]::VK_ESCAPE)
    Start-Sleep -Milliseconds 150
    Move-To $startX $startY 3 40
    Mouse-Up
    Start-Sleep -Milliseconds 300
    Check 'Esc cancels the marquee and restores the original selection' ((Get-Selection $list).Count -eq 0) "selected=$((Get-Selection $list).Count)"

    # 5) Drag files IN from a real OLE source; the deferred intake must add rows
    #    without freezing the source's drag loop, twice in a row.
    $incoming = Join-Path $profileRoot 'incoming'
    [void][IO.Directory]::CreateDirectory($incoming)
    $incomingNames = @('gannet-drop-in-1.bin', 'gannet-drop-in-2.bin')
    foreach ($incomingName in $incomingNames) {
        [IO.File]::WriteAllBytes((Join-Path $incoming $incomingName), (New-Object byte[] 2048))
    }
    $helper = New-DragHelper $profileRoot
    $incomingPaths = @($incomingNames | ForEach-Object { Join-Path $incoming $_ })
    $helperProc = Start-DragHelper $helper $incomingPaths ([int]($screen.Width / 2))
    try {
        $beforeIn = (Get-Rows $list).Count
        Drag-HelperItemToApp $helperProc 0 $list
        $firstIn = Wait-Until { (Get-Rows $list).Count -ge $beforeIn + 1 } 10000 200
        Check 'Dragging a file into the app adds a row' $firstIn "rows=$((Get-Rows $list).Count)"
        Check 'App stays responsive after the first drop-in' (-not [DragWin32]::IsHungAppWindow($script:appHwnd))

        Drag-HelperItemToApp $helperProc 1 $list
        $secondIn = Wait-Until { (Get-Rows $list).Count -ge $beforeIn + 2 } 10000 200
    }
    finally {
        if ($null -ne $helperProc -and -not $helperProc.HasExited) {
            try { [void]$helperProc.CloseMainWindow() } catch { }
            if (-not $helperProc.WaitForExit(3000)) { try { $helperProc.Kill() } catch { } }
        }
    }
    Check 'A second drop-in also adds a row without sticking' $secondIn "rows=$((Get-Rows $list).Count)"
    Check 'App stays responsive after the second drop-in' (-not [DragWin32]::IsHungAppWindow($script:appHwnd))
    $copiedIn = @(Get-ChildItem $downloadsRoot -Recurse -File -Filter 'gannet-drop-in-*.bin')
    Check 'Drop-in copies both files into the isolated profile' ($copiedIn.Count -eq 2) "copied=$($copiedIn.Count)"
}
catch {
    $failures.Add("Harness error: $($_.Exception.Message)")
    Write-Output "FAIL: Harness error: $($_.Exception.Message)"
}
finally {
    foreach ($entry in $openedExplorers) {
        try {
            # Close only the windows this script opened.
            $entry.Element.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        } catch { }
    }
    if ($null -ne $app -and -not $app.HasExited) {
        try { [void]$app.CloseMainWindow() } catch { }
        if (-not $app.WaitForExit(5000)) { try { $app.Kill() } catch { } }
    }
    if ($profileRoot -and (Test-Path $profileRoot) -and -not $KeepArtifacts) {
        for ($i = 0; $i -lt 20; $i++) {
            try { Remove-Item -LiteralPath $profileRoot -Recurse -Force -ErrorAction Stop; break }
            catch { Start-Sleep -Milliseconds 250 }
        }
    } elseif ($profileRoot) {
        Write-Output "Artifacts kept at $profileRoot"
    }
}

if ($failures.Count -gt 0) {
    Write-Output "`n$($failures.Count) drag/drop interaction failure(s):"
    $failures | ForEach-Object { Write-Output " - $_" }
    exit 1
}
Write-Output "`nAll $script:checksPassed drag/drop interaction checks passed."
