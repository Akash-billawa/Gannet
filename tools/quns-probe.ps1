param([int]$Seconds = 0, [int]$IntervalMs = 500)

Add-Type -Namespace QunsProbe -Name Native -MemberDefinition @'
[DllImport("shell32.dll")]
public static extern int SHQueryUserNotificationState(out int state);
'@

function Get-Quns {
    $state = 0
    $hr = [QunsProbe.Native]::SHQueryUserNotificationState([ref]$state)
    if ($hr -ne 0) { return "hr=$hr" }
    $name = switch ($state) {
        1 { 'NOT_PRESENT' }
        2 { 'BUSY' }
        3 { 'RUNNING_D3D_FULL_SCREEN' }
        4 { 'PRESENTATION_MODE' }
        5 { 'ACCEPTS_NOTIFICATIONS' }
        6 { 'QUIET_TIME' }
        7 { 'APP' }
        default { 'UNKNOWN' }
    }
    return "$state ($name)"
}

function Get-Dnd {
    $path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings'
    $key = ''
    if (Test-Path $path) {
        $value = (Get-ItemProperty -Path $path -Name 'NOC_GLOBAL_SETTING_TOASTS_ENABLED' -ErrorAction SilentlyContinue)
        if ($null -ne $value) { $key = "toastsEnabled=$($value.NOC_GLOBAL_SETTING_TOASTS_ENABLED)" } else { $key = 'toastsEnabled=<unset>' }
    } else { $key = '<no Settings key>' }
    return $key
}

$deadline = (Get-Date).AddSeconds($Seconds)
$last = ''
do {
    $line = "quns=$(Get-Quns) $([char]0x7c) dnd:$(Get-Dnd)"
    if ($line -ne $last) {
        Write-Output ("{0:HH:mm:ss} {1}" -f (Get-Date), $line)
        $last = $line
    }
    if ($Seconds -le 0) { break }
    Start-Sleep -Milliseconds $IntervalMs
} while ((Get-Date) -lt $deadline)
