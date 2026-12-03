# أداة تركيب Codex على Refuseless (مزوّد moha) — ويندوز 10/11
# تحط المفتاح بس، والباقي كله تلقائي. تشتغل على PowerShell 5.1 بدون صلاحيات أدمن.
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8 } catch {}
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch {}

$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Core = Join-Path $Here 'moha-core.js'
$NodeMin = 18
$IsWin = ($env:OS -eq 'Windows_NT')
if ($env:CODEX_HOME) { $CodexDir = $env:CODEX_HOME } else { $CodexDir = Join-Path $HOME '.codex' }
$UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) codex-moha-setup/1.0'

function Ok($m)   { Write-Host ('✅ ' + $m) -ForegroundColor Green }
function Warn($m) { Write-Host ('⚠️  ' + $m) -ForegroundColor Yellow }
function Bad($m)  { Write-Host ('❌ ' + $m) -ForegroundColor Red }
function Step($m) { Write-Host ''; Write-Host $m -ForegroundColor Cyan }
function Finish($code) {
  Write-Host ''
  if (-not $env:MOHA_NO_PAUSE) { [void](Read-Host 'اضغط Enter عشان تقفل') }
  exit $code
}

function Refresh-Path {
  if (-not $IsWin) { return }
  $m = [Environment]::GetEnvironmentVariable('Path', 'Machine')
  $u = [Environment]::GetEnvironmentVariable('Path', 'User')
  $env:Path = (@($m, $u) | Where-Object { $_ }) -join ';'
}

