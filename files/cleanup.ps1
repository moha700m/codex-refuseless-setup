# أداة تنظيف Codex بالكامل قبل التركيب — ويندوز 10/11
# تحذف Codex CLI وكل إعداداته وملفاته والمفتاح المحفوظ. Node.js يبقى زي ما هو.
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8 } catch {}
$IsWin = ($env:OS -eq 'Windows_NT')
$Removed = New-Object System.Collections.ArrayList

function Ok($m)   { Write-Host ('✅ ' + $m) -ForegroundColor Green }
function Warn($m) { Write-Host ('⚠️  ' + $m) -ForegroundColor Yellow }
function Step($m) { Write-Host ''; Write-Host $m -ForegroundColor Cyan }
function Gone($m) { [void]$Removed.Add($m); Ok $m }
function Finish($code) {
  Write-Host ''
  if (-not $env:MOHA_NO_PAUSE) { [void](Read-Host 'اضغط Enter عشان تقفل') }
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
Write-Host '      تنظيف Codex بالكامل (قبل التركيب)' -ForegroundColor Cyan
Write-Host '==============================================' -ForegroundColor Cyan
Write-Host 'بحذف التالي:'
Write-Host '  • برنامج Codex CLI (npm / winget)'
foreach ($d in $Dirs) { Write-Host ('  • المجلد ' + $d + ' (الإعدادات، auth.json، المحادثات، السجلات، الكاش)') }
Write-Host '  • كاش npm'
Write-Host '  • المتغير MOHA_API_KEY، و OPENAI_API_KEY / OPENAI_BASE_URL لو كانت على refuseless'
Write-Host '  • بسكّر أي Codex شغّال'
Write-Host 'Node.js ما بلمسه.'
Write-Host ''
Write-Host 'متأكد تبي تحذف كل هذا؟ ما فيه نسخة احتياطية. (y/n): ' -ForegroundColor Yellow -NoNewline
if ($env:MOHA_TEST_KEY_STDIN) { $ans = [Console]::In.ReadLine() } else { $ans = Read-Host }
if ($null -eq $ans) { $ans = '' }
if (@('y', 'yes', 'ن', 'نعم', 'اي', 'ايه', 'إيه') -notcontains $ans.Trim().ToLower()) { Warn 'لغيت. ما حذفت شي.'; Finish 0 }

# نقرأ المفتاح المحفوظ قبل الحذف عشان نعرف لو OPENAI_API_KEY هو نفسه
$savedKeys = @()
foreach ($d in $Dirs) {
  $kf = Join-Path $d 'moha.key'
  if (Test-Path $kf) { $k = (Get-Content $kf -Raw -ErrorAction SilentlyContinue); if ($k) { $savedKeys += $k.Trim() } }
}

Step '١) أسكّر Codex لو شغّال...'
$killed = $false
$procs = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(codex|codex-cli|codex-.*-windows.*)$' -and $_.Id -ne $PID })
foreach ($p in $procs) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; $killed = $true } catch {} }
if ($IsWin) {
  try {
    Get-CimInstance Win32_Process -Filter "Name='node.exe'" -ErrorAction Stop | Where-Object { $_.CommandLine -match '@openai[\\/]codex' } |
      ForEach-Object { try { Stop-Process -Id $_.ProcessId -Force -ErrorAction Stop; $killed = $true } catch {} }
  } catch {}
}
if ($killed) { Start-Sleep -Seconds 1; Gone 'سكّرت عمليات Codex الشغّالة' } else { Ok 'ما فيه Codex شغّال' }

Step '٢) أحذف برنامج Codex CLI...'
$found = $false
$npm = Npm-Cmd
if (Get-Command $npm -ErrorAction SilentlyContinue) {
  & $npm ls -g --depth=0 '@openai/codex' *> $null
  if ($LASTEXITCODE -eq 0) {
    & $npm uninstall -g '@openai/codex' --loglevel=error *> $null
    if ($LASTEXITCODE -eq 0) { Gone 'حذفت Codex من npm'; $found = $true }
  }
}
if ($IsWin) {
  # بقايا في مجلد npm العام
  $npmDir = Join-Path $env:APPDATA 'npm'
  foreach ($f in @('codex', 'codex.cmd', 'codex.ps1')) {
    $fp = Join-Path $npmDir $f
    if (Test-Path $fp) { Remove-Item -Force $fp -ErrorAction SilentlyContinue; if (-not (Test-Path $fp)) { Gone ('حذفت ' + $fp); $found = $true } }
  }
  $mod = Join-Path $npmDir 'node_modules\@openai\codex'
  if (Test-Path $mod) { Remove-Item -Recurse -Force $mod -ErrorAction SilentlyContinue; Gone ('حذفت ' + $mod); $found = $true }
  if (Get-Command winget -ErrorAction SilentlyContinue) {
    & winget list --id OpenAI.Codex -e --accept-source-agreements *> $null
    if ($LASTEXITCODE -eq 0) {
      & winget uninstall --id OpenAI.Codex -e --silent --accept-source-agreements *> $null
      if ($LASTEXITCODE -eq 0) { Gone 'حذفت Codex من winget'; $found = $true } else { Warn 'ما قدرت أحذف Codex من winget (جرب: winget uninstall OpenAI.Codex)' }
    }
  }
}
if (-not $found) { Ok 'Codex CLI مو مركّب أصلاً' }

Step '٣) أحذف مجلد الإعدادات والملفات...'
foreach ($d in $Dirs) {
  if (Test-Path $d) {
    Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue
    if (Test-Path $d) { Start-Sleep -Seconds 2; Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue }
    if (Test-Path $d) { Warn ('ما قدرت أحذف كل شي في ' + $d + ' (فيه ملف مفتوح؟ سكّر تطبيق Codex وجرب)') } else { Gone ('حذفت ' + $d) }
  } else { Ok ($d + ' مو موجود') }
}

Step '٤) أنظف كاش npm...'
if (Get-Command $npm -ErrorAction SilentlyContinue) {
  & $npm cache clean --force *> $null
  if ($LASTEXITCODE -eq 0) { Gone 'نظفت كاش npm' }
  if ($IsWin) { $npx = Join-Path $env:LOCALAPPDATA 'npm-cache\_npx' } else { $npx = Join-Path $HOME '.npm/_npx' }
  if (Test-Path $npx) { Remove-Item -Recurse -Force $npx -ErrorAction SilentlyContinue }
} else { Ok 'npm مو موجود' }

Step '٥) أشيل المفاتيح من متغيرات البيئة...'
function Remove-Var($name, $scope) {
  try {
    if ($null -ne [Environment]::GetEnvironmentVariable($name, $scope)) {
      [Environment]::SetEnvironmentVariable($name, $null, $scope)
      if ($scope -ne 'Process') { Gone ('شلت ' + $name + ' (' + $scope + ')') }
    }
  } catch { Warn ('ما قدرت أشيل ' + $name + ' من ' + $scope + ' (يبي صلاحية أدمن)') }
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
Ok 'خلصت المتغيرات (افتح نافذة جديدة عشان يطبّق)'

Step '✨ التنظيف خلص'
if ($Removed.Count -eq 0) { Write-Host 'ما كان فيه شي ينحذف، الجهاز نظيف.' } else {
  Write-Host 'اللي انحذف:'
  foreach ($r in $Removed) { Write-Host ('  - ' + $r) }
}
Write-Host ''
Write-Host 'Node.js باقي زي ما هو. الحين شغّل أداة التركيب (2-Setup-Windows.bat).'
Finish 0
