# Set up Codex on Refuseless (provider moha) -- Windows 10/11
# You only paste the API key; everything else is automatic. Works on PowerShell 5.1 without admin.
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch {}

$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Core = Join-Path $Here 'moha-core.js'
$NodeMin = 18
$IsWin = ($env:OS -eq 'Windows_NT')
if ($env:CODEX_HOME) { $CodexDir = $env:CODEX_HOME } else { $CodexDir = Join-Path $HOME '.codex' }
$UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) codex-moha-setup/1.0.1'
$NpmTimeoutMs = 360000

function Ok($m)   { Write-Host ('[OK] ' + $m) -ForegroundColor Green }
function Warn($m) { Write-Host ('[!] ' + $m) -ForegroundColor Yellow }
function Bad($m)  { Write-Host ('[ERROR] ' + $m) -ForegroundColor Red }
function Step($m) { Write-Host ''; Write-Host $m -ForegroundColor Cyan }
function Finish($code) {
  Write-Host ''
  if (-not $env:MOHA_NO_PAUSE) { [void](Read-Host 'Press Enter to close') }
  exit $code
}

function Refresh-Path {
  if (-not $IsWin) { return }
  $m = [Environment]::GetEnvironmentVariable('Path', 'Machine')
  $u = [Environment]::GetEnvironmentVariable('Path', 'User')
  $env:Path = (@($m, $u) | Where-Object { $_ }) -join ';'
  $extra = @(
    (Join-Path $env:ProgramFiles 'nodejs'),
    (Join-Path ${env:ProgramFiles(x86)} 'nodejs'),
    (Join-Path $env:LOCALAPPDATA 'Programs\nodejs'),
    (Join-Path $env:LOCALAPPDATA 'moha-node'),
    (Join-Path $env:APPDATA 'npm')
  )
  foreach ($d in $extra) {
    if (-not $d -or -not (Test-Path $d)) { continue }
    $has = (Test-Path (Join-Path $d 'node.exe')) -or (Test-Path (Join-Path $d 'npm.cmd')) -or (Test-Path (Join-Path $d 'codex.cmd'))
    if (-not $has) { continue }
    if (-not (($env:Path.Split(';')) | Where-Object { $_.TrimEnd('\') -ieq $d.TrimEnd('\') })) {
      $env:Path = $d + ';' + $env:Path
    }
  }
}

function Add-UserPath($dir) {
  if (-not $dir) { return }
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

function Find-NodeDir {
  Refresh-Path
  $candidates = @()
  if ($IsWin) {
    foreach ($d in $env:Path.Split(';')) { if ($d) { $candidates += $d } }
    $candidates += (Join-Path $env:ProgramFiles 'nodejs')
    $candidates += (Join-Path ${env:ProgramFiles(x86)} 'nodejs')
    $candidates += (Join-Path $env:LOCALAPPDATA 'Programs\nodejs')
    $candidates += (Join-Path $env:LOCALAPPDATA 'moha-node')
    foreach ($d in $candidates) {
      if ($d -and (Test-Path (Join-Path $d 'node.exe'))) { return $d.TrimEnd('\') }
    }
  } else {
    $cmd = Get-Command node -ErrorAction SilentlyContinue
    if ($cmd) { return (Split-Path -Parent $cmd.Source) }
  }
  return $null
}

function Get-NodeMajor {
  $dir = Find-NodeDir
  $node = $null
  if ($dir) {
    if ($IsWin) { $node = Join-Path $dir 'node.exe' } else { $node = Join-Path $dir 'node' }
  }
  if (-not $node -or -not (Test-Path $node)) {
    $c = Get-Command node -ErrorAction SilentlyContinue
    if ($c) { $node = $c.Source } else { return 0 }
  }
  $v = (& $node -v 2>$null)
  if ($v -match '^v(\d+)') { return [int]$Matches[1] }
  return 0
}

function Get-NodeVer {
  $dir = Find-NodeDir
  if (-not $dir) { return '' }
  $exe = Join-Path $dir 'node'
  if ($IsWin) { $exe = Join-Path $dir 'node.exe' }
  if (Test-Path $exe) { return ((& $exe -v 2>$null) | Select-Object -First 1) }
  return ''
}

function Install-NodeZip {
  $arch = 'x64'
  if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { $arch = 'arm64' }
  $base = 'https://nodejs.org/dist/latest-v22.x'
  $sums = (Invoke-WebRequest -UseBasicParsing -UserAgent $UA -Uri "$base/SHASUMS256.txt").Content
  $file = ($sums -split "`n" | ForEach-Object { ($_ -split '\s+')[1] } | Where-Object { $_ -match "^node-v[\d.]+-win-$arch\.zip$" } | Select-Object -First 1)
  if (-not $file) { return $false }
  $tmp = Join-Path $env:TEMP $file
  Write-Host "Downloading $file ..."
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
  Refresh-Path
  return $true
}

function Ensure-Node {
  $m = Get-NodeMajor
  if ($m -ge $NodeMin) { Ok ("Node.js is already installed (" + (Get-NodeVer) + ")"); return $true }
  if ($m -gt 0) { Warn 'Node.js is too old. Installing a newer version...' } else { Warn 'Node.js is not installed. Installing it now...' }
  if (Get-Command winget -ErrorAction SilentlyContinue) {
    Write-Host 'Installing with winget (if Windows asks a question, click Yes)...'
    & winget install --id OpenJS.NodeJS.LTS -e --silent --accept-source-agreements --accept-package-agreements | Out-Host
    Start-Sleep -Seconds 2
    Refresh-Path
  }
  if ((Get-NodeMajor) -lt $NodeMin) {
    Write-Host 'Installing Node.js into your user folder (no admin needed)...'
    try { [void](Install-NodeZip) } catch { Warn ('Download failed: ' + $_.Exception.Message) }
    Refresh-Path
  }
  $m = Get-NodeMajor
  if ($m -ge $NodeMin) { Ok ("Installed Node.js (" + (Get-NodeVer) + ")"); return $true }
  Bad 'Could not install Node.js. Install the LTS version from https://nodejs.org and run this tool again.'
  return $false
}

function Get-NpmCmd {
  $dir = Find-NodeDir
  if ($dir) {
    if ($IsWin) {
      foreach ($n in @('npm.cmd', 'npm.exe')) {
        $p = Join-Path $dir $n
        if (Test-Path $p) { return $p }
      }
    } else {
      $p = Join-Path $dir 'npm'
      if (Test-Path $p) { return $p }
    }
  }
  if ($IsWin) {
    $c = Get-Command npm.cmd -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
  }
  $c = Get-Command npm -ErrorAction SilentlyContinue
  if ($c) { return $c.Source }
  return $null
}

function Get-UserNpmPrefix {
  if ($IsWin) { return (Join-Path $env:APPDATA 'npm') }
  return (Join-Path $HOME '.npm-global')
}

function Test-WritableDir($dir) {
  if (-not $dir) { return $false }
  try {
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $t = Join-Path $dir ('moha-write-test-' + [guid]::NewGuid().ToString('N'))
    [IO.File]::WriteAllText($t, 'ok')
    Remove-Item -Force $t -ErrorAction SilentlyContinue
    return $true
  } catch { return $false }
}

function Get-CodexCmd {
  Refresh-Path
  $dirs = @()
  $dirs += Get-UserNpmPrefix
  $nd = Find-NodeDir
  if ($nd) { $dirs += $nd }
  if ($IsWin) { $dirs += $env:Path.Split(';') }
  else { $dirs += $env:PATH.Split([IO.Path]::PathSeparator) }
  foreach ($d in $dirs) {
    if (-not $d) { continue }
    if ($IsWin) {
      foreach ($n in @('codex.cmd', 'codex.exe')) {
        $p = Join-Path $d $n
        if (Test-Path $p) { return $p }
      }
    } else {
      $p = Join-Path $d 'codex'
      if (Test-Path $p) { return $p }
    }
  }
  if ($IsWin) {
    $c = Get-Command codex.cmd -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
  }
  $c = Get-Command codex -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($c) { return $c.Source }
  return $null
}

function Stop-Tree($proc) {
  if (-not $proc) { return }
  try {
    if ($IsWin) { & taskkill /PID $proc.Id /T /F | Out-Null } else { $proc.Kill() }
  } catch {}
}

# Run npm with visible progress, stdin from NUL (no hidden prompts), and a 6-minute timeout.
function Invoke-NpmCodexInstall($npmCmd, $prefix) {
  Write-Host 'This can take 1-3 minutes, please wait...'
  $env:CI = '1'
  $env:npm_config_yes = 'true'
  $env:npm_config_fund = 'false'
  $env:npm_config_audit = 'false'
  $env:npm_config_update_notifier = 'false'
  $env:npm_config_progress = 'true'
  $args = @()
  if ($prefix) { $args += '--prefix'; $args += $prefix }
  $args += @('install', '-g', '@openai/codex@latest', '--no-fund', '--no-audit', '--prefer-online', '--foreground-scripts', '--loglevel', 'http')
  $stdin = $(if ($IsWin) { 'NUL' } else { '/dev/null' })
  $file = $npmCmd
  $argList = $args
  if ($IsWin) {
    $file = $env:ComSpec
    if (-not $file) { $file = 'C:\Windows\System32\cmd.exe' }
    # Quote paths so "Program Files" and user names with spaces work.
    $q = @()
    foreach ($a in (@($npmCmd) + $args)) {
      if ($a -match '[\s"]') { $q += ('"' + ($a -replace '"', '""') + '"') } else { $q += $a }
    }
    $argList = '/d /s /c "' + ($q -join ' ') + '"'
  }
  $wd = $env:TEMP
  if (-not $wd) { $wd = $env:TMPDIR }
  if (-not $wd) { $wd = [IO.Path]::GetTempPath() }
  $p = Start-Process -FilePath $file -ArgumentList $argList -WorkingDirectory $wd -NoNewWindow -PassThru -RedirectStandardInput $stdin
  $null = $p.Handle
  if (-not $p.WaitForExit($NpmTimeoutMs)) {
    Stop-Tree $p
    return 124
  }
  $p.WaitForExit()
  return $p.ExitCode
}

function Test-CodexWorks {
  $c = Get-CodexCmd
  if (-not $c) { return $false }
  try {
    $v = & $c --version 2>$null
    if ($LASTEXITCODE -eq 0 -and $v) { return $true }
  } catch {}
  return $false
}

function Ensure-Codex {
  $npm = Get-NpmCmd
  if (-not $npm) { Bad 'npm was not found. Close this window, open a new one, and run the tool again.'; return $false }
  if (Get-CodexCmd) { Step 'Updating Codex to the latest version...' } else { Step 'Installing Codex CLI...' }

  $defaultPrefix = $null
  try { $defaultPrefix = ((& $npm prefix -g 2>$null) | Out-String).Trim() } catch {}
  $userPrefix = Get-UserNpmPrefix
  $usePrefix = $null
  if ($defaultPrefix -and (Test-WritableDir $defaultPrefix)) {
    $usePrefix = $null
    Write-Host ('npm folder: ' + $defaultPrefix)
  } else {
    $usePrefix = $userPrefix
    if ($defaultPrefix) {
      Warn ('The default npm folder is not writable (' + $defaultPrefix + '). Installing into your user folder instead: ' + $userPrefix)
    } else {
      Write-Host ('Installing into your user folder: ' + $userPrefix)
    }
    if (-not (Test-Path $usePrefix)) { New-Item -ItemType Directory -Force -Path $usePrefix | Out-Null }
    if ($IsWin) { Add-UserPath $usePrefix } else { Add-UserPath (Join-Path $usePrefix 'bin') }
  }

  $okInstall = $false
  $prefixesToTry = @($usePrefix)
  if ($usePrefix -ne $userPrefix) { $prefixesToTry += $userPrefix }

  foreach ($pfx in $prefixesToTry) {
    if ($pfx -and $pfx -ne $usePrefix) {
      Warn 'The first install did not work. Retrying in your user folder...'
      if (-not (Test-Path $pfx)) { New-Item -ItemType Directory -Force -Path $pfx | Out-Null }
      if ($IsWin) { Add-UserPath $pfx } else { Add-UserPath (Join-Path $pfx 'bin') }
    }
    $tries = 0
    while ($tries -lt 2) {
      $tries++
      if ($tries -gt 1) { Warn 'The install took too long or failed. Retrying...' }
      $code = Invoke-NpmCodexInstall $npm $pfx
      if ($code -eq 0) { $okInstall = $true; break }
      if ($code -eq 124) { Bad 'npm install timed out after 6 minutes (no response).' }
      else { Warn ('npm install exited with code ' + $code + '.') }
    }
    if ($okInstall) { break }
  }

  Refresh-Path
  if (Test-CodexWorks) {
    $c = Get-CodexCmd
    Ok ('Codex is ready (' + ((& $c --version 2>$null) | Select-Object -First 1) + ')')
    return $true
  }
  Bad 'Could not install Codex, or codex --version failed. Check your internet, then run this tool again.'
  return $false
}

function Read-Key {
  $sec = Read-Host -AsSecureString 'API key'
  if ($null -eq $sec -or $sec.Length -eq 0) { return '' }
  $b = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
  try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($b) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b) }
}

try { Clear-Host } catch {}
Write-Host '==============================================' -ForegroundColor Cyan
Write-Host '   Codex + Refuseless setup  (provider moha)' -ForegroundColor Cyan
Write-Host '==============================================' -ForegroundColor Cyan
Write-Host 'Paste your API key. I will do the rest.'

if (-not (Test-Path $Core)) { Bad 'moha-core.js is missing. Extract the full ZIP (Extract All) and run again.'; Finish 1 }

if (-not $env:MOHA_SKIP_PREREQS) {
  Step '1) Checking required programs...'
  if (-not (Ensure-Node)) { Finish 1 }
  if (-not (Ensure-Codex)) { Finish 1 }
} else { Warn '(test mode: skipped installing programs)' }

Step '2) Enter your Refuseless API key'
Write-Host 'Paste the key (right-click or Ctrl+V) and press Enter. It will not be shown as you type, that is normal.'
$rc = 1
for ($try = 1; $try -le 3; $try++) {
  if ($env:MOHA_TEST_KEY_STDIN) { $key = [Console]::In.ReadLine() } else { $key = Read-Key }
  if ($null -eq $key) { $key = '' }
  $key = ($key -replace '\s', '')
  if (-not $key) { if ($try -ge 3) { Bad 'No API key was entered.'; Finish 1 }; Warn 'Nothing was received. Paste the key again:'; continue }
  Step '3) Configuring Codex, fetching models, and testing the connection...'
  $env:MOHA_SETUP_KEY = $key
  & node $Core
  $rc = $LASTEXITCODE
  Remove-Item Env:\MOHA_SETUP_KEY -ErrorAction SilentlyContinue
  $key = $null
  if ($rc -eq 3 -and $try -lt 3) { Warn 'Paste the correct key again:'; continue }
  break
}
if ($rc -ne 0 -and $rc -ne 5) { Finish 1 }

Step '4) Testing Codex itself on your model...'
$codex = Get-CodexCmd
$crc = 1
if (-not $codex) { Bad 'Codex was not found.' } else {
  $td = Join-Path ([IO.Path]::GetTempPath()) ('moha-test-' + [guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Path $td | Out-Null
  $out = Join-Path $td 'out.txt'; $errf = Join-Path $td 'err.txt'; $inp = Join-Path $td 'in.txt'
  Set-Content -Path $inp -Value '' -Encoding ASCII
  $p = Start-Process -FilePath $codex -ArgumentList 'exec --skip-git-repo-check --ephemeral -s read-only "Reply with exactly: OK"' `
        -WorkingDirectory $td -NoNewWindow -PassThru -RedirectStandardOutput $out -RedirectStandardError $errf -RedirectStandardInput $inp
  $null = $p.Handle  # needed on PowerShell 5.1 so ExitCode is set correctly
  if ($p.WaitForExit(150000)) { $p.WaitForExit(); $crc = $p.ExitCode } else {
    try { if ($IsWin) { & taskkill /PID $p.Id /T /F | Out-Null } else { $p.Kill() } } catch {}
    $crc = 124
  }
  if ($crc -eq 0) { Ok 'Codex is working on Refuseless.' } else {
    Bad 'Codex could not reply. Last error lines:'
    $lines = @()
    if (Test-Path $out) { $lines += Get-Content $out -Encoding UTF8 }
    if (Test-Path $errf) { $lines += Get-Content $errf -Encoding UTF8 }
    $lines | Select-Object -Last 8 | ForEach-Object { Write-Host ('   ' + $_) }
    if ($crc -eq 124) { Warn 'It took too long and did not reply.' }
    Warn 'Settings were saved. If this is a network or balance issue, fix it and run the tool again.'
  }
  Remove-Item -Recurse -Force $td -ErrorAction SilentlyContinue
}

Step 'Done. How to use it:'
Write-Host '- Open a new PowerShell or Terminal window and type:  codex'
Write-Host '- A specific model:   codex -m model-name'
Write-Host '- Or by profile:      codex -p profile-name'
Write-Host '- Inside Codex, switch models with  /model'
Write-Host '- The Codex desktop app reads the same settings. Close it and open it again.'
Write-Host ''
$resFile = Join-Path $CodexDir 'moha-setup-result.json'
if (Test-Path $resFile) {
  Write-Host 'Models added (model -> profile):'
  $res = Get-Content $resFile -Raw -Encoding UTF8 | ConvertFrom-Json
  foreach ($m in $res.models) {
    $star = '  '; if ($m.s -eq $res.default_model) { $star = '* ' }
    Write-Host ('  ' + $star + $m.s + '   ->   codex -p ' + $m.p)
  }
}
Write-Host ''
Write-Host 'To remove everything: run the cleanup tool (1-Cleanup-Windows.bat).'
if ($crc -eq 0) { Finish 0 } else { Finish 2 }
