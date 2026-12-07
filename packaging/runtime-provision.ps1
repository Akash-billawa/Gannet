param(
  [string]$WorkDir,
  [string]$RuntimeDir,
  [switch]$ShowProgress,
  [string]$ManifestPath = (Join-Path $PSScriptRoot 'runtime-10.0.15.sha256')
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$CORE_URL = 'https://builds.dotnet.microsoft.com/dotnet/Runtime/10.0.15/dotnet-runtime-10.0.15-win-x64.zip'
$DESKTOP_URL = 'https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.15/windowsdesktop-runtime-10.0.15-win-x64.zip'
$RUNTIME_VER = '10.0.15'

function Write-Result([string]$Dir, [string]$Text) {
  if ([string]::IsNullOrWhiteSpace($Dir)) { return }
  if (-not (Test-Path -LiteralPath $Dir -PathType Container)) {
    [IO.Directory]::CreateDirectory($Dir) | Out-Null
  }
  $singleLine = ($Text -replace '[\r\n]+', ' ').Trim()
  Set-Content -LiteralPath (Join-Path $Dir 'result.txt') -Value $singleLine -Encoding ascii
}

function Test-ValidRuntime([string]$Dir) {
  if ([string]::IsNullOrWhiteSpace($Dir)) { return $false }
  $required = @(
    "host\fxr\$RUNTIME_VER\hostfxr.dll",
    "shared\Microsoft.NETCore.App\$RUNTIME_VER\System.Private.CoreLib.dll",
    "shared\Microsoft.WindowsDesktop.App\$RUNTIME_VER\PresentationFramework.dll"
  )
  foreach ($rel in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $Dir $rel) -PathType Leaf)) {
      return $false
    }
  }
  return $true
}

function Get-FileSha256([string]$Path) {
  $stream = [IO.File]::OpenRead($Path)
  try {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
      $hash = $sha.ComputeHash($stream)
      if ($null -ne [Convert].GetMethod('ToHexString', [type[]]@([byte[]]))) {
        return [Convert]::ToHexString($hash)
      }
      return ([BitConverter]::ToString($hash) -replace '-', '')
    } finally {
      $sha.Dispose()
    }
  } finally {
    $stream.Dispose()
  }
}

function New-ProgressDialog {
  Add-Type -AssemblyName System.Windows.Forms

  $form = New-Object System.Windows.Forms.Form
  $form.Text = 'Gannet - installing .NET 10 Desktop Runtime'
  $form.Width = 450
  $form.Height = 175
  $form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::FixedDialog
  $form.MaximizeBox = $false
  $form.MinimizeBox = $false
  $form.StartPosition = [System.Windows.Forms.FormStartPosition]::CenterScreen
  $form.TopMost = $true

  $label = New-Object System.Windows.Forms.Label
  $label.SetBounds(18, 18, 398, 24)
  $label.AutoSize = $false
  $label.Text = 'Preparing download...'

  $progressBar = New-Object System.Windows.Forms.ProgressBar
  $progressBar.SetBounds(18, 50, 398, 22)
  $progressBar.Minimum = 0
  $progressBar.Maximum = 100
  $progressBar.Value = 0

  $cancelBtn = New-Object System.Windows.Forms.Button
  $cancelBtn.SetBounds(331, 88, 85, 28)
  $cancelBtn.Text = 'Cancel'

  $form.Controls.Add($label)
  $form.Controls.Add($progressBar)
  $form.Controls.Add($cancelBtn)

  $ui = @{
    Form            = $form
    Label           = $label
    ProgressBar     = $progressBar
    CancelButton    = $cancelBtn
    CancelRequested = $false
    AllowClose      = $false
    ActiveClient    = $null
  }
  $form.Tag = $ui

  $cancelBtn.Add_Click({
    param($sender, $e)
    $parentForm = $sender.FindForm()
    if ($null -eq $parentForm) { return }
    $st = $parentForm.Tag
    $st.CancelRequested = $true
    $st.CancelButton.Enabled = $false
    $st.Label.Text = 'Canceling download...'
    if ($null -ne $st.ActiveClient) {
      try { $st.ActiveClient.CancelAsync() } catch { }
    }
  })

  $form.Add_FormClosing({
    param($sender, $e)
    $st = $sender.Tag
    if ($null -ne $st -and -not $st.AllowClose) {
      $e.Cancel = $true
      $st.CancelRequested = $true
      $st.CancelButton.Enabled = $false
      $st.Label.Text = 'Canceling download...'
      if ($null -ne $st.ActiveClient) {
        try { $st.ActiveClient.CancelAsync() } catch { }
      }
    }
  })

  $form.Show()
  [System.Windows.Forms.Application]::DoEvents()
  return $ui
}

