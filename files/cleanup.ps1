# Full Codex cleanup before setup -- Windows 10/11
# Removes Codex CLI, all of its settings and files, and the saved key. Node.js is left installed.
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
$IsWin = ($env:OS -eq 'Windows_NT')
$Removed = New-Object System.Collections.ArrayList

function Ok($m)   { Write-Host ('[OK] ' + $m) -ForegroundColor Green }
function Warn($m) { Write-Host ('[!] ' + $m) -ForegroundColor Yellow }
function Step($m) { Write-Host ''; Write-Host $m -ForegroundColor Cyan }
function Gone($m) { [void]$Removed.Add($m); Ok $m }
function Finish($code) {
  Write-Host ''
  if (-not $env:MOHA_NO_PAUSE) { [void](Read-Host 'Press Enter to close') }
  exit $code
}
function Npm-Cmd { if ($IsWin) { 'npm.cmd' } else { 'npm' } }

$Dirs = @(Join-Path $HOME '.codex')
if ($env:CODEX_HOME) {
  $ch = $env:CODEX_HOME.TrimEnd('\', '/')
  if ($ch -and ($ch -ne $Dirs[0]) -and ($ch -ne $HOME.TrimEnd('\', '/')) -and ($ch.Length -gt 3)) { $Dirs += $ch }
}

try { Clear-Host } catch {}
Write-Host '==============================================' -ForegroundColor Cyan
Write-Host '      Full Codex cleanup (before setup)' -ForegroundColor Cyan
Write-Host '==============================================' -ForegroundColor Cyan
Write-Host 'This will remove:'
Write-Host '  - Codex CLI (npm / winget)'
foreach ($d in $Dirs) { Write-Host ('  - folder ' + $d + ' (settings, auth.json, chats, logs, cache)') }
Write-Host '  - npm cache'
Write-Host '  - MOHA_API_KEY, and OPENAI_API_KEY / OPENAI_BASE_URL if they point to refuseless'
Write-Host '  - any running Codex process'
Write-Host 'Node.js will be left installed.'
Write-Host ''
Write-Host 'Are you sure you want to delete all of this? There is no backup. (y/n): ' -ForegroundColor Yellow -NoNewline
if ($env:MOHA_TEST_KEY_STDIN) { $ans = [Console]::In.ReadLine() } else { $ans = Read-Host }
if ($null -eq $ans) { $ans = '' }
if (@('y', 'yes') -notcontains $ans.Trim().ToLower()) { Warn 'Cancelled. Nothing was deleted.'; Finish 0 }

# Read the saved key first so we know if OPENAI_API_KEY is the same one
$savedKeys = @()
foreach ($d in $Dirs) {
  $kf = Join-Path $d 'moha.key'
  if (Test-Path $kf) { $k = (Get-Content $kf -Raw -ErrorAction SilentlyContinue); if ($k) { $savedKeys += $k.Trim() } }
}

Step '1) Closing Codex if it is running...'
$killed = $false
$procs = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(codex|codex-cli|codex-.*-windows.*)$' -and $_.Id -ne $PID })
foreach ($p in $procs) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; $killed = $true } catch {} }
if ($IsWin) {
  try {
    Get-CimInstance Win32_Process -Filter "Name='node.exe'" -ErrorAction Stop | Where-Object { $_.CommandLine -match '@openai[\\/]codex' } |
      ForEach-Object { try { Stop-Process -Id $_.ProcessId -Force -ErrorAction Stop; $killed = $true } catch {} }
  } catch {}
}
if ($killed) { Start-Sleep -Seconds 1; Gone 'Stopped running Codex processes' } else { Ok 'Codex is not running' }

Step '2) Uninstalling Codex CLI...'
$found = $false
$npm = Npm-Cmd
if (Get-Command $npm -ErrorAction SilentlyContinue) {
  & $npm ls -g --depth=0 '@openai/codex' *> $null
  if ($LASTEXITCODE -eq 0) {
    & $npm uninstall -g '@openai/codex' --loglevel=error *> $null
    if ($LASTEXITCODE -eq 0) { Gone 'Removed Codex from npm'; $found = $true }
  }
}
if ($IsWin) {
  # Leftovers in the global npm folder
  $npmDir = Join-Path $env:APPDATA 'npm'
  foreach ($f in @('codex', 'codex.cmd', 'codex.ps1')) {
    $fp = Join-Path $npmDir $f
    if (Test-Path $fp) { Remove-Item -Force $fp -ErrorAction SilentlyContinue; if (-not (Test-Path $fp)) { Gone ('Removed ' + $fp); $found = $true } }
  }
  $mod = Join-Path $npmDir 'node_modules\@openai\codex'
  if (Test-Path $mod) { Remove-Item -Recurse -Force $mod -ErrorAction SilentlyContinue; Gone ('Removed ' + $mod); $found = $true }
  if (Get-Command winget -ErrorAction SilentlyContinue) {
    & winget list --id OpenAI.Codex -e --accept-source-agreements *> $null
    if ($LASTEXITCODE -eq 0) {
      & winget uninstall --id OpenAI.Codex -e --silent --accept-source-agreements *> $null
      if ($LASTEXITCODE -eq 0) { Gone 'Removed Codex from winget'; $found = $true } else { Warn 'Could not uninstall Codex from winget (try: winget uninstall OpenAI.Codex)' }
    }
  }
}
if (-not $found) { Ok 'Codex CLI was not installed' }

Step '3) Deleting settings and files...'
foreach ($d in $Dirs) {
  if (Test-Path $d) {
    Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue
    if (Test-Path $d) { Start-Sleep -Seconds 2; Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue }
    if (Test-Path $d) { Warn ('Could not fully delete ' + $d + ' (is a file open? Close the Codex app and try again)') } else { Gone ('Deleted ' + $d) }
  } else { Ok ($d + ' does not exist') }
}

Step '4) Cleaning the npm cache...'
if (Get-Command $npm -ErrorAction SilentlyContinue) {
  & $npm cache clean --force *> $null
  if ($LASTEXITCODE -eq 0) { Gone 'Cleaned the npm cache' }
  if ($IsWin) { $npx = Join-Path $env:LOCALAPPDATA 'npm-cache\_npx' } else { $npx = Join-Path $HOME '.npm/_npx' }
  if (Test-Path $npx) { Remove-Item -Recurse -Force $npx -ErrorAction SilentlyContinue }
} else { Ok 'npm is not installed' }

Step '5) Removing keys from environment variables...'
function Remove-Var($name, $scope) {
  try {
    if ($null -ne [Environment]::GetEnvironmentVariable($name, $scope)) {
      [Environment]::SetEnvironmentVariable($name, $null, $scope)
      if ($scope -ne 'Process') { Gone ('Removed ' + $name + ' (' + $scope + ')') }
    }
  } catch { Warn ('Could not remove ' + $name + ' from ' + $scope + ' (admin rights may be needed)') }
}
$scopes = @('Process')
if ($IsWin) { $scopes = @('User', 'Machine', 'Process') }
foreach ($sc in $scopes) {
  $moha = [Environment]::GetEnvironmentVariable('MOHA_API_KEY', $sc)
  if ($moha) { $savedKeys += $moha.Trim() }
  Remove-Var 'MOHA_API_KEY' $sc
  $base = [Environment]::GetEnvironmentVariable('OPENAI_BASE_URL', $sc)
  $apiBase = [Environment]::GetEnvironmentVariable('OPENAI_API_BASE', $sc)
  $okey = [Environment]::GetEnvironmentVariable('OPENAI_API_KEY', $sc)
  $isRef = ($base -match 'refuseless') -or ($apiBase -match 'refuseless')
  if ($base -match 'refuseless') { Remove-Var 'OPENAI_BASE_URL' $sc }
  if ($apiBase -match 'refuseless') { Remove-Var 'OPENAI_API_BASE' $sc }
  if ($okey -and ($isRef -or ($savedKeys -contains $okey.Trim()))) { Remove-Var 'OPENAI_API_KEY' $sc }
}
Ok 'Finished environment variables (open a new window for this to take effect)'

Step 'Cleanup finished'
if ($Removed.Count -eq 0) { Write-Host 'There was nothing to remove. This machine is already clean.' } else {
  Write-Host 'Removed:'
  foreach ($r in $Removed) { Write-Host ('  - ' + $r) }
}
Write-Host ''
Write-Host 'Node.js is still installed. Now run the setup tool (2-Setup-Windows.bat).'
Finish 0
