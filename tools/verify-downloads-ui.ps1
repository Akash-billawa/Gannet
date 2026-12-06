param([int]$ProcessId = 0)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient

if ($ProcessId -eq 0) {
    $process = Get-Process -Name 'Gannet.Shell' -ErrorAction Stop | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
} else {
    $process = Get-Process -Id $ProcessId -ErrorAction Stop
}
if ($null -eq $process -or $process.MainWindowHandle -eq 0) { throw 'Gannet must be running with a visible main window.' }
$root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
$failures = New-Object System.Collections.Generic.List[string]
$stateNames = @('Complete', 'Error', 'Paused', 'Queued', 'Downloading', 'Probing', 'Cancelled', 'Held', 'Retrying')

function Find-ById([string]$id) {
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)))
}
function Get-Rows {
    $list = Find-ById 'Downloads'
    if ($null -eq $list) { throw 'Downloads list is missing.' }
    return @($list.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition))
}
function Get-RowState($row) {
    $texts = $row.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
    foreach ($t in $texts) { if ($t.Current.Name -in $stateNames) { return $t.Current.Name } }
    return ''
}
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS: $name" } else { $failures.Add("$name $(if ($detail) { "($detail)" })"); Write-Output "FAIL: $name $detail" }
}
function Select-Filter([string]$id) {
    (Find-ById $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 450
}
function Test-RowActions($row) {
    $buttons = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))))
    return (($buttons | Where-Object { $_.Current.Name -eq 'Open containing folder' }).Count -eq 1 -and ($buttons | Where-Object { $_.Current.Name -eq 'More row actions' }).Count -eq 1)
}

# Reset to the full, unfiltered list. The header count is the real store total
# (>= the realized rows, because the virtualized list realizes only a subset).
(Find-ById 'SearchBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('')
Select-Filter 'AllStatusFilter'
$rows = Get-Rows
$count = Find-ById 'DownloadsCount'
$countNum = 0
if ($count -and $count.Current.Name -match '^(\d+) downloads?$') { $countNum = [int]$Matches[1] }
Check 'Header exposes the actual download count' ($countNum -gt 0 -and $countNum -ge $rows.Count) $(if ($count) { $count.Current.Name } else { 'missing' })

# The unfinished slice realizes every non-completed row, so error presentation
# is fully inspectable regardless of scroll position.
Select-Filter 'AllStatusFilter'
# The UI now splits the old Unfinished slice into Downloading/Paused/Queued/
# Failed, so inspect every realized row that is not complete.
$unfinished = @((Get-Rows) | Where-Object { (Get-RowState $_) -ne 'Complete' })
$errorRows = 0
foreach ($row in $unfinished) {
    $state = Get-RowState $row
    Check "Unfinished row is not completed: $($row.Current.Name)" ($state -ne 'Complete' -and $state -ne '') "state=$state"
    Check "Row keeps folder and more actions: $($row.Current.Name)" (Test-RowActions $row)
    if ($state -eq 'Error') {
        $errorRows++
        $pill = $row.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'ErrorPill')))
        $detail = $null
        if ($pill) { $detail = $pill.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) }
        # A long message must wrap to multiple lines; a short one may stay single-line.
        $needsWrap = ($detail -and $detail.Current.Name.Length -gt 25)
        Check "Failed row exposes its error detail: $($row.Current.Name)" ($null -ne $detail -and ((-not $needsWrap) -or $detail.Current.BoundingRectangle.Height -ge 24)) $(if ($detail) { "len=$($detail.Current.Name.Length) height=$($detail.Current.BoundingRectangle.Height)" } else { 'missing' })
        $buttons = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))))
        Check "Failed row offers retry/resume: $($row.Current.Name)" (($buttons | Where-Object { $_.Current.Name -in @('Retry download', 'Resume download') }).Count -gt 0)
    }
}
Check 'Real store contains failed rows to verify' ($errorRows -gt 0) "errors=$errorRows"

# The finished slice realizes completed rows; assert the filter semantics rather
# than an exact count, which virtualization makes unreliable.
Select-Filter 'FinishedStatusFilter'
$finished = Get-Rows
$completedRows = @($finished | Where-Object { (Get-RowState $_) -eq 'Complete' }).Count
Check 'Finished filter shows only completed rows' ($finished.Count -gt 0 -and $completedRows -eq $finished.Count) "completed=$completedRows/$($finished.Count)"
foreach ($row in $finished) { Check "Completed row keeps folder and more actions: $($row.Current.Name)" (Test-RowActions $row) }

Select-Filter 'AllStatusFilter'
$allStates = @((Get-Rows) | ForEach-Object { Get-RowState $_ })
Check 'All filter shows mixed states' ((@($allStates | Where-Object { $_ -eq 'Complete' }).Count -gt 0) -and (@($allStates | Where-Object { $_ -ne 'Complete' -and $_ -ne '' }).Count -gt 0))

# Search narrows to a single real row and clears back.
$search = Find-ById 'SearchBox'
$value = $search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
$value.SetValue('debian')
Start-Sleep -Milliseconds 450
$filtered = Get-Rows
Check 'Search narrows the real list' ($filtered.Count -eq 1 -and $filtered[0].Current.Name -match 'debian')
$value.SetValue('')
Start-Sleep -Milliseconds 450
Check 'Clearing search restores the real list' ((Get-Rows).Count -gt 1)

# Sort control geometry.
$sort = Find-ById 'SortButton'
$sortLabel = Find-ById 'SortButtonLabel'
Check 'Sort control reserves readable width' ($sort.Current.BoundingRectangle.Width -ge 140) "width=$($sort.Current.BoundingRectangle.Width)"
Check 'Sort label stays inside its button' ($sortLabel.Current.BoundingRectangle.Right -le $sort.Current.BoundingRectangle.Right -and $sortLabel.Current.BoundingRectangle.Left -ge $sort.Current.BoundingRectangle.Left)

# Shell controls remain available.
foreach ($id in @('ToolbarResumeButton', 'ToolbarStopButton', 'ToolbarClearCompletedButton', 'ToolbarGrabberButton', 'ToolbarImportButton', 'ToolbarExportButton', 'ToolbarAppearanceButton', 'ToolbarSettingsButton', 'AddUrlButton', 'SchedulerButton', 'SettingsButton', 'MinimizeButton', 'MaximizeButton', 'CloseButton', 'CategoryView', 'QueueView')) {
    Check "Control remains available: $id" ($null -ne (Find-ById $id))
}

# Sort menu exposes the existing presets.
$sort.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 350
$menuItems = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem))))
$names = @($menuItems | ForEach-Object { $_.Current.Name })
Check 'Sort menu exposes the existing presets' ($names -contains 'File name' -and $names -contains 'Last try')
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.SendKeys]::SendWait('{ESC}')

if ($failures.Count -gt 0) {
    Write-Output "`n$($failures.Count) UI regression failure(s)."
    exit 1
}
Write-Output "`nAll Downloads UI regression checks passed."