function Invoke-DownloadWithProgress([string]$Url, [string]$DestPath, [string]$DisplayLabel, [hashtable]$Ui) {
  if ($Ui.CancelRequested) {
    throw 'Download canceled'
  }
  if ($null -eq [System.Threading.SynchronizationContext]::Current) {
    [System.Threading.SynchronizationContext]::SetSynchronizationContext(
      (New-Object System.Windows.Forms.WindowsFormsSynchronizationContext)
    )
  }

  $Ui.ProgressBar.Value = 0
  $Ui.Label.Text = "$DisplayLabel... 0%"
  [System.Windows.Forms.Application]::DoEvents()

  $dlState = @{
    Completed    = $false
    Cancelled    = $false
    Error        = $null
    LastPercent  = 0
    DisplayLabel = $DisplayLabel
    Ui           = $Ui
  }

  $wc = New-Object System.Net.WebClient
  try {
    $wc.add_DownloadProgressChanged({
      param($sender, $e)
      $st = $e.UserState
      if ($null -eq $st -or $st.Ui.CancelRequested) { return }
      $pct = [int]$e.ProgressPercentage
      if ($pct -lt 0) { $pct = 0 }
      if ($pct -gt 100) { $pct = 100 }
      if ($pct -ne $st.LastPercent) {
        $st.LastPercent = $pct
        $st.Ui.ProgressBar.Value = $pct
        $st.Ui.Label.Text = "$($st.DisplayLabel)... $pct%"
      }
    })

    $wc.add_DownloadFileCompleted({
      param($sender, $e)
      $st = $e.UserState
      if ($null -eq $st) { return }
      $st.Cancelled = [bool]$e.Cancelled
      $st.Error = $e.Error
      if (-not $st.Cancelled -and $null -eq $st.Error -and -not $st.Ui.CancelRequested) {
        $st.Ui.ProgressBar.Value = 100
        $st.Ui.Label.Text = "$($st.DisplayLabel)... 100%"
      }
      $st.Completed = $true
    })

    $Ui.ActiveClient = $wc
    $cancelSent = $false
    $wc.DownloadFileAsync([Uri]$Url, $DestPath, $dlState)

    while (-not $dlState.Completed) {
      [System.Windows.Forms.Application]::DoEvents()
      if ($Ui.CancelRequested -and -not $cancelSent) {
        $cancelSent = $true
        try { $wc.CancelAsync() } catch { }
      }
      Start-Sleep -Milliseconds 25
    }
    [System.Windows.Forms.Application]::DoEvents()

    if ($Ui.CancelRequested -or $dlState.Cancelled) {
      if (Test-Path -LiteralPath $DestPath) {
        Remove-Item -LiteralPath $DestPath -Force -ErrorAction SilentlyContinue
      }
      throw 'Download canceled'
    }
    if ($null -ne $dlState.Error) {
      if (Test-Path -LiteralPath $DestPath) {
        Remove-Item -LiteralPath $DestPath -Force -ErrorAction SilentlyContinue
      }
      $msg = $dlState.Error.Message
      if ([string]::IsNullOrWhiteSpace($msg)) { $msg = 'Download failed' }
      throw $msg
    }
  } finally {
    $Ui.ActiveClient = $null
    $wc.Dispose()
  }
}