function Add-UserPath($dir) {
  if (-not $IsWin) { $env:PATH = $dir + [IO.Path]::PathSeparator + $env:PATH; return }
  $u = [Environment]::GetEnvironmentVariable('Path', 'User')
  $parts = @()
  if ($u) { $parts = $u.Split(';') | Where-Object { $_ } }
  if (-not ($parts | Where-Object { $_.TrimEnd('\') -ieq $dir.TrimEnd('\') })) {
    $parts = @($dir) + $parts
    [Environment]::SetEnvironmentVariable('Path', ($parts -join ';'), 'User')
  }
  if (-not (($env:Path.Split(';')) | Where-Object { $_.TrimEnd('\') -ieq $dir.TrimEnd('\') })) { $env:Path = $dir + ';' + $env:Path }
}

function Get-NodeMajor {
  $n = Get-Command node -ErrorAction SilentlyContinue
  if (-not $n) { return 0 }
  $v = (& node -v 2>$null)
  if ($v -match '^v(\d+)') { return [int]$Matches[1] }
  return 0
}

function Install-NodeZip {
  $arch = 'x64'
  if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { $arch = 'arm64' }
  $base = 'https://nodejs.org/dist/latest-v22.x'
  $sums = (Invoke-WebRequest -UseBasicParsing -UserAgent $UA -Uri "$base/SHASUMS256.txt").Content
  $file = ($sums -split "`n" | ForEach-Object { ($_ -split '\s+')[1] } | Where-Object { $_ -match "^node-v[\d.]+-win-$arch\.zip$" } | Select-Object -First 1)
  if (-not $file) { return $false }
  $tmp = Join-Path $env:TEMP $file
  Write-Host "أنزّل $file ..."
  Invoke-WebRequest -UseBasicParsing -UserAgent $UA -Uri "$base/$file" -OutFile $tmp
  $dest = Join-Path $env:LOCALAPPDATA 'moha-node'
  if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
  $ex = Join-Path $env:TEMP ('moha-node-' + [guid]::NewGuid().ToString('N'))
  Expand-Archive -Path $tmp -DestinationPath $ex -Force
  $inner = Get-ChildItem $ex | Select-Object -First 1
  Move-Item $inner.FullName $dest
  Remove-Item -Force $tmp -ErrorAction SilentlyContinue
  Remove-Item -Recurse -Force $ex -ErrorAction SilentlyContinue
  Add-UserPath $dest
  return $true
}

function Ensure-Node {
  $m = Get-NodeMajor
  if ($m -ge $NodeMin) { Ok ("Node.js موجود (" + (& node -v) + ")"); return $true }
  if ($m -gt 0) { Warn 'Node.js قديم، بركّب نسخة أحدث...' } else { Warn 'Node.js مو موجود، بركّبه الحين...' }
  if (Get-Command winget -ErrorAction SilentlyContinue) {
    Write-Host 'أركّبه عن طريق winget (لو طلع لك سؤال من ويندوز اضغط Yes)...'
    & winget install --id OpenJS.NodeJS.LTS -e --silent --accept-source-agreements --accept-package-agreements | Out-Host
    Refresh-Path
  }
  if ((Get-NodeMajor) -lt $NodeMin) {
    Write-Host 'أركّب Node.js داخل مجلدك (بدون أدمن)...'
    try { [void](Install-NodeZip) } catch { Warn ('فشل التنزيل: ' + $_.Exception.Message) }
  }
  $m = Get-NodeMajor
  if ($m -ge $NodeMin) { Ok ("تركّب Node.js (" + (& node -v) + ")"); return $true }
  Bad 'ما قدرت أركّب Node.js. ركّبه يدوي من https://nodejs.org (نسخة LTS) وشغّل الأداة مرة ثانية.'
  return $false
}

function Npm-Cmd { if ($IsWin) { 'npm.cmd' } else { 'npm' } }
function Codex-Cmd {
  if ($IsWin) { $c = Get-Command codex.cmd -ErrorAction SilentlyContinue; if ($c) { return $c.Source } }
  $c = Get-Command codex -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($c) { return $c.Source }
  return $null
}

function Ensure-Codex {
  $npm = Npm-Cmd
  if (Codex-Cmd) { Step 'أحدّث Codex لآخر نسخة...' } else { Step 'أركّب Codex CLI...' }
  & $npm install -g '@openai/codex@latest' --no-fund --no-audit --loglevel=error | Out-Host
  if ($LASTEXITCODE -ne 0) { Bad 'ما قدرت أركّب Codex عن طريق npm. شيك على النت وجرب مرة ثانية.'; return $false }
  $prefix = (& $npm prefix -g 2>$null)
  if ($prefix) {
    $prefix = $prefix.Trim()
    if ($IsWin) { Add-UserPath $prefix } else { Add-UserPath (Join-Path $prefix 'bin') }
  }
  $c = Codex-Cmd
  if ($c) { Ok ('Codex جاهز (' + ((& $c --version 2>$null) | Select-Object -First 1) + ')'); return $true }
  Bad 'Codex تركّب بس ما لقيته. سكّر النافذة وشغّل الأداة مرة ثانية.'
  return $false
}

function Read-Key {
  $sec = Read-Host -AsSecureString 'المفتاح'
  if ($null -eq $sec -or $sec.Length -eq 0) { return '' }
  $b = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
  try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($b) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b) }
}

# ================= البداية =================
try { Clear-Host } catch {}
Write-Host '==============================================' -ForegroundColor Cyan
Write-Host '   تركيب Codex على Refuseless  (مزوّد moha)' -ForegroundColor Cyan
Write-Host '==============================================' -ForegroundColor Cyan
Write-Host 'بتحط مفتاحك بس، والباقي كله أسويه أنا.'

if (-not (Test-Path $Core)) { Bad 'الملف moha-core.js ناقص. فك الضغط عن الملف كامل (Extract All) وشغّل من جديد.'; Finish 1 }

if (-not $env:MOHA_SKIP_PREREQS) {
  Step '١) أشيك على البرامج اللازمة...'
  if (-not (Ensure-Node)) { Finish 1 }
  if (-not (Ensure-Codex)) { Finish 1 }
} else { Warn '(وضع تجربة: تخطيت تركيب البرامج)' }

Step '٢) حط مفتاح Refuseless'
Write-Host 'الصق المفتاح (كليك يمين أو Ctrl+V) واضغط Enter. ما بيبان وأنت تكتبه، وهذا طبيعي.'
$rc = 1
for ($try = 1; $try -le 3; $try++) {
  if ($env:MOHA_TEST_KEY_STDIN) { $key = [Console]::In.ReadLine() } else { $key = Read-Key }
  if ($null -eq $key) { $key = '' }
  $key = ($key -replace '\s', '')
  if (-not $key) { if ($try -ge 3) { Bad 'ما حطيت مفتاح.'; Finish 1 }; Warn 'ما وصلني شي، الصق المفتاح مرة ثانية:'; continue }
  Step '٣) أضبط Codex وأجيب النماذج وأجرب الاتصال...'
  $env:MOHA_SETUP_KEY = $key
  & node $Core
  $rc = $LASTEXITCODE
  Remove-Item Env:\MOHA_SETUP_KEY -ErrorAction SilentlyContinue
  $key = $null
  if ($rc -eq 3 -and $try -lt 3) { Warn 'الصق المفتاح الصحيح مرة ثانية:'; continue }
  break
}
if ($rc -ne 0 -and $rc -ne 5) { Finish 1 }

Step '٤) أجرب Codex نفسه على نموذجك...'
$codex = Codex-Cmd
$crc = 1
if (-not $codex) { Bad 'ما لقيت Codex.' } else {
  $td = Join-Path ([IO.Path]::GetTempPath()) ('moha-test-' + [guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Path $td | Out-Null
  $out = Join-Path $td 'out.txt'; $errf = Join-Path $td 'err.txt'; $inp = Join-Path $td 'in.txt'
  Set-Content -Path $inp -Value '' -Encoding ASCII
  $p = Start-Process -FilePath $codex -ArgumentList 'exec --skip-git-repo-check --ephemeral -s read-only "Reply with exactly: OK"' `
        -WorkingDirectory $td -NoNewWindow -PassThru -RedirectStandardOutput $out -RedirectStandardError $errf -RedirectStandardInput $inp
  $null = $p.Handle  # مهم في PowerShell 5.1 عشان ExitCode يرجع صح
  if ($p.WaitForExit(150000)) { $p.WaitForExit(); $crc = $p.ExitCode } else {
    try { if ($IsWin) { & taskkill /PID $p.Id /T /F | Out-Null } else { $p.Kill() } } catch {}
    $crc = 124
  }
  if ($crc -eq 0) { Ok 'Codex اشتغل على Refuseless بنجاح 🎉' } else {
    Bad 'Codex ما قدر يرد. هذي آخر سطور الخطأ:'
    $lines = @()
    if (Test-Path $out) { $lines += Get-Content $out -Encoding UTF8 }
    if (Test-Path $errf) { $lines += Get-Content $errf -Encoding UTF8 }
    $lines | Select-Object -Last 8 | ForEach-Object { Write-Host ('   ' + $_) }
    if ($crc -eq 124) { Warn 'أخذ وقت طويل وما رد.' }
    Warn 'الإعدادات انحفظت. لو المشكلة من النت أو الرصيد، حلها وشغّل الأداة مرة ثانية.'
  }
  Remove-Item -Recurse -Force $td -ErrorAction SilentlyContinue
}

Step '✨ خلاص! طريقة الاستخدام:'
Write-Host '• افتح PowerShell أو Terminal جديد واكتب:  codex'
Write-Host '• تبي نموذج معيّن:   codex -m اسم-النموذج'
Write-Host '• أو بالبروفايل:     codex -p اسم-البروفايل'
Write-Host '• داخل Codex تقدر تغيّر النموذج بـ  /model'
Write-Host '• تطبيق Codex للكمبيوتر يقرا نفس الإعدادات، بس سكّره وافتحه من جديد.'
Write-Host ''
$resFile = Join-Path $CodexDir 'moha-setup-result.json'
if (Test-Path $resFile) {
  Write-Host 'النماذج اللي أضفتها (النموذج ← البروفايل):'
  $res = Get-Content $resFile -Raw -Encoding UTF8 | ConvertFrom-Json
  foreach ($m in $res.models) {
    $star = '   '; if ($m.s -eq $res.default_model) { $star = '⭐ ' }
    Write-Host ('  ' + $star + $m.s + '   ←   codex -p ' + $m.p)
  }
}
Write-Host ''
Write-Host 'للحذف وإرجاع كل شي: شغّل أداة التنظيف (1-Cleanup-Windows.bat).'
if ($crc -eq 0) { Finish 0 } else { Finish 2 }