$exitCode = 1
$progressUi = $null
try {
  if ([string]::IsNullOrWhiteSpace($WorkDir)) { throw 'WorkDir is required' }
  if (-not [string]::IsNullOrWhiteSpace($env:GANNET_RUNTIME_DIR_OVERRIDE)) {
    $RuntimeDir = $env:GANNET_RUNTIME_DIR_OVERRIDE
  }
  if ([string]::IsNullOrWhiteSpace($RuntimeDir)) { throw 'RuntimeDir is required' }
  $RuntimeDir = $RuntimeDir.TrimEnd('\', '/')

  # a. Prepare $WorkDir and a staging directory under it.
  [IO.Directory]::CreateDirectory($WorkDir) | Out-Null
  $stageDir = Join-Path $WorkDir 'stage'
  if (Test-Path -LiteralPath $stageDir) {
    Remove-Item -LiteralPath $stageDir -Recurse -Force
  }
  [IO.Directory]::CreateDirectory($stageDir) | Out-Null

  # b. Resolve each archive (local test hook or HTTPS with TLS 1.2).
  [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
  $archives = @(
    @{
      Name         = 'dotnet-runtime-10.0.15-win-x64.zip'
      DisplayLabel = 'Downloading core runtime'
      Url          = $CORE_URL
      LocalEnv     = $env:GANNET_CORE_ZIP_LOCAL
    },
    @{
      Name         = 'windowsdesktop-runtime-10.0.15-win-x64.zip'
      DisplayLabel = 'Downloading desktop runtime'
      Url          = $DESKTOP_URL
      LocalEnv     = $env:GANNET_DESKTOP_ZIP_LOCAL
    }
  )

  $zipPaths = @()
  foreach ($item in $archives) {
    $destZip = Join-Path $WorkDir $item.Name
    if (Test-Path -LiteralPath $destZip) {
      Remove-Item -LiteralPath $destZip -Force
    }
    if (-not [string]::IsNullOrWhiteSpace($item.LocalEnv) -and (Test-Path -LiteralPath $item.LocalEnv -PathType Leaf)) {
      Copy-Item -LiteralPath $item.LocalEnv -Destination $destZip -Force
    } else {
      if ($item.Url -notmatch '^https://') {
        throw "Non-HTTPS URL rejected: $($item.Url)"
      }
      if ($ShowProgress) {
        if ($null -eq $progressUi) {
          $progressUi = New-ProgressDialog
        }
        Invoke-DownloadWithProgress -Url $item.Url -DestPath $destZip -DisplayLabel $item.DisplayLabel -Ui $progressUi
      } else {
        Invoke-WebRequest -Uri $item.Url -OutFile $destZip -UseBasicParsing
      }
    }

    if (-not (Test-Path -LiteralPath $destZip -PathType Leaf)) {
      throw "Archive missing: $($item.Name)"
    }
    $zipPaths += $destZip
  }

  # c. Extract both archives into the same staging directory using built-in tar.exe.
  $tarExe = Join-Path $env:SystemRoot 'System32\tar.exe'
  if (-not (Test-Path -LiteralPath $tarExe -PathType Leaf)) {
    throw "tar.exe not found at $tarExe"
  }
  foreach ($zipFile in $zipPaths) {
    & $tarExe -xf $zipFile -C $stageDir
    if ($LASTEXITCODE -ne 0) {
      throw "tar.exe failed with exit code $LASTEXITCODE"
    }
  }

  # d. Verify extracted runtime files against the SHA-256 manifest.
  if ([string]::IsNullOrWhiteSpace($ManifestPath) -or -not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
    throw "Runtime manifest not found: $ManifestPath"
  }
  $manifestLines = [IO.File]::ReadAllLines($ManifestPath, [Text.UTF8Encoding]::new($false))
  if ($manifestLines.Count -lt 100) {
    throw "Runtime manifest has too few entries ($($manifestLines.Count); expected at least 100)"
  }
  $stageFull = ([IO.Path]::GetFullPath($stageDir)).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
  $verifiedCount = 0
  foreach ($line in $manifestLines) {
    if ($line -notmatch '\A([0-9A-Fa-f]{64})  ([^\r\n]+)\z') {
      throw "Malformed manifest line: $line"
    }
    $expectedHash = $matches[1]
    $relPath = $matches[2]
    if ([IO.Path]::IsPathRooted($relPath)) {
      throw "Manifest path must not be rooted: $relPath"
    }
    $segments = $relPath -split '[/\\]'
    if ($segments -contains '..') {
      throw "Manifest path must not contain '..': $relPath"
    }
    $targetFull = [IO.Path]::GetFullPath((Join-Path $stageDir ($relPath -replace '/', '\')))
    if (-not $targetFull.StartsWith($stageFull, [StringComparison]::OrdinalIgnoreCase)) {
      throw "Manifest path escapes staging directory: $relPath"
    }
    if (-not (Test-Path -LiteralPath $targetFull -PathType Leaf)) {
      throw "Manifest file missing from extracted runtime: $relPath"
    }
    $actualHash = Get-FileSha256 $targetFull
    if (-not $actualHash.Equals($expectedHash, [StringComparison]::OrdinalIgnoreCase)) {
      throw "SHA-256 mismatch for $relPath"
    }
    $verifiedCount++
  }
  if ($verifiedCount -lt 100) {
    throw "Runtime manifest has too few entries ($verifiedCount; expected at least 100)"
  }

  # e. Validate required runtime files under the staging directory.
  if (-not (Test-ValidRuntime $stageDir)) {
    throw "Extracted runtime is missing required $RUNTIME_VER files"
  }

  # f. If $RuntimeDir already contains a valid 10.0.15 Desktop directory, skip replacing it.
  if (Test-ValidRuntime $RuntimeDir) {
    Write-Result $WorkDir 'OK'
    $exitCode = 0
  } else {
    # g. Stage atomically: rename invalid $RuntimeDir first, then move staging dir.
    $parentDir = Split-Path -Path $RuntimeDir -Parent
    if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir -PathType Container)) {
      [IO.Directory]::CreateDirectory($parentDir) | Out-Null
    }

    $backupDir = $null
    if (Test-Path -LiteralPath $RuntimeDir) {
      $backupDir = "$RuntimeDir.old.$([DateTime]::UtcNow.Ticks)"
      Move-Item -LiteralPath $RuntimeDir -Destination $backupDir -Force
    }

    try {
      Move-Item -LiteralPath $stageDir -Destination $RuntimeDir -Force
    } catch {
      if ($backupDir -and (Test-Path -LiteralPath $backupDir) -and -not (Test-Path -LiteralPath $RuntimeDir)) {
        try { Move-Item -LiteralPath $backupDir -Destination $RuntimeDir -Force } catch { }
      }
      throw "Failed to move runtime into place: $($_.Exception.Message)"
    }

    if ($backupDir -and (Test-Path -LiteralPath $backupDir)) {
      Remove-Item -LiteralPath $backupDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Result $WorkDir 'OK'
    $exitCode = 0
  }
} catch {
  $reason = ($_.Exception.Message -replace '[\r\n]+', ' ').Trim()
  if ([string]::IsNullOrWhiteSpace($reason)) { $reason = 'Unknown error' }
  if ($reason.Length -gt 200) { $reason = $reason.Substring(0, 200) }
  Write-Result $WorkDir "FAIL: $reason"
  $exitCode = 1
} finally {
  if ($null -ne $progressUi) {
    $progressUi.AllowClose = $true
    try { $progressUi.Form.Close() } catch { }
    try { $progressUi.Form.Dispose() } catch { }
    $progressUi = $null
  }
}

exit $exitCode
