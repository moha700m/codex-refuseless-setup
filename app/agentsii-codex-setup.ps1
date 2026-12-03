# agentsii Codex Setup -- engine (setup + cleanup logic, shared by the GUI and headless mode)

# Startup trace (never contains the key): helps diagnose compiled-exe startup problems.
try {
  $traceDir = $env:TEMP; if (-not $traceDir) { $traceDir = [IO.Path]::GetTempPath() }
  $script:TraceFile = Join-Path $traceDir 'agentsii-startup-trace.log'
  $cl = ''
  try { $cl = [Environment]::CommandLine } catch {}
  [IO.File]::AppendAllText($script:TraceFile, ((Get-Date -Format 'HH:mm:ss') + ' pid=' + $PID + ' cmdline=[' + $cl + '] args=[' + (@($args) -join ' ') + '] workerenv=[' + $env:AGENTSII_WORKER + '] ps=' + $PSVersionTable.PSVersion + "`r`n"))
} catch {}
function Write-Trace($m) { try { if ($script:TraceFile) { [IO.File]::AppendAllText($script:TraceFile, ((Get-Date -Format 'HH:mm:ss') + ' ' + $m + "`r`n")) } } catch {} }
# Ported from codex-refuseless-setup v1.0.1. The API key is passed only in memory / process env and is never written to the log.

$script:AppVersion = '2.0.0'
$script:BaseUrl = 'https://api.refuseless.com/v1'
if ($env:MOHA_BASE_URL) { $script:BaseUrl = $env:MOHA_BASE_URL.TrimEnd('/') }
$script:ProviderId = 'moha'
$script:UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) codex-moha-setup/' + $script:AppVersion
$script:Known = @('glm-5.3-abliterated', 'glm-5.3-flash-abliterated', 'deepseek-v4.1-flash-abliterated', 'deepseek-v4.1-flash-fast', 'minimax-m3.1-flash')
$script:NodeMin = 18
$script:IsWin = ($env:OS -eq 'Windows_NT')
$script:NpmTimeoutSec = 360
if ($env:AGENTSII_NPM_TIMEOUT) { $script:NpmTimeoutSec = [int]$env:AGENTSII_NPM_TIMEOUT }
$script:LogCb = $null
$script:ProgressCb = $null
$script:Secrets = New-Object System.Collections.ArrayList

function Add-Secret($s) { if ($s -and $s.Length -ge 6 -and -not $script:Secrets.Contains($s)) { [void]$script:Secrets.Add($s) } }

function Protect-Text($t) {
  if ($null -eq $t) { return '' }
  $t = [string]$t
  foreach ($s in $script:Secrets) { if ($s) { $t = $t.Replace($s, '***') } }
  $t = [regex]::Replace($t, '(?i)\b(sk|rl)[-_][A-Za-z0-9_\-]{8,}', '***')
  $t = [regex]::Replace($t, '(?i)(bearer\s+)[A-Za-z0-9._\-]{8,}', '$1***')
  return $t
}

function Write-Log($level, $msg) {
  $msg = Protect-Text $msg
  if ($script:LogCb) { & $script:LogCb $level $msg } else { [Console]::Out.WriteLine('[' + $level + '] ' + $msg) }
}

function Send-Progress($id, $state, $detail) {
  if ($script:ProgressCb) { & $script:ProgressCb $id $state (Protect-Text $detail) }
}

function Get-CodexDir {
  if ($env:CODEX_HOME -and $env:CODEX_HOME.Trim()) { return $env:CODEX_HOME.Trim() }
  return (Join-Path $HOME '.codex')
}

function Get-TempDir {
  if ($env:TEMP) { return $env:TEMP }
  if ($env:TMPDIR) { return $env:TMPDIR }
  return [IO.Path]::GetTempPath()
}

function Get-NullDevice { if ($script:IsWin) { return 'NUL' } return '/dev/null' }

function ConvertTo-TomlString($s) {
  $sb = New-Object System.Text.StringBuilder
  [void]$sb.Append('"')
  foreach ($ch in ([string]$s).ToCharArray()) {
    $c = [int]$ch
    if ($ch -eq '\') { [void]$sb.Append('\\') }
    elseif ($ch -eq '"') { [void]$sb.Append('\"') }
    elseif ($ch -eq "`n") { [void]$sb.Append('\n') }
    elseif ($ch -eq "`r") { [void]$sb.Append('\r') }
    elseif ($ch -eq "`t") { [void]$sb.Append('\t') }
    elseif ($c -lt 32 -or $c -eq 127) { [void]$sb.Append('\u' + $c.ToString('x4')) }
    else { [void]$sb.Append($ch) }
  }
  [void]$sb.Append('"')
  return $sb.ToString()
}

function Get-CleanKey($k) {
  if ($null -eq $k) { return '' }
  $k = ([string]$k) -replace '[\r\n\t]', ''
  $k = $k.Trim()
  $k = $k -replace '^(?i)bearer\s+', ''
  $k = $k -replace '^["'']|["'']$', ''
  return $k.Trim()
}

function Write-Utf8NoBom($path, $text) {
  $enc = New-Object System.Text.UTF8Encoding($false)
  $tmp = $path + '.tmp-' + $PID
  [IO.File]::WriteAllText($tmp, $text, $enc)
  if (Test-Path $path) { Remove-Item -Force $path }
  Move-Item -Force $tmp $path
}

# ---------- PATH / Node / npm discovery ----------

function Refresh-Path {
  if (-not $script:IsWin) { return }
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
  if (-not $script:IsWin) { $env:PATH = $dir + [IO.Path]::PathSeparator + $env:PATH; return }
  $u = [Environment]::GetEnvironmentVariable('Path', 'User')
  $parts = @()
  if ($u) { $parts = @($u.Split(';') | Where-Object { $_ }) }
  if (-not ($parts | Where-Object { $_.TrimEnd('\') -ieq $dir.TrimEnd('\') })) {
    $parts = @($dir) + $parts
    [Environment]::SetEnvironmentVariable('Path', ($parts -join ';'), 'User')
  }
  if (-not (($env:Path.Split(';')) | Where-Object { $_.TrimEnd('\') -ieq $dir.TrimEnd('\') })) { $env:Path = $dir + ';' + $env:Path }
}

function Find-NodeDir {
  Refresh-Path
  if ($script:IsWin) {
    $candidates = @()
    foreach ($d in $env:Path.Split(';')) { if ($d) { $candidates += $d } }
    $candidates += (Join-Path $env:ProgramFiles 'nodejs')
    $candidates += (Join-Path ${env:ProgramFiles(x86)} 'nodejs')
    $candidates += (Join-Path $env:LOCALAPPDATA 'Programs\nodejs')
    $candidates += (Join-Path $env:LOCALAPPDATA 'moha-node')
    foreach ($d in $candidates) {
      if ($d -and (Test-Path (Join-Path $d 'node.exe'))) { return $d.TrimEnd('\') }
    }
  } else {
    $cmd = Get-Command node -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) { return (Split-Path -Parent $cmd.Source) }
  }
  return $null
}

function Get-NodeExe {
  $dir = Find-NodeDir
  if ($dir) {
    if ($script:IsWin) { $p = Join-Path $dir 'node.exe' } else { $p = Join-Path $dir 'node' }
    if (Test-Path $p) { return $p }
  }
  $c = Get-Command node -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($c) { return $c.Source }
  return $null
}

function Get-NodeMajor {
  $node = Get-NodeExe
  if (-not $node) { return 0 }
  $v = (& $node -v 2>$null)
  if ($v -match '^v(\d+)') { return [int]$Matches[1] }
  return 0
}

function Get-NodeVer {
  $node = Get-NodeExe
  if (-not $node) { return '' }
  return (((& $node -v 2>$null) | Select-Object -First 1) -as [string])
}

function Install-NodeZip {
  $arch = 'x64'
  if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { $arch = 'arm64' }
  $base = 'https://nodejs.org/dist/latest-v22.x'
  $sums = (Invoke-WebRequest -UseBasicParsing -UserAgent $script:UA -Uri "$base/SHASUMS256.txt").Content
  if ($sums -is [byte[]]) { $sums = [Text.Encoding]::UTF8.GetString($sums) }
  $file = ($sums -split "`n" | ForEach-Object { ($_ -split '\s+')[1] } | Where-Object { $_ -match "^node-v[\d.]+-win-$arch\.zip$" } | Select-Object -First 1)
  if (-not $file) { return $false }
  $tmp = Join-Path (Get-TempDir) $file
  Write-Log 'info' ("Downloading " + $file + " ...")
  Invoke-WebRequest -UseBasicParsing -UserAgent $script:UA -Uri "$base/$file" -OutFile $tmp
  $dest = Join-Path $env:LOCALAPPDATA 'moha-node'
  if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
  $ex = Join-Path (Get-TempDir) ('moha-node-' + [guid]::NewGuid().ToString('N'))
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
  if ($m -ge $script:NodeMin) { Write-Log 'ok' ("Node.js is installed (" + (Get-NodeVer) + ")"); return $true }
  if ($m -gt 0) { Write-Log 'warn' 'Node.js is too old. Installing a newer version...' } else { Write-Log 'warn' 'Node.js is not installed. Installing it now...' }
  if ($script:IsWin -and (Get-Command winget -ErrorAction SilentlyContinue)) {
    Write-Log 'info' 'Installing Node.js LTS with winget (if Windows asks a question, click Yes)...'
    $r = Invoke-LoggedProcess 'winget' @('install', '--id', 'OpenJS.NodeJS.LTS', '-e', '--silent', '--accept-source-agreements', '--accept-package-agreements', '--disable-interactivity') 600 $null
    Start-Sleep -Seconds 2
    Refresh-Path
  }
  if ((Get-NodeMajor) -lt $script:NodeMin -and $script:IsWin) {
    Write-Log 'info' 'Installing Node.js into your user folder (no admin needed)...'
    try { [void](Install-NodeZip) } catch { Write-Log 'warn' ('Download failed: ' + $_.Exception.Message) }
    Refresh-Path
  }
  $m = Get-NodeMajor
  if ($m -ge $script:NodeMin) { Write-Log 'ok' ("Installed Node.js (" + (Get-NodeVer) + ")"); return $true }
  Write-Log 'error' 'Could not install Node.js. Install the LTS version from https://nodejs.org and try again.'
  return $false
}

function Get-NpmCmd {
  $dir = Find-NodeDir
  if ($dir) {
    if ($script:IsWin) {
      foreach ($n in @('npm.cmd', 'npm.exe')) {
        $p = Join-Path $dir $n
        if (Test-Path $p) { return $p }
      }
    } else {
      $p = Join-Path $dir 'npm'
      if (Test-Path $p) { return $p }
    }
  }
  if ($script:IsWin) {
    $c = Get-Command npm.cmd -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
  }
  $c = Get-Command npm -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($c) { return $c.Source }
  return $null
}

function Get-UserNpmPrefix {
  if ($script:IsWin) { return (Join-Path $env:APPDATA 'npm') }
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
  $sep = ';'
  if (-not $script:IsWin) { $sep = [string][IO.Path]::PathSeparator }
  $pathVar = $env:Path
  if (-not $script:IsWin) { $pathVar = $env:PATH }
  if ($pathVar) { $dirs += $pathVar.Split($sep) }
  foreach ($d in $dirs) {
    if (-not $d) { continue }
    if ($script:IsWin) {
      foreach ($n in @('codex.cmd', 'codex.exe')) {
        $p = Join-Path $d $n
        if (Test-Path $p) { return $p }
      }
    } else {
      $p = Join-Path $d 'codex'
      if (Test-Path $p) { return $p }
    }
  }
  if ($script:IsWin) {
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
    if ($script:IsWin) { & taskkill /PID $proc.Id /T /F 2>$null | Out-Null } else {
      # kill children too
      & pkill -TERM -P $proc.Id 2>$null
      $proc.Kill()
    }
  } catch {}
}

function ConvertTo-CmdLine($exe, $arguments) {
  $q = @()
  foreach ($a in (@($exe) + @($arguments))) {
    if ($null -eq $a) { continue }
    if ($a -match '[\s"]') { $q += ('"' + ($a -replace '"', '""') + '"') } else { $q += $a }
  }
  return ($q -join ' ')
}

# Run a process with stdin from NUL, output streamed to the log, and a timeout. Returns exit code (124 = timeout).
function Invoke-LoggedProcess($exe, $argList, $timeoutSec, $workDir, $showOutput = $true) {
  $outF = Join-Path (Get-TempDir) ('agentsii-out-' + [guid]::NewGuid().ToString('N') + '.txt')
  $errF = Join-Path (Get-TempDir) ('agentsii-err-' + [guid]::NewGuid().ToString('N') + '.txt')
  if (-not $workDir) { $workDir = Get-TempDir }
  $file = $exe
  $argsStr = ''
  if ($script:IsWin) {
    $file = $env:ComSpec
    if (-not $file) { $file = 'C:\Windows\System32\cmd.exe' }
    $argsStr = '/d /s /c "' + (ConvertTo-CmdLine $exe $argList) + '"'
  } else {
    $q = @()
    foreach ($a in @($argList)) { $q += ('"' + ($a -replace '"', '\"') + '"') }
    $argsStr = ($q -join ' ')
  }
  Write-Trace ('run: ' + $file + ' ' + $argsStr)
  $psi = New-Object System.Diagnostics.ProcessStartInfo
  $psi.FileName = $file
  $psi.Arguments = $argsStr
  $psi.WorkingDirectory = $workDir
  $psi.UseShellExecute = $false
  $psi.CreateNoWindow = $true
  $psi.RedirectStandardInput = $true
  $psi.RedirectStandardOutput = $true
  $psi.RedirectStandardError = $true
  $p = [System.Diagnostics.Process]::Start($psi)
  $p.StandardInput.Close()
  $outTask = $p.StandardOutput.ReadToEndAsync()
  $errTask = $p.StandardError.ReadToEndAsync()
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $lastBeat = 0
  $timedOut = $false
  while (-not $p.WaitForExit(500)) {
    if ($sw.Elapsed.TotalSeconds -ge $timeoutSec) { $timedOut = $true; Stop-Tree $p; break }
    $el = [int]$sw.Elapsed.TotalSeconds
    if ($el -ge $lastBeat + 20) {
      $lastBeat = $el
      Write-Log 'info' ('Still working... ' + $el + 's elapsed (please wait)')
    }
  }
  if (-not $timedOut) { $p.WaitForExit() }
  $code = 124
  if (-not $timedOut) { try { $code = $p.ExitCode } catch { $code = 1 } }
  $text = ''
  try {
    if ([Threading.Tasks.Task]::WaitAll(@($outTask, $errTask), 5000)) { $text = $outTask.Result + "`n" + $errTask.Result }
  } catch {}
  $script:LastProcText = [string]$text
  if ($showOutput -and $text) {
    $lines = @($text -split "`r?`n" | Where-Object { $_.Trim() } | ForEach-Object { ($_ -replace '[\x00-\x08\x0b\x0c\x0e-\x1f]', '').TrimEnd() })
    # keep it readable: drop npm progress spinner noise
    $lines = @($lines | Where-Object { $_ -notmatch '^\s*$' })
    if ($lines.Count -gt 40) { $lines = @($lines | Select-Object -First 20) + @('   ...') + @($lines | Select-Object -Last 20) }
    foreach ($l in $lines) { Write-Log 'dim' ('   ' + $l) }
  }
  return $code
}

function Test-CodexWorks {
  $c = Get-CodexCmd
  if (-not $c) { return $null }
  try {
    $script:LastProcText = ''
    $r = Invoke-LoggedProcess $c @('--version') 60 $null $false
    $v = ($script:LastProcText -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1)
    if ($r -eq 0 -and $v) { return [string]$v }
  } catch {}
  return $null
}

function Invoke-NpmCodexInstall($npmCmd, $prefix) {
  Write-Log 'info' 'This can take 1-3 minutes, please wait...'
  $env:CI = '1'
  $env:npm_config_yes = 'true'
  $env:npm_config_fund = 'false'
  $env:npm_config_audit = 'false'
  $env:npm_config_update_notifier = 'false'
  $env:npm_config_progress = 'false'
  $a = @()
  if ($prefix) { $a += '--prefix'; $a += $prefix }
  $a += @('install', '-g', '@openai/codex@latest', '--no-fund', '--no-audit', '--prefer-online', '--foreground-scripts', '--loglevel', 'http')
  Write-Log 'dim' ('   > ' + (ConvertTo-CmdLine $npmCmd $a))
  return (Invoke-LoggedProcess $npmCmd $a $script:NpmTimeoutSec $null $true)
}

function Ensure-Codex {
  $npm = Get-NpmCmd
  if (-not $npm) { Write-Log 'error' 'npm was not found. Restart the app and try again.'; return $false }
  $existing = Test-CodexWorks
  if ($existing) { Write-Log 'info' ('Codex is installed (' + $existing + '). Updating to the latest version...') } else { Write-Log 'info' 'Installing Codex CLI...' }

  $defaultPrefix = $null
  try {
    $pf = Join-Path (Get-TempDir) ('agentsii-prefix-' + [guid]::NewGuid().ToString('N') + '.txt')
    & $npm prefix -g > $pf 2>$null
    if (Test-Path $pf) { $defaultPrefix = ((Get-Content $pf -Raw) -replace '\s', ''); Remove-Item -Force $pf -ErrorAction SilentlyContinue }
  } catch {}
  $userPrefix = Get-UserNpmPrefix
  $usePrefix = $null
  if ($defaultPrefix -and (Test-WritableDir $defaultPrefix)) {
    Write-Log 'info' ('npm folder: ' + $defaultPrefix)
  } else {
    $usePrefix = $userPrefix
    if ($defaultPrefix) {
      Write-Log 'warn' ('The default npm folder is not writable (' + $defaultPrefix + '). Installing into your user folder instead: ' + $userPrefix)
    } else {
      Write-Log 'info' ('Installing into your user folder: ' + $userPrefix)
    }
    if (-not (Test-Path $usePrefix)) { New-Item -ItemType Directory -Force -Path $usePrefix | Out-Null }
    if ($script:IsWin) { Add-UserPath $usePrefix } else { Add-UserPath (Join-Path $usePrefix 'bin') }
  }

  $okInstall = $false
  $prefixesToTry = @($usePrefix)
  if ($usePrefix -ne $userPrefix) { $prefixesToTry += $userPrefix }

  foreach ($pfx in $prefixesToTry) {
    if ($pfx -and $pfx -ne $usePrefix) {
      Write-Log 'warn' 'The first install did not work. Retrying in your user folder...'
      if (-not (Test-Path $pfx)) { New-Item -ItemType Directory -Force -Path $pfx | Out-Null }
      if ($script:IsWin) { Add-UserPath $pfx } else { Add-UserPath (Join-Path $pfx 'bin') }
    }
    for ($tries = 1; $tries -le 2; $tries++) {
      if ($tries -gt 1) { Write-Log 'warn' 'The install took too long or failed. Retrying...' }
      $code = Invoke-NpmCodexInstall $npm $pfx
      if ($code -eq 0) { $okInstall = $true; break }
      if ($code -eq 124) { Write-Log 'error' 'npm install timed out after 6 minutes (no response).' }
      else { Write-Log 'warn' ('npm install exited with code ' + $code + '.') }
    }
    if ($okInstall) { break }
  }

  Refresh-Path
  $v = Test-CodexWorks
  if ($v) { Write-Log 'ok' ('Codex is ready (' + $v + ')'); return $true }
  if ($existing) { Write-Log 'warn' 'The update failed, but the installed Codex still works (' + $existing + ').'; return $true }
  Write-Log 'error' 'Could not install Codex, or codex --version failed. Check your internet and try again.'
  return $false
}

# ---------- HTTP (Refuseless) ----------

function Invoke-Api($method, $url, $key, $bodyJson, $timeoutSec = 60) {
  $req = [System.Net.HttpWebRequest]::Create($url)
  $req.Method = $method
  $req.UserAgent = $script:UA
  $req.Accept = 'application/json'
  $req.Timeout = $timeoutSec * 1000
  $req.ReadWriteTimeout = $timeoutSec * 1000
  if ($key) { $req.Headers.Add('Authorization', 'Bearer ' + $key) }
  try {
    if ($null -ne $bodyJson) {
      $bytes = [Text.Encoding]::UTF8.GetBytes($bodyJson)
      $req.ContentType = 'application/json'
      $req.ContentLength = $bytes.Length
      $s = $req.GetRequestStream(); $s.Write($bytes, 0, $bytes.Length); $s.Close()
    }
    $resp = $req.GetResponse()
  } catch [System.Net.WebException] {
    $resp = $_.Exception.Response
    if (-not $resp) {
      return @{ status = 0; code = [string]$_.Exception.Status; message = $_.Exception.Message; text = ''; json = $null; ctype = '' }
    }
  } catch {
    return @{ status = 0; code = 'Error'; message = $_.Exception.Message; text = ''; json = $null; ctype = '' }
  }
  $status = [int]$resp.StatusCode
  $ctype = [string]$resp.ContentType
  $sr = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)
  $text = $sr.ReadToEnd(); $sr.Close(); $resp.Close()
  $json = $null
  try { $json = $text | ConvertFrom-Json } catch {}
  return @{ status = $status; code = ''; message = ''; text = $text; json = $json; ctype = $ctype }
}

function Get-ApiExplanation($r) {
  if ($r.status -eq 0) {
    $code = [string]$r.code + ' ' + [string]$r.message
    if ($code -match 'Timeout') { return @{ kind = 'net'; msg = 'The server did not respond in time. Check your internet and try again.' } }
    if ($code -match 'NameResolutionFailure|ConnectFailure') { return @{ kind = 'net'; msg = 'Could not reach api.refuseless.com. Check your internet (or try a VPN).' } }
    if ($code -match 'TrustFailure|SecureChannelFailure|SSL|TLS') { return @{ kind = 'net'; msg = 'There is an SSL certificate problem. Security software or a proxy may be intercepting the connection.' } }
    return @{ kind = 'net'; msg = 'Could not connect to the server. Check your internet.' }
  }
  $t = [string]$r.text
  if ($t.Length -gt 4000) { $t = $t.Substring(0, 4000) }
  $apiMsg = ''
  if ($r.json -and $r.json.error) {
    if ($r.json.error -is [string]) { $apiMsg = $r.json.error } elseif ($r.json.error.message) { $apiMsg = [string]$r.json.error.message }
  }
  $isHtml = ($r.ctype -match 'text/html') -or ($t -match '^\s*<')
  if ($isHtml -and ($r.status -eq 403 -or $r.status -eq 503 -or $t -match '(?i)cloudflare|attention required|just a moment')) {
    return @{ kind = 'cf'; msg = 'Cloudflare blocked the connection (this is not a problem with your key). Turn off your VPN or switch networks, then try again.' }
  }
  if ($r.status -eq 401 -or $apiMsg -match '(?i)invalid.*(api)?.?key|unauthori[sz]ed|incorrect api key') { return @{ kind = 'key'; msg = 'The API key is invalid or expired. Copy it again from the Refuseless website.' } }
  if ($r.status -eq 402 -or $apiMsg -match '(?i)insufficient|balance|credit|quota|payment') { $m = 'The key is valid but your balance is empty or too low. Add credit on Refuseless.'; if ($apiMsg) { $m += ' (' + $apiMsg + ')' }; return @{ kind = 'balance'; msg = $m } }
  if ($r.status -eq 403) { $m = 'This key does not have permission.'; if ($apiMsg) { $m += ' (' + $apiMsg + ')' }; return @{ kind = 'key'; msg = $m } }
  if ($r.status -eq 404) { $m = 'The model or URL was not found.'; if ($apiMsg) { $m += ' (' + $apiMsg + ')' }; return @{ kind = 'model'; msg = $m } }
  if ($r.status -eq 429) { $m = 'Too many requests or you hit a limit. Wait a minute and try again.'; if ($apiMsg) { $m += ' (' + $apiMsg + ')' }; return @{ kind = 'rate'; msg = $m } }
  if ($r.status -ge 500) { return @{ kind = 'server'; msg = ('The server has a problem right now (' + $r.status + '). Try again in a little while.') } }
  $m = 'Unexpected response (' + $r.status + ')'
  if ($apiMsg) { $m += ': ' + $apiMsg }
  return @{ kind = 'other'; msg = $m }
}

function Test-ChatModel($m) {
  $id = [string]$m.id
  if (-not $id) { return $false }
  if ($id -match '(?i)embed|whisper|tts|moderation|dall-?e|rerank') { return $false }
  $type = ''
  if ($m.type) { $type = [string]$m.type } elseif ($m.object_type) { $type = [string]$m.object_type }
  if ($type -and $type -match '(?i)embed|image|audio') { return $false }
  return $true
}

# Returns: @{ ok; keyError; fetched; models=@(); ctx=@{}; message }
function Get-RefuselessModels($key) {
  $key = Get-CleanKey $key
  Add-Secret $key
  $res = @{ ok = $false; keyError = $false; fetched = $false; models = @(); ctx = @{}; message = '' }
  if (-not $key -or $key.Length -lt 8 -or $key -match '\s') { $res.keyError = $true; $res.message = 'The API key is empty or looks invalid.'; return $res }
  $r = Invoke-Api 'GET' ($script:BaseUrl + '/models') $key $null 45
  $models = @()
  if ($r.status -eq 200 -and $r.json -and $r.json.data) {
    foreach ($m in @($r.json.data)) {
      if (-not (Test-ChatModel $m)) { continue }
      $id = ([string]$m.id).Trim()
      if (-not $id -or $models -contains $id) { continue }
      $models += $id
      $ctx = $null
      if ($m.context_length) { $ctx = $m.context_length } elseif ($m.context_window) { $ctx = $m.context_window } elseif ($m.max_context_length) { $ctx = $m.max_context_length } elseif ($m.top_provider -and $m.top_provider.context_length) { $ctx = $m.top_provider.context_length }
      if ($ctx) { $res.ctx[$id] = [double]$ctx }
    }
  }
  if ($models.Count -gt 0) {
    $res.ok = $true; $res.fetched = $true
    $res.message = 'Fetched ' + $models.Count + ' model(s) from your account.'
  } else {
    if ($r.status -eq 200) { $e = @{ kind = 'other'; msg = 'The model list came back empty.' } } else { $e = Get-ApiExplanation $r }
    if ($e.kind -eq 'key') { $res.keyError = $true; $res.message = $e.msg; return $res }
    $res.ok = $true
    $res.message = 'Could not fetch the model list (' + $e.msg + '). Using the known list instead.'
    $models = @($script:Known)
  }
  # sort: known in preferred order first, then the rest alphabetically
  $pref = @(); $rest = @()
  foreach ($k in $script:Known) { if ($models -contains $k) { $pref += $k } }
  foreach ($m in $models) { if ($script:Known -notcontains $m) { $rest += $m } }
  $rest = @($rest | Sort-Object)
  $res.models = @($pref + $rest)
  return $res
}

function Test-Responses($key, $model) {
  $body = @{ model = $model; input = 'Reply with just: OK'; reasoning = @{ effort = 'low' }; stream = $false; store = $false; max_output_tokens = 512 } | ConvertTo-Json -Compress
  $r = Invoke-Api 'POST' ($script:BaseUrl + '/responses') $key $body 120
  if ($r.status -ge 200 -and $r.status -lt 300) { return @{ ok = $true; kind = ''; msg = '' } }
  $e = Get-ApiExplanation $r
  return @{ ok = $false; kind = $e.kind; msg = $e.msg }
}

# ---------- config writing ----------

function Get-ProfileName($slug) {
  $p = $slug -replace '[^A-Za-z0-9_-]+', '_'
  $p = $p -replace '^_+|_+$', ''
  if (-not $p) { $p = 'model' }
  return $p
}

function New-ModelEntry($slug, $priority, $ctx) {
  $cw = 131072
  if ($ctx -and [double]$ctx -gt 0) { $cw = [long][math]::Floor([double]$ctx) } elseif ($script:Known -contains $slug) { $cw = 1048576 }
  return [ordered]@{
    slug = $slug
    display_name = $slug
    description = 'Refuseless (moha)'
    priority = $priority
    visibility = 'list'
    context_window = $cw
    max_context_window = $cw
    input_modalities = @('text')
    default_reasoning_level = 'low'
    supported_reasoning_levels = @(
      [ordered]@{ effort = 'low'; description = 'Light reasoning (faster)' },
      [ordered]@{ effort = 'high'; description = 'Deeper reasoning' },
      [ordered]@{ effort = 'max'; description = 'Maximum reasoning' }
    )
    default_reasoning_summary = 'none'
    base_instructions = ''
    shell_type = 'shell_command'
    apply_patch_tool_type = 'freeform'
    effective_context_window_percent = 95
    experimental_supported_tools = @()
    support_verbosity = $false
    supported_in_api = $true
    supports_parallel_tool_calls = $false
    supports_reasoning_summaries = $true
    truncation_policy = [ordered]@{ limit = 10000; mode = 'bytes' }
  }
}

# Write key file, catalog, config.toml and per-model profiles. $models: ordered list; $chosen: default model.
function Write-CodexConfig($key, $models, $chosen, $ctxBySlug) {
  $home_ = Get-CodexDir
  if (-not (Test-Path $home_)) { New-Item -ItemType Directory -Force -Path $home_ | Out-Null }

  $keyFile = Join-Path $home_ 'moha.key'
  Write-Utf8NoBom $keyFile $key
  if (-not $script:IsWin) { try { & chmod 600 $keyFile 2>$null } catch {} }

  $entries = @()
  $i = 0
  foreach ($s in $models) {
    $i++
    $ctx = $null
    if ($ctxBySlug -and $ctxBySlug.ContainsKey($s)) { $ctx = $ctxBySlug[$s] }
    $entries += ,(New-ModelEntry $s $i $ctx)
  }
  $catalogFile = Join-Path $home_ 'moha_models.json'
  $json = [ordered]@{ models = $entries } | ConvertTo-Json -Depth 8
  Write-Utf8NoBom $catalogFile ($json + "`n")

  if ($script:IsWin) {
    $authCmd = $env:ComSpec
    if (-not $authCmd) { $authCmd = 'C:\Windows\System32\cmd.exe' }
    $authArgs = @('/d', '/c', 'type', 'moha.key')
  } else {
    $authCmd = '/bin/cat'
    $authArgs = @('moha.key')
  }
  $argsToml = (@($authArgs | ForEach-Object { ConvertTo-TomlString $_ }) -join ', ')
  $lines = @(
    ('# Written by agentsii Codex Setup ' + $script:AppVersion + ' -- Codex on Refuseless (provider moha)'),
    '# The API key is not in this file. It is stored in moha.key and read by the auth command below.',
    '# Switch models:  /model inside the Codex app,  or  codex -m <model-name>,  or  codex -p <profile>.',
    '',
    ('model_provider = ' + (ConvertTo-TomlString $script:ProviderId)),
    ('model = ' + (ConvertTo-TomlString $chosen)),
    'model_reasoning_effort = "low"',
    ('model_catalog_json = ' + (ConvertTo-TomlString $catalogFile)),
    '',
    ('[model_providers.' + $script:ProviderId + ']'),
    'name = "moha"',
    ('base_url = ' + (ConvertTo-TomlString $script:BaseUrl)),
    'wire_api = "responses"',
    'requires_openai_auth = false',
    '',
    ('[model_providers.' + $script:ProviderId + '.auth]'),
    ('command = ' + (ConvertTo-TomlString $authCmd)),
    ('args = [' + $argsToml + ']'),
    ('cwd = ' + (ConvertTo-TomlString $home_)),
    ''
  )
  $cfgFile = Join-Path $home_ 'config.toml'
  Write-Utf8NoBom $cfgFile ($lines -join "`n")

  foreach ($f in @(Get-ChildItem -Path $home_ -Filter '*.config.toml' -File -ErrorAction SilentlyContinue)) {
    try {
      $first = Get-Content $f.FullName -TotalCount 1 -ErrorAction SilentlyContinue
      if ($first -like '# moha-profile*') { Remove-Item -Force $f.FullName }
    } catch {}
  }
  $profiles = @()
  foreach ($s in $models) {
    $p = Get-ProfileName $s
    if ($profiles | Where-Object { $_.p -eq $p }) { continue }
    Write-Utf8NoBom (Join-Path $home_ ($p + '.config.toml')) ("# moha-profile (codex-refuseless-setup)`nmodel_provider = `"moha`"`nmodel = " + (ConvertTo-TomlString $s) + "`nmodel_reasoning_effort = `"low`"`n")
    $profiles += ,([pscustomobject]@{ p = $p; s = $s })
  }
  $result = [ordered]@{ version = $script:AppVersion; default_model = $chosen; models = $profiles }
  Write-Utf8NoBom (Join-Path $home_ 'moha-setup-result.json') ($result | ConvertTo-Json -Depth 5)
  return @{ config = $cfgFile; key = $keyFile; catalog = $catalogFile; profiles = $profiles }
}

# ---------- real Codex test ----------

function Invoke-CodexSelfTest {
  $codex = Get-CodexCmd
  if (-not $codex) { return @{ ok = $false; msg = 'Codex was not found.'; lines = @() } }
  $td = Join-Path (Get-TempDir) ('agentsii-test-' + [guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Path $td | Out-Null
  $code = Invoke-LoggedProcess $codex @('exec', '--skip-git-repo-check', '--ephemeral', '-s', 'read-only', 'Reply with exactly: OK') 150 $td $true
  Remove-Item -Recurse -Force $td -ErrorAction SilentlyContinue
  if ($code -eq 0) { return @{ ok = $true; msg = 'Codex is working on Refuseless.' } }
  if ($code -eq 124) { return @{ ok = $false; msg = 'Codex took too long and did not reply.' } }
  return @{ ok = $false; msg = ('Codex could not reply (exit code ' + $code + '). See the log above.') }
}

# ---------- full setup ----------
# Returns @{ ok; tested; message; default; models=@() }
function Invoke-Setup($key, $chosen, $models, $ctxBySlug) {
  $key = Get-CleanKey $key
  Add-Secret $key
  $result = @{ ok = $false; tested = $false; message = ''; default = ''; models = @() }

  Send-Progress 'node' 'running' ''
  if (-not (Ensure-Node)) { Send-Progress 'node' 'error' ''; $result.message = 'Node.js could not be installed.'; return $result }
  Send-Progress 'node' 'done' (Get-NodeVer)

  Send-Progress 'codex' 'running' ''
  if (-not (Ensure-Codex)) { Send-Progress 'codex' 'error' ''; $result.message = 'Codex could not be installed.'; return $result }
  Send-Progress 'codex' 'done' (Test-CodexWorks)

  Send-Progress 'config' 'running' ''
  if (-not $models -or @($models).Count -eq 0) {
    $m = Get-RefuselessModels $key
    $models = $m.models; $ctxBySlug = $m.ctx
  }
  $models = @($models)
  if ($models.Count -eq 0) { $models = @($script:Known) }
  if (-not $chosen -or ($models -notcontains $chosen)) { $chosen = $models[0] }
  # put chosen first in the catalog so it is at the top of the model list
  $ordered = @($chosen) + @($models | Where-Object { $_ -ne $chosen })
  $w = Write-CodexConfig $key $ordered $chosen $ctxBySlug
  Write-Log 'ok' ('Wrote settings to: ' + $w.config)
  Write-Log 'ok' ('Saved the API key securely to: ' + $w.key)
  Write-Log 'ok' ('Added ' + $ordered.Count + ' model(s) to Codex. Default: ' + $chosen)
  Send-Progress 'config' 'done' $chosen

  Send-Progress 'test' 'running' ''
  Write-Log 'info' ('Testing ' + $chosen + ' (Responses API)...')
  $t = Test-Responses $key $chosen
  if ($t.ok) { Write-Log 'ok' ('Refuseless replied on ' + $chosen) } else { Write-Log 'warn' ('Test call failed: ' + $t.msg) }
  Write-Log 'info' 'Testing Codex itself...'
  $c = Invoke-CodexSelfTest
  if ($c.ok) { Write-Log 'ok' $c.msg } else { Write-Log 'warn' $c.msg }

  $result.ok = $true
  $result.default = $chosen
  $result.models = $ordered
  if ($t.ok -and $c.ok) { $result.tested = $true; Send-Progress 'test' 'done' '' }
  else {
    Send-Progress 'test' 'warn' ''
    if (-not $t.ok) { $result.message = $t.msg } else { $result.message = $c.msg }
  }
  return $result
}

# ---------- cleanup ----------

function Invoke-Cleanup {
  $removed = New-Object System.Collections.ArrayList
  function Gone($m) { [void]$removed.Add($m); Write-Log 'ok' $m }

  $dirs = @(Join-Path $HOME '.codex')
  if ($env:CODEX_HOME) {
    $ch = $env:CODEX_HOME.TrimEnd('\', '/')
    if ($ch -and ($ch -ne $dirs[0]) -and ($ch -ne $HOME.TrimEnd('\', '/')) -and ($ch.Length -gt 3)) { $dirs += $ch }
  }
  $savedKeys = @()
  foreach ($d in $dirs) {
    $kf = Join-Path $d 'moha.key'
    if (Test-Path $kf) { $k = (Get-Content $kf -Raw -ErrorAction SilentlyContinue); if ($k) { $savedKeys += $k.Trim(); Add-Secret $k.Trim() } }
  }

  Send-Progress 'close' 'running' ''
  Write-Log 'info' 'Closing Codex if it is running...'
  $killed = $false
  $procs = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(codex|codex-cli|codex-.*-windows.*)$' -and $_.Id -ne $PID })
  foreach ($p in $procs) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; $killed = $true } catch {} }
  if ($script:IsWin) {
    try {
      Get-CimInstance Win32_Process -Filter "Name='node.exe'" -ErrorAction Stop | Where-Object { $_.CommandLine -match '@openai[\\/]codex' } |
        ForEach-Object { try { Stop-Process -Id $_.ProcessId -Force -ErrorAction Stop; $killed = $true } catch {} }
    } catch {}
  } else {
    & pkill -f '@openai/codex' 2>$null
    if ($LASTEXITCODE -eq 0) { $killed = $true }
  }
  if ($killed) { Start-Sleep -Seconds 1; Gone 'Stopped running Codex processes' } else { Write-Log 'ok' 'Codex is not running' }
  Send-Progress 'close' 'done' ''

  Send-Progress 'uninstall' 'running' ''
  Write-Log 'info' 'Uninstalling Codex CLI...'
  $found = $false
  $npm = Get-NpmCmd
  if ($npm) {
    if ((Invoke-LoggedProcess $npm @('ls', '-g', '--depth=0', '@openai/codex') 120 $null $false) -eq 0) {
      if ((Invoke-LoggedProcess $npm @('uninstall', '-g', '@openai/codex', '--loglevel=error') 300 $null $false) -eq 0) { Gone 'Removed Codex from npm'; $found = $true }
    }
  }
  if ($script:IsWin) {
    $npmDir = Join-Path $env:APPDATA 'npm'
    foreach ($f in @('codex', 'codex.cmd', 'codex.ps1')) {
      $fp = Join-Path $npmDir $f
      if (Test-Path $fp) { Remove-Item -Force $fp -ErrorAction SilentlyContinue; if (-not (Test-Path $fp)) { Gone ('Removed ' + $fp); $found = $true } }
    }
    $mod = Join-Path $npmDir 'node_modules\@openai\codex'
    if (Test-Path $mod) { Remove-Item -Recurse -Force $mod -ErrorAction SilentlyContinue; Gone ('Removed ' + $mod); $found = $true }
    if (Get-Command winget -ErrorAction SilentlyContinue) {
      if ((Invoke-LoggedProcess 'winget' @('list', '--id', 'OpenAI.Codex', '-e', '--accept-source-agreements', '--disable-interactivity') 120 $null $false) -eq 0) {
        if ((Invoke-LoggedProcess 'winget' @('uninstall', '--id', 'OpenAI.Codex', '-e', '--silent', '--accept-source-agreements', '--disable-interactivity') 300 $null $false) -eq 0) { Gone 'Removed Codex from winget'; $found = $true } else { Write-Log 'warn' 'Could not uninstall Codex from winget' }
      }
    }
  } else {
    foreach ($pfx in @((Join-Path $HOME '.npm-global'), '/usr/local', '/opt/homebrew')) {
      if (Test-Path (Join-Path $pfx 'lib/node_modules/@openai/codex')) {
        if ($npm) { & $npm uninstall -g --prefix $pfx '@openai/codex' --loglevel=error *> $null; Gone ('Removed Codex from ' + $pfx); $found = $true }
      }
    }
    if (Get-Command brew -ErrorAction SilentlyContinue) {
      & brew list --formula codex *> $null
      if ($LASTEXITCODE -eq 0) { & brew uninstall --formula codex *> $null; Gone 'Removed Codex from Homebrew'; $found = $true }
    }
  }
  if (-not $found) { Write-Log 'ok' 'Codex CLI was not installed' }
  Send-Progress 'uninstall' 'done' ''

  Send-Progress 'files' 'running' ''
  Write-Log 'info' 'Deleting settings and files...'
  foreach ($d in $dirs) {
    if (Test-Path $d) {
      Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue
      if (Test-Path $d) { Start-Sleep -Seconds 2; Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue }
      if (Test-Path $d) { Write-Log 'warn' ('Could not fully delete ' + $d + ' (is a file open? Close the Codex app and try again)') } else { Gone ('Deleted ' + $d) }
    } else { Write-Log 'ok' ($d + ' does not exist') }
  }
  Send-Progress 'files' 'done' ''

  Send-Progress 'cache' 'running' ''
  Write-Log 'info' 'Cleaning the npm cache...'
  if ($npm) {
    if ((Invoke-LoggedProcess $npm @('cache', 'clean', '--force') 180 $null $false) -eq 0) { Gone 'Cleaned the npm cache' }
    if ($script:IsWin) { $npx = Join-Path $env:LOCALAPPDATA 'npm-cache\_npx' } else { $npx = Join-Path $HOME '.npm/_npx' }
    if (Test-Path $npx) { Remove-Item -Recurse -Force $npx -ErrorAction SilentlyContinue }
  } else { Write-Log 'ok' 'npm is not installed' }
  Send-Progress 'cache' 'done' ''

  Send-Progress 'env' 'running' ''
  Write-Log 'info' 'Removing keys from environment variables...'
  $scopes = @('Process')
  if ($script:IsWin) { $scopes = @('User', 'Machine', 'Process') }
  foreach ($sc in $scopes) {
    $moha = [Environment]::GetEnvironmentVariable('MOHA_API_KEY', $sc)
    if ($moha) { $savedKeys += $moha.Trim() }
    Remove-EnvVar 'MOHA_API_KEY' $sc $removed
    $base = [Environment]::GetEnvironmentVariable('OPENAI_BASE_URL', $sc)
    $apiBase = [Environment]::GetEnvironmentVariable('OPENAI_API_BASE', $sc)
    $okey = [Environment]::GetEnvironmentVariable('OPENAI_API_KEY', $sc)
    $isRef = ($base -match 'refuseless') -or ($apiBase -match 'refuseless')
    if ($base -match 'refuseless') { Remove-EnvVar 'OPENAI_BASE_URL' $sc $removed }
    if ($apiBase -match 'refuseless') { Remove-EnvVar 'OPENAI_API_BASE' $sc $removed }
    if ($okey -and ($isRef -or ($savedKeys -contains $okey.Trim()))) { Remove-EnvVar 'OPENAI_API_KEY' $sc $removed }
  }
  if (-not $script:IsWin) {
    $profiles = @("$HOME/.zshrc", "$HOME/.zprofile", "$HOME/.zshenv", "$HOME/.bashrc", "$HOME/.bash_profile", "$HOME/.profile", "$HOME/.config/fish/config.fish")
    foreach ($f in $profiles) {
      if (-not (Test-Path $f)) { continue }
      $rmok = 0
      if (Select-String -Path $f -Pattern '^[[:space:]]*(export[[:space:]]+|set[[:space:]]+-gx[[:space:]]+)?OPENAI_BASE_URL[=[:space:]].*refuseless' -Quiet) { $rmok = 1 }
      $kept = @()
      $changed = $false
      foreach ($line in @(Get-Content $f)) {
        $low = $line.ToLower()
        if ($line -match '^[ \t]*(export[ \t]+|set[ \t]+-gx[ \t]+)?MOHA_API_KEY[= \t]') { $changed = $true; continue }
        if ($line -match '^[ \t]*(export[ \t]+|set[ \t]+-gx[ \t]+)?OPENAI_(BASE_URL|API_BASE|API_KEY)[= \t]' -and ($low.Contains('refuseless') -or ($rmok -eq 1 -and $line -match 'OPENAI_API_KEY'))) { $changed = $true; continue }
        $kept += $line
      }
      if ($changed) { [IO.File]::WriteAllText($f, (($kept -join "`n") + "`n")); Gone ('Removed keys from ' + $f) }
    }
  }
  Write-Log 'ok' 'Finished environment variables'
  Send-Progress 'env' 'done' ''

  if ($removed.Count -eq 0) { Write-Log 'info' 'There was nothing to remove. This computer is already clean.' }
  Write-Log 'ok' 'Cleanup finished. Node.js is still installed.'
  return @{ ok = $true; removed = @($removed) }
}

function Remove-EnvVar($name, $scope, $removedList) {
  try {
    if ($null -ne [Environment]::GetEnvironmentVariable($name, $scope)) {
      [Environment]::SetEnvironmentVariable($name, $null, $scope)
      if ($scope -ne 'Process') { $m = 'Removed ' + $name + ' (' + $scope + ')'; [void]$removedList.Add($m); Write-Log 'ok' $m }
    }
  } catch { Write-Log 'warn' ('Could not remove ' + $name + ' from ' + $scope + ' (admin rights may be needed)') }
}
# agentsii Codex Setup 2.0.0 -- entry point (GUI, or headless for tests)
$ErrorActionPreference = 'Continue'
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch {}

$script:CliArgs = @($args)
# A compiled .exe (ps2exe) may not fill $args; fall back to the raw command line.
if ($script:CliArgs.Count -eq 0) {
  try {
    $raw = @([Environment]::GetCommandLineArgs())
    if ($raw.Count -gt 1) { $script:CliArgs = @($raw[1..($raw.Count - 1)]) }
  } catch {}
}

function Get-SelfCommand {
  $exe = [System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
  $leaf = [IO.Path]::GetFileName($exe).ToLower()
  if ($leaf -eq 'powershell.exe' -or $leaf -eq 'pwsh.exe' -or $leaf -eq 'pwsh') {
    return @{ file = $exe; prefix = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath) }
  }
  return @{ file = $exe; prefix = @() }
}

function ConvertTo-WinArg($a) {
  if ($a -match '[\s"]') { return '"' + ($a -replace '"', '\"') + '"' }
  return $a
}

# Start this app again in worker mode. Returns the Process. Key goes only into the child's environment.
function Start-Worker($mode, $key, $model, $modelsFile, $eventsFile) {
  $self = Get-SelfCommand
  $all = @($self.prefix) + @('--worker', $mode, '--events', $eventsFile)
  if ($modelsFile) { $all += @('--models', $modelsFile) }
  $psi = New-Object System.Diagnostics.ProcessStartInfo
  $psi.FileName = $self.file
  $psi.Arguments = (@($all | ForEach-Object { ConvertTo-WinArg $_ }) -join ' ')
  $psi.UseShellExecute = $false
  $psi.CreateNoWindow = $true
  $psi.EnvironmentVariables['MOHA_SETUP_KEY'] = [string]$key
  # second channel for worker mode, in case a compiled exe does not pass arguments
  $psi.EnvironmentVariables['AGENTSII_WORKER'] = [string]$mode
  $psi.EnvironmentVariables['AGENTSII_EVENTS'] = [string]$eventsFile
  if ($modelsFile) { $psi.EnvironmentVariables['AGENTSII_MODELS_FILE'] = [string]$modelsFile }
  if ($model) { $psi.EnvironmentVariables['AGENTSII_MODEL'] = [string]$model }
  return [System.Diagnostics.Process]::Start($psi)
}

function Get-ArgValue($name) {
  for ($i = 0; $i -lt $script:CliArgs.Count; $i++) {
    if ($script:CliArgs[$i] -eq $name -and $i + 1 -lt $script:CliArgs.Count) { return $script:CliArgs[$i + 1] }
  }
  return $null
}

function Add-Event($file, $obj) {
  if (-not $file) { return }
  $line = ($obj | ConvertTo-Json -Compress -Depth 8)
  for ($i = 0; $i -lt 20; $i++) {
    try { [IO.File]::AppendAllText($file, $line + "`n", (New-Object Text.UTF8Encoding($false))); return } catch { Start-Sleep -Milliseconds 50 }
  }
}

trap { Write-Trace ('UNHANDLED: ' + $_.Exception.GetType().FullName + ': ' + $_.Exception.Message + ' at line ' + $_.InvocationInfo.ScriptLineNumber); break }

# ---------------- worker ----------------
Write-Trace ('cliargs=[' + ($script:CliArgs -join ' ') + ']')
if (($script:CliArgs -contains '--worker') -or $env:AGENTSII_WORKER) {
  Write-Trace 'entering worker mode'
  $mode = Get-ArgValue '--worker'
  $events = Get-ArgValue '--events'
  $modelsFile = Get-ArgValue '--models'
  if (-not $mode) { $mode = $env:AGENTSII_WORKER }
  if (-not $events) { $events = $env:AGENTSII_EVENTS }
  if (-not $modelsFile) { $modelsFile = $env:AGENTSII_MODELS_FILE }
  foreach ($v in 'AGENTSII_WORKER', 'AGENTSII_EVENTS', 'AGENTSII_MODELS_FILE') { Remove-Item ('Env:\' + $v) -ErrorAction SilentlyContinue }
  $key = $env:MOHA_SETUP_KEY
  Add-Event $events @{ t = 'log'; level = 'dim'; msg = ('worker started: ' + $mode) }
  Remove-Item Env:\MOHA_SETUP_KEY -ErrorAction SilentlyContinue
  $script:LogCb = { param($l, $m) Add-Event $events @{ t = 'log'; level = $l; msg = $m } }.GetNewClosure()
  $script:ProgressCb = { param($id, $st, $d) Add-Event $events @{ t = 'step'; id = $id; state = $st; detail = $d } }.GetNewClosure()
  try {
    if ($mode -eq 'fetch') {
      $r = Get-RefuselessModels $key
      Add-Event $events @{ t = 'result'; kind = 'fetch'; ok = $r.ok; keyError = $r.keyError; fetched = $r.fetched; models = @($r.models); ctx = $r.ctx; message = (Protect-Text $r.message) }
      exit 0
    }
    if ($mode -eq 'setup') {
      $model = $env:AGENTSII_MODEL
      $models = @(); $ctx = @{}
      if ($modelsFile -and (Test-Path $modelsFile)) {
        $mj = Get-Content $modelsFile -Raw | ConvertFrom-Json
        $models = @($mj.models)
        if ($mj.ctx) { foreach ($pr in $mj.ctx.PSObject.Properties) { $ctx[$pr.Name] = $pr.Value } }
      }
      $s = Invoke-Setup $key $model $models $ctx
      Add-Event $events @{ t = 'result'; kind = 'setup'; ok = $s.ok; tested = $s.tested; default = $s.default; models = @($s.models); message = (Protect-Text $s.message) }
      exit 0
    }
    if ($mode -eq 'cleanup') {
      $c = Invoke-Cleanup
      Add-Event $events @{ t = 'result'; kind = 'cleanup'; ok = $c.ok; removed = @($c.removed) }
      exit 0
    }
    Add-Event $events @{ t = 'result'; kind = $mode; ok = $false; message = 'Unknown worker mode.' }
    exit 1
  } catch {
    Add-Event $events @{ t = 'result'; kind = $mode; ok = $false; message = (Protect-Text ('Unexpected error: ' + $_.Exception.Message)) }
    exit 1
  }
}

# ---------------- GUI ----------------
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml, System.Drawing

$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="agentsii Codex Setup" Width="500" Height="760"
        WindowStartupLocation="CenterScreen" ResizeMode="CanMinimize"
        Background="#F5F5F7" FontFamily="Segoe UI Variable Text, Segoe UI" FontSize="14"
        TextOptions.TextFormattingMode="Ideal" UseLayoutRounding="True" SnapsToDevicePixels="True">
  <Window.Resources>
    <SolidColorBrush x:Key="Ink" Color="#1D1D1F"/>
    <SolidColorBrush x:Key="Sub" Color="#6E6E73"/>
    <SolidColorBrush x:Key="Line" Color="#E5E5EA"/>
    <SolidColorBrush x:Key="Blue" Color="#0071E3"/>

    <Style x:Key="PrimaryBtn" TargetType="Button">
      <Setter Property="Foreground" Value="White"/>
      <Setter Property="Background" Value="#1D1D1F"/>
      <Setter Property="FontSize" Value="16"/>
      <Setter Property="FontWeight" Value="SemiBold"/>
      <Setter Property="Height" Value="52"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bd" Background="{TemplateBinding Background}" CornerRadius="14" Padding="18,0">
              <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="Background" Value="#3A3A3C"/></Trigger>
              <Trigger Property="IsPressed" Value="True"><Setter TargetName="bd" Property="Background" Value="#000000"/></Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter TargetName="bd" Property="Opacity" Value="0.35"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="BlueBtn" TargetType="Button" BasedOn="{StaticResource PrimaryBtn}">
      <Setter Property="Background" Value="#0071E3"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bd" Background="{TemplateBinding Background}" CornerRadius="14">
              <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="Background" Value="#0077ED"/></Trigger>
              <Trigger Property="IsPressed" Value="True"><Setter TargetName="bd" Property="Background" Value="#0062C4"/></Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter TargetName="bd" Property="Opacity" Value="0.35"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="GhostBtn" TargetType="Button">
      <Setter Property="Foreground" Value="#1D1D1F"/>
      <Setter Property="FontSize" Value="15"/>
      <Setter Property="FontWeight" Value="Medium"/>
      <Setter Property="Height" Value="48"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bd" Background="#E9E9EE" CornerRadius="14">
              <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="Background" Value="#DEDEE4"/></Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter TargetName="bd" Property="Opacity" Value="0.4"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="LinkBtn" TargetType="Button">
      <Setter Property="Foreground" Value="#6E6E73"/>
      <Setter Property="FontSize" Value="13.5"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border Background="Transparent" Padding="6,4">
              <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter Property="Foreground" Value="#1D1D1F"/></Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter Property="Foreground" Value="#C7C7CC"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="DangerBtn" TargetType="Button" BasedOn="{StaticResource PrimaryBtn}">
      <Setter Property="Background" Value="#FF3B30"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bd" Background="{TemplateBinding Background}" CornerRadius="14">
              <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="Background" Value="#FF5147"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="ModelItem" TargetType="ListBoxItem">
      <Setter Property="Padding" Value="0"/>
      <Setter Property="Margin" Value="0,0,0,8"/>
      <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="ListBoxItem">
            <Border x:Name="bd" Background="White" BorderBrush="#E5E5EA" BorderThickness="1.5" CornerRadius="14" Padding="16,13">
              <Grid>
                <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                <ContentPresenter VerticalAlignment="Center"/>
                <Grid x:Name="radio" Grid.Column="1" Width="24" Height="24" VerticalAlignment="Center">
                  <Ellipse x:Name="ring" Stroke="#D1D1D6" StrokeThickness="1.8" Fill="Transparent"/>
                  <Ellipse x:Name="dot" Width="24" Height="24" Fill="#0071E3" Visibility="Collapsed"/>
                  <Path x:Name="tick" Data="M7,12.5 L10.5,16 L17,8.5" Stroke="White" StrokeThickness="2.2" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Visibility="Collapsed"/>
                </Grid>
              </Grid>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="Background" Value="#FAFAFC"/></Trigger>
              <Trigger Property="IsSelected" Value="True">
                <Setter TargetName="bd" Property="BorderBrush" Value="#0071E3"/>
                <Setter TargetName="bd" Property="Background" Value="#F3F8FF"/>
                <Setter TargetName="dot" Property="Visibility" Value="Visible"/>
                <Setter TargetName="tick" Property="Visibility" Value="Visible"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style TargetType="ListBox">
      <Setter Property="Background" Value="Transparent"/>
      <Setter Property="BorderThickness" Value="0"/>
      <Setter Property="ScrollViewer.HorizontalScrollBarVisibility" Value="Disabled"/>
    </Style>
  </Window.Resources>

  <Grid>
    <Grid.RowDefinitions>
      <RowDefinition Height="Auto"/>
      <RowDefinition Height="*"/>
      <RowDefinition Height="Auto"/>
    </Grid.RowDefinitions>

    <!-- Header -->
    <Grid Grid.Row="0" Margin="32,26,32,0">
      <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
        <Border Width="30" Height="30" CornerRadius="8" Background="#1D1D1F">
          <TextBlock Text="a" Foreground="White" FontSize="21" FontWeight="SemiBold" HorizontalAlignment="Center" VerticalAlignment="Center" Margin="0,-4,0,0"/>
        </Border>
        <TextBlock Text="agentsii" FontSize="19" FontWeight="SemiBold" Foreground="#1D1D1F" VerticalAlignment="Center" Margin="9,0,0,0"/>
      </StackPanel>
    </Grid>

    <!-- Pages -->
    <Grid Grid.Row="1" Margin="32,18,32,0">

      <!-- PAGE: key -->
      <Grid x:Name="PageKey">
        <StackPanel VerticalAlignment="Top">
          <TextBlock Text="Codex Setup" FontSize="34" FontWeight="Bold" Foreground="#1D1D1F" HorizontalAlignment="Center" Margin="0,26,0,0"/>
          <TextBlock Text="Connect the Codex app to Refuseless. Paste your API key and we do the rest." FontSize="15.5" Foreground="#6E6E73" TextAlignment="Center" TextWrapping="Wrap" Margin="24,8,24,0" LineHeight="22"/>

          <TextBlock Text="API KEY" FontSize="12" FontWeight="SemiBold" Foreground="#8E8E93" Margin="6,40,0,8"/>
          <Border x:Name="KeyBox" Background="White" BorderBrush="#E5E5EA" BorderThickness="1.5" CornerRadius="14" Height="56">
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
              <PasswordBox x:Name="KeyPwd" Grid.Column="0" BorderThickness="0" Background="Transparent" FontSize="16" VerticalContentAlignment="Center" Padding="16,0,8,0" PasswordChar="&#x2022;"/>
              <TextBox x:Name="KeyTxt" Grid.Column="0" BorderThickness="0" Background="Transparent" FontSize="16" VerticalContentAlignment="Center" Padding="16,0,8,0" Visibility="Collapsed"/>
              <Button x:Name="BtnShow" Grid.Column="1" Content="Show" Style="{StaticResource LinkBtn}" Foreground="#0071E3" Margin="0,0,10,0" VerticalAlignment="Center"/>
            </Grid>
          </Border>
          <TextBlock x:Name="KeyError" Text="" Foreground="#FF3B30" FontSize="13.5" TextWrapping="Wrap" Margin="6,10,6,0" Visibility="Collapsed"/>
          <TextBlock Text="Your key is hidden and is never shown or saved in the log." Foreground="#8E8E93" FontSize="12.5" Margin="6,10,0,0"/>

          <Button x:Name="BtnContinue" Content="Continue" Style="{StaticResource BlueBtn}" Margin="0,34,0,0"/>

          <StackPanel Orientation="Horizontal" HorizontalAlignment="Center" Margin="0,22,0,0">
            <Ellipse Width="6" Height="6" Fill="#C7C7CC" Margin="0,0,10,0"/>
            <Ellipse Width="6" Height="6" Fill="#E5E5EA" Margin="0,0,10,0"/>
            <Ellipse Width="6" Height="6" Fill="#E5E5EA"/>
          </StackPanel>
        </StackPanel>
      </Grid>

      <!-- PAGE: models -->
      <Grid x:Name="PageModels" Visibility="Collapsed">
        <Grid.RowDefinitions>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="*"/>
          <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>
        <StackPanel Grid.Row="0">
          <TextBlock Text="Choose your model" FontSize="30" FontWeight="Bold" Foreground="#1D1D1F" HorizontalAlignment="Center" Margin="0,10,0,0"/>
          <TextBlock x:Name="ModelsSub" Text="This becomes the default. All models stay available in the Codex app." FontSize="15" Foreground="#6E6E73" TextAlignment="Center" TextWrapping="Wrap" Margin="20,8,20,0"/>
          <TextBlock x:Name="ModelsWarn" Text="" FontSize="13" Foreground="#B25000" TextAlignment="Center" TextWrapping="Wrap" Margin="10,8,10,0" Visibility="Collapsed"/>
        </StackPanel>
        <Grid Grid.Row="1" Margin="4,18,4,6">
          <TextBlock Text="MODELS" FontSize="12" FontWeight="SemiBold" Foreground="#8E8E93"/>
          <TextBlock x:Name="ModelsCount" Text="" FontSize="12" FontWeight="SemiBold" Foreground="#8E8E93" HorizontalAlignment="Right"/>
        </Grid>
        <ListBox x:Name="ModelList" Grid.Row="2" ItemContainerStyle="{StaticResource ModelItem}">
          <ListBox.ItemTemplate>
            <DataTemplate>
              <StackPanel>
                <TextBlock Text="{Binding Name}" FontSize="15.5" FontWeight="SemiBold" Foreground="#1D1D1F"/>
                <TextBlock Text="{Binding Note}" FontSize="12.5" Foreground="#8E8E93" Margin="0,2,0,0"/>
              </StackPanel>
            </DataTemplate>
          </ListBox.ItemTemplate>
        </ListBox>
        <StackPanel Grid.Row="3" Margin="0,10,0,0">
          <Button x:Name="BtnSetup" Content="Set up Codex" Style="{StaticResource BlueBtn}"/>
          <Button x:Name="BtnBackModels" Content="Back" Style="{StaticResource LinkBtn}" HorizontalAlignment="Center" Margin="0,8,0,0"/>
        </StackPanel>
      </Grid>

      <!-- PAGE: progress -->
      <Grid x:Name="PageProgress" Visibility="Collapsed">
        <Grid.RowDefinitions>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="*"/>
        </Grid.RowDefinitions>
        <StackPanel Grid.Row="0">
          <TextBlock x:Name="ProgTitle" Text="Setting up Codex" FontSize="30" FontWeight="Bold" Foreground="#1D1D1F" HorizontalAlignment="Center" Margin="0,10,0,0"/>
          <TextBlock x:Name="ProgSub" Text="Please keep this window open." FontSize="15" Foreground="#6E6E73" TextAlignment="Center" Margin="0,8,0,0"/>
        </StackPanel>
        <Border Grid.Row="1" Background="White" CornerRadius="18" Margin="0,22,0,0" Padding="20,8" BorderBrush="#ECECF0" BorderThickness="1">
          <StackPanel x:Name="StepsPanel"/>
        </Border>
        <Border Grid.Row="2" Background="#1D1D1F" CornerRadius="16" Margin="0,14,0,0" Padding="14,10">
          <Grid>
            <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
            <TextBlock Text="ACTIVITY" Foreground="#8E8E93" FontSize="11" FontWeight="SemiBold" Margin="2,0,0,6"/>
            <ScrollViewer x:Name="LogScroll" Grid.Row="1" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled">
              <TextBlock x:Name="LogText" Foreground="#E5E5EA" FontFamily="Cascadia Mono, Consolas" FontSize="12" TextWrapping="Wrap" LineHeight="17"/>
            </ScrollViewer>
          </Grid>
        </Border>
      </Grid>

      <!-- PAGE: done -->
      <Grid x:Name="PageDone" Visibility="Collapsed">
        <StackPanel VerticalAlignment="Top">
          <Grid Width="92" Height="92" HorizontalAlignment="Center" Margin="0,22,0,0">
            <Ellipse x:Name="DoneCircle" Fill="#34C759"/>
            <Path x:Name="DoneTick" Data="M28,47 L41,60 L65,34" Stroke="White" StrokeThickness="6" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
            <TextBlock x:Name="DoneBang" Text="!" Foreground="White" FontSize="50" FontWeight="Bold" HorizontalAlignment="Center" VerticalAlignment="Center" Margin="0,-6,0,0" Visibility="Collapsed"/>
          </Grid>
          <TextBlock x:Name="DoneTitle" Text="You're all set" FontSize="32" FontWeight="Bold" Foreground="#1D1D1F" HorizontalAlignment="Center" Margin="0,22,0,0"/>
          <TextBlock x:Name="DoneSub" Text="Close the Codex app and open it again." FontSize="16" Foreground="#6E6E73" TextAlignment="Center" TextWrapping="Wrap" Margin="20,8,20,0" LineHeight="23"/>

          <Border x:Name="DoneCard" Background="White" CornerRadius="18" Margin="0,26,0,0" Padding="20,6" BorderBrush="#ECECF0" BorderThickness="1">
            <StackPanel x:Name="DoneInfo"/>
          </Border>
          <TextBlock x:Name="DoneHint" Text="To change the model later, use /model inside the Codex app." FontSize="13" Foreground="#8E8E93" TextAlignment="Center" TextWrapping="Wrap" Margin="10,14,10,0"/>
          <Button x:Name="BtnDone" Content="Done" Style="{StaticResource PrimaryBtn}" Margin="0,22,0,0"/>
          <Button x:Name="BtnRetry" Content="Try again" Style="{StaticResource LinkBtn}" HorizontalAlignment="Center" Margin="0,6,0,0" Visibility="Collapsed"/>
        </StackPanel>
      </Grid>
    </Grid>

    <!-- Footer -->
    <Grid Grid.Row="2" Margin="32,10,32,16">
      <Button x:Name="BtnCleanup" Content="Clean up Codex" Style="{StaticResource LinkBtn}" HorizontalAlignment="Left" Margin="-6,0,0,0"/>
      <TextBlock Text="&#xA9; 2026 agentsii. All rights reserved." Foreground="#A1A1A6" FontSize="12" HorizontalAlignment="Right" VerticalAlignment="Center"/>
    </Grid>

    <!-- Confirm overlay -->
    <Grid x:Name="Overlay" Grid.RowSpan="3" Background="#66000000" Visibility="Collapsed">
      <Border Background="White" CornerRadius="22" Width="380" VerticalAlignment="Center" HorizontalAlignment="Center" Padding="26,26,26,22">
        <StackPanel>
          <Border Width="56" Height="56" CornerRadius="28" Background="#FFF1F0" HorizontalAlignment="Center">
            <Path Data="M18,20 L38,20 M22,20 L23,39 L33,39 L34,20 M25,20 L25,16 L31,16 L31,20 M26,24 L26,35 M30,24 L30,35" Stroke="#FF3B30" StrokeThickness="2.2" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
          </Border>
          <TextBlock Text="Clean up Codex?" FontSize="22" FontWeight="Bold" Foreground="#1D1D1F" HorizontalAlignment="Center" Margin="0,16,0,0"/>
          <TextBlock Text="This removes the Codex CLI, all Codex settings, sessions and the saved key. There is no backup. Node.js stays installed." FontSize="14" Foreground="#6E6E73" TextAlignment="Center" TextWrapping="Wrap" Margin="0,8,0,0" LineHeight="20"/>
          <Grid Margin="0,22,0,0">
            <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="10"/><ColumnDefinition/></Grid.ColumnDefinitions>
            <Button x:Name="BtnCancelClean" Grid.Column="0" Content="Cancel" Style="{StaticResource GhostBtn}"/>
            <Button x:Name="BtnConfirmClean" Grid.Column="2" Content="Clean up" Style="{StaticResource DangerBtn}" Height="48"/>
          </Grid>
        </StackPanel>
      </Border>
    </Grid>
  </Grid>
</Window>
'@

$reader = New-Object System.Xml.XmlNodeReader ([xml]$xaml)
$win = [Windows.Markup.XamlReader]::Load($reader)

$ui = @{}
foreach ($n in 'PageKey','PageModels','PageProgress','PageDone','KeyPwd','KeyTxt','BtnShow','BtnContinue','KeyError','KeyBox',
               'ModelsSub','ModelsWarn','ModelsCount','ModelList','BtnSetup','BtnBackModels',
               'ProgTitle','ProgSub','StepsPanel','LogScroll','LogText',
               'DoneCircle','DoneTick','DoneBang','DoneTitle','DoneSub','DoneCard','DoneInfo','DoneHint','BtnDone','BtnRetry',
               'BtnCleanup','Overlay','BtnCancelClean','BtnConfirmClean') {
  $ui[$n] = $win.FindName($n)
}

# icon
try {
  $exePath = [System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
  $ico = [System.Drawing.Icon]::ExtractAssociatedIcon($exePath)
  if ($ico) { $win.Icon = [System.Windows.Interop.Imaging]::CreateBitmapSourceFromHIcon($ico.Handle, [Windows.Int32Rect]::Empty, [Windows.Media.Imaging.BitmapSizeOptions]::FromEmptyOptions()) }
} catch {}

$state = @{
  key = ''
  models = @()
  ctx = @{}
  fetched = $false
  chosen = ''
  worker = $null
  events = $null
  pos = 0
  mode = ''
  started = Get-Date
  steps = @{}
  logLines = New-Object System.Collections.Generic.List[string]
}

function Show-Page($name) {
  foreach ($p in 'PageKey','PageModels','PageProgress','PageDone') {
    if ($p -eq $name) { $ui[$p].Visibility = 'Visible' } else { $ui[$p].Visibility = 'Collapsed' }
  }
  if ($name -eq 'PageProgress') { $ui.BtnCleanup.IsEnabled = $false } else { $ui.BtnCleanup.IsEnabled = $true }
}

function Get-KeyFromUi {
  if ($ui.KeyTxt.Visibility -eq 'Visible') { return (Get-CleanKey $ui.KeyTxt.Text) }
  return (Get-CleanKey $ui.KeyPwd.Password)
}

function Show-KeyError($msg) {
  $ui.KeyError.Text = $msg
  $ui.KeyError.Visibility = 'Visible'
  $ui.KeyBox.BorderBrush = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#FF3B30'))
}
function Clear-KeyError {
  $ui.KeyError.Visibility = 'Collapsed'
  $ui.KeyBox.BorderBrush = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#E5E5EA'))
}

# ---------- steps UI ----------
function New-StepRow($id, $label) {
  $g = New-Object Windows.Controls.Grid
  $g.Margin = '0,10,0,10'
  $c0 = New-Object Windows.Controls.ColumnDefinition; $c0.Width = '36'
  $c1 = New-Object Windows.Controls.ColumnDefinition; $c1.Width = '*'
  $c2 = New-Object Windows.Controls.ColumnDefinition; $c2.Width = 'Auto'
  [void]$g.ColumnDefinitions.Add($c0); [void]$g.ColumnDefinitions.Add($c1); [void]$g.ColumnDefinitions.Add($c2)

  $icon = New-Object Windows.Controls.Grid
  $icon.Width = 24; $icon.Height = 24; $icon.HorizontalAlignment = 'Left'
  $ring = New-Object Windows.Shapes.Ellipse
  $ring.Stroke = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#D1D1D6'))
  $ring.StrokeThickness = 1.8
  $fill = New-Object Windows.Shapes.Ellipse
  $fill.Visibility = 'Collapsed'
  $tick = New-Object Windows.Shapes.Path
  $tick.Data = [Windows.Media.Geometry]::Parse('M7,12.5 L10.5,16 L17,8.5')
  $tick.Stroke = [Windows.Media.Brushes]::White; $tick.StrokeThickness = 2.2
  $tick.StrokeStartLineCap = 'Round'; $tick.StrokeEndLineCap = 'Round'
  $tick.Visibility = 'Collapsed'
  $bang = New-Object Windows.Controls.TextBlock
  $bang.Text = '!'; $bang.Foreground = [Windows.Media.Brushes]::White; $bang.FontWeight = 'Bold'; $bang.FontSize = 15
  $bang.HorizontalAlignment = 'Center'; $bang.VerticalAlignment = 'Center'; $bang.Visibility = 'Collapsed'
  $spin = New-Object Windows.Shapes.Ellipse
  $spin.Stroke = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#0071E3'))
  $spin.StrokeThickness = 2.4
  $spin.StrokeDashArray = New-Object Windows.Media.DoubleCollection
  $spin.StrokeDashArray.Add(3.2); $spin.StrokeDashArray.Add(1.6)
  $spin.Visibility = 'Collapsed'
  $rot = New-Object Windows.Media.RotateTransform
  $spin.RenderTransform = $rot; $spin.RenderTransformOrigin = New-Object Windows.Point(0.5, 0.5)
  $anim = New-Object Windows.Media.Animation.DoubleAnimation
  $anim.From = 0; $anim.To = 360; $anim.Duration = New-Object Windows.Duration ([TimeSpan]::FromSeconds(0.9))
  $anim.RepeatBehavior = [Windows.Media.Animation.RepeatBehavior]::Forever
  $rot.BeginAnimation([Windows.Media.RotateTransform]::AngleProperty, $anim)
  foreach ($e in @($ring, $fill, $spin, $tick, $bang)) { [void]$icon.Children.Add($e) }
  [Windows.Controls.Grid]::SetColumn($icon, 0)
  [void]$g.Children.Add($icon)

  $lbl = New-Object Windows.Controls.TextBlock
  $lbl.Text = $label; $lbl.FontSize = 15; $lbl.VerticalAlignment = 'Center'
  $lbl.Foreground = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#8E8E93'))
  [Windows.Controls.Grid]::SetColumn($lbl, 1)
  [void]$g.Children.Add($lbl)

  $det = New-Object Windows.Controls.TextBlock
  $det.Text = ''; $det.FontSize = 13; $det.VerticalAlignment = 'Center'; $det.Margin = '10,0,0,0'
  $det.Foreground = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#8E8E93'))
  $det.MaxWidth = 170; $det.TextTrimming = 'CharacterEllipsis'
  [Windows.Controls.Grid]::SetColumn($det, 2)
  [void]$g.Children.Add($det)

  $state.steps[$id] = @{ ring = $ring; fill = $fill; tick = $tick; bang = $bang; spin = $spin; label = $lbl; detail = $det; started = $null }
  return $g
}

function Set-Step($id, $st, $detail) {
  if (-not $state.steps.ContainsKey($id)) { return }
  $s = $state.steps[$id]
  $col = { param($hex) New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($hex)) }
  foreach ($e in @($s.fill, $s.tick, $s.bang, $s.spin)) { $e.Visibility = 'Collapsed' }
  $s.ring.Visibility = 'Visible'
  switch ($st) {
    'running' {
      $s.spin.Visibility = 'Visible'
      $s.label.Foreground = & $col '#1D1D1F'; $s.label.FontWeight = 'SemiBold'
      $s.started = Get-Date
    }
    'done' {
      $s.fill.Fill = & $col '#34C759'; $s.fill.Visibility = 'Visible'; $s.tick.Visibility = 'Visible'; $s.ring.Visibility = 'Collapsed'
      $s.label.Foreground = & $col '#1D1D1F'; $s.label.FontWeight = 'Normal'
    }
    'warn' {
      $s.fill.Fill = & $col '#FF9F0A'; $s.fill.Visibility = 'Visible'; $s.bang.Visibility = 'Visible'; $s.ring.Visibility = 'Collapsed'
      $s.label.Foreground = & $col '#1D1D1F'
    }
    'error' {
      $s.fill.Fill = & $col '#FF3B30'; $s.fill.Visibility = 'Visible'; $s.bang.Visibility = 'Visible'; $s.ring.Visibility = 'Collapsed'
      $s.label.Foreground = & $col '#FF3B30'
    }
  }
  if ($detail) { $s.detail.Text = $detail }
}

function Build-Steps($list) {
  $ui.StepsPanel.Children.Clear()
  $state.steps = @{}
  foreach ($s in $list) { [void]$ui.StepsPanel.Children.Add((New-StepRow $s[0] $s[1])) }
}

function Add-LogLine($level, $msg) {
  $prefix = ''
  switch ($level) { 'ok' { $prefix = '[OK] ' } 'warn' { $prefix = '[!] ' } 'error' { $prefix = '[ERROR] ' } 'dim' { $prefix = '' } default { $prefix = '' } }
  $line = $prefix + $msg
  $state.logLines.Add($line)
  if ($state.logLines.Count -gt 400) { $state.logLines.RemoveAt(0) }
  $ui.LogText.Text = ($state.logLines -join "`n")
  $ui.LogScroll.ScrollToEnd()
}

# ---------- worker polling ----------
$timer = New-Object Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(350)

function Start-WorkerJob($mode, $model, $modelsFile) {
  $state.events = Join-Path (Get-TempDir) ('agentsii-events-' + [guid]::NewGuid().ToString('N') + '.jsonl')
  $state.pos = 0
  $state.mode = $mode
  $state.started = Get-Date
  $state.worker = Start-Worker $mode $state.key $model $modelsFile $state.events
  $timer.Start()
}

function Read-NewEvents {
  $f = $state.events
  if (-not $f -or -not (Test-Path $f)) { return @() }
  try {
    $fs = [IO.File]::Open($f, 'Open', 'Read', 'ReadWrite')
    try {
      if ($fs.Length -le $state.pos) { return @() }
      [void]$fs.Seek($state.pos, 'Begin')
      $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8)
      $txt = $sr.ReadToEnd()
      $state.pos = $fs.Position
    } finally { $fs.Close() }
  } catch { return @() }
  $lines = @($txt -split "`n" | Where-Object { $_.Trim() })
  # if the last line is incomplete JSON, leave it for next poll
  if ($lines.Count -gt 0 -and -not $txt.EndsWith("`n")) {
    $last = $lines[-1]
    $state.pos -= [Text.Encoding]::UTF8.GetByteCount($last)
    $lines = @($lines | Select-Object -First ($lines.Count - 1))
  }
  $out = @()
  foreach ($l in $lines) { try { $out += ($l | ConvertFrom-Json) } catch {} }
  return $out
}

$script:pendingResult = $null

$timer.Add_Tick({
  foreach ($ev in @(Read-NewEvents)) {
    switch ($ev.t) {
      'log' { Add-LogLine $ev.level $ev.msg }
      'step' { Set-Step $ev.id $ev.state $ev.detail }
      'result' { $script:pendingResult = $ev }
    }
  }
  # elapsed detail on running steps
  foreach ($k in @($state.steps.Keys)) {
    $s = $state.steps[$k]
    if ($s.spin.Visibility -eq 'Visible' -and $s.started -and -not $s.detail.Text) {
      $sec = [int]((Get-Date) - $s.started).TotalSeconds
      if ($sec -ge 5) { $s.detail.Text = ($sec.ToString() + 's') ; $s.detail.Tag = 'elapsed' }
    } elseif ($s.spin.Visibility -eq 'Visible' -and $s.started -and $s.detail.Tag -eq 'elapsed') {
      $s.detail.Text = ([int]((Get-Date) - $s.started).TotalSeconds).ToString() + 's'
    }
  }
  $w = $state.worker
  if ($w -and $w.HasExited) {
    Start-Sleep -Milliseconds 150
    foreach ($ev in @(Read-NewEvents)) {
      switch ($ev.t) {
        'log' { Add-LogLine $ev.level $ev.msg }
        'step' { Set-Step $ev.id $ev.state $ev.detail }
        'result' { $script:pendingResult = $ev }
      }
    }
    $timer.Stop()
    $state.worker = $null
    $res = $script:pendingResult
    $script:pendingResult = $null
    if (-not $res) { $res = [pscustomobject]@{ t = 'result'; kind = $state.mode; ok = $false; message = 'The task stopped unexpectedly.' } }
    Complete-Job $res
    try { Remove-Item -Force $state.events -ErrorAction SilentlyContinue } catch {}
  }
})

function New-InfoRow($label, $value, $last) {
  $g = New-Object Windows.Controls.Grid
  $g.Margin = '0,12,0,12'
  $c0 = New-Object Windows.Controls.ColumnDefinition; $c0.Width = 'Auto'
  $c1 = New-Object Windows.Controls.ColumnDefinition; $c1.Width = '*'
  [void]$g.ColumnDefinitions.Add($c0); [void]$g.ColumnDefinitions.Add($c1)
  $a = New-Object Windows.Controls.TextBlock
  $a.Text = $label; $a.Foreground = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#6E6E73')); $a.FontSize = 14.5
  $b = New-Object Windows.Controls.TextBlock
  $b.Text = $value; $b.Foreground = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#1D1D1F')); $b.FontSize = 14.5; $b.FontWeight = 'SemiBold'
  $b.HorizontalAlignment = 'Right'; $b.TextTrimming = 'CharacterEllipsis'; $b.Margin = '16,0,0,0'
  [Windows.Controls.Grid]::SetColumn($b, 1)
  [void]$g.Children.Add($a); [void]$g.Children.Add($b)
  $wrap = New-Object Windows.Controls.StackPanel
  [void]$wrap.Children.Add($g)
  if (-not $last) {
    $sep = New-Object Windows.Shapes.Rectangle
    $sep.Height = 1; $sep.Fill = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#F0F0F3'))
    [void]$wrap.Children.Add($sep)
  }
  return $wrap
}

function Show-Done($kind, $ok, $title, $sub, $rows) {
  Show-Page 'PageDone'
  $col = { param($hex) New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($hex)) }
  $ui.DoneTitle.Text = $title
  $ui.DoneSub.Text = $sub
  $ui.DoneInfo.Children.Clear()
  $i = 0
  foreach ($r in $rows) { $i++; [void]$ui.DoneInfo.Children.Add((New-InfoRow $r[0] $r[1] ($i -eq $rows.Count))) }
  if ($rows.Count -eq 0) { $ui.DoneCard.Visibility = 'Collapsed' } else { $ui.DoneCard.Visibility = 'Visible' }
  if ($ok) {
    $ui.DoneCircle.Fill = & $col '#34C759'
    $ui.DoneTick.Visibility = 'Visible'; $ui.DoneBang.Visibility = 'Collapsed'
    $ui.BtnRetry.Visibility = 'Collapsed'
    $ui.DoneHint.Visibility = 'Visible'
  } else {
    $ui.DoneCircle.Fill = & $col '#FF9F0A'
    $ui.DoneTick.Visibility = 'Collapsed'; $ui.DoneBang.Visibility = 'Visible'
    $ui.BtnRetry.Visibility = 'Visible'
    $ui.DoneHint.Visibility = 'Collapsed'
  }
  if ($kind -eq 'cleanup') { $ui.DoneHint.Visibility = 'Collapsed' }
}

function Complete-Job($res) {
  $kind = [string]$res.kind
  if ($kind -eq 'fetch') {
    $ui.BtnContinue.IsEnabled = $true
    $ui.BtnContinue.Content = 'Continue'
    if (-not $res.ok) {
      Show-Page 'PageKey'
      Show-KeyError ([string]$res.message)
      return
    }
    $state.models = @($res.models)
    $state.fetched = [bool]$res.fetched
    $state.ctx = @{}
    if ($res.ctx) { foreach ($pr in $res.ctx.PSObject.Properties) { $state.ctx[$pr.Name] = $pr.Value } }
    $ui.ModelList.Items.Clear()
    foreach ($m in $state.models) {
      $note = 'Refuseless model'
      if ($m -eq 'glm-5.3-abliterated') { $note = 'Recommended' }
      [void]$ui.ModelList.Items.Add([pscustomobject]@{ Name = $m; Note = $note })
    }
    if ($ui.ModelList.Items.Count -gt 0) { $ui.ModelList.SelectedIndex = 0 }
    $ui.ModelsCount.Text = ([string]$state.models.Count + ' available')
    if (-not $state.fetched) {
      $ui.ModelsWarn.Text = [string]$res.message
      $ui.ModelsWarn.Visibility = 'Visible'
    } else { $ui.ModelsWarn.Visibility = 'Collapsed' }
    Show-Page 'PageModels'
    return
  }
  if ($kind -eq 'setup') {
    if (-not $res.ok) {
      Show-Done 'setup' $false 'Setup did not finish' ([string]$res.message) @()
      return
    }
    $rows = @(@('Default model', [string]$res.default), @('Models added', ([string]@($res.models).Count)), @('Provider', 'moha (Refuseless)'))
    if ($res.tested) {
      $rows += ,@('Connection test', 'Passed')
      Show-Done 'setup' $true "You're all set" 'Close the Codex app and open it again. Your models are in the model list.' $rows
    } else {
      $rows += ,@('Connection test', 'Needs attention')
      $msg = 'Settings were saved. ' + [string]$res.message
      Show-Done 'setup' $false 'Almost done' $msg $rows
    }
    return
  }
  if ($kind -eq 'cleanup') {
    $n = @($res.removed).Count
    $rows = @()
    foreach ($r in @($res.removed)) { $rows += ,@('Removed', ([string]$r -replace '^Removed ', '' -replace '^Deleted ', '' -replace '^Stopped ', 'Stopped ' )) }
    if ($n -eq 0) { Show-Done 'cleanup' $true 'Already clean' 'There was nothing to remove. You can set up Codex now.' @() }
    else { Show-Done 'cleanup' $true 'Cleanup finished' 'Everything is clean. Node.js is still installed. Now set up Codex with your key.' @() }
    return
  }
}

# ---------- events ----------
$ui.BtnShow.Add_Click({
  if ($ui.KeyPwd.Visibility -eq 'Visible') {
    $ui.KeyTxt.Text = $ui.KeyPwd.Password
    $ui.KeyPwd.Visibility = 'Collapsed'; $ui.KeyTxt.Visibility = 'Visible'
    $ui.BtnShow.Content = 'Hide'
    [void]$ui.KeyTxt.Focus()
  } else {
    $ui.KeyPwd.Password = $ui.KeyTxt.Text
    $ui.KeyTxt.Visibility = 'Collapsed'; $ui.KeyPwd.Visibility = 'Visible'
    $ui.BtnShow.Content = 'Show'
    [void]$ui.KeyPwd.Focus()
  }
})

function Start-Fetch {
  $k = Get-KeyFromUi
  Clear-KeyError
  if (-not $k) { Show-KeyError 'Please paste your API key.'; return }
  if ($k.Length -lt 8 -or $k -match '\s') { Show-KeyError 'This does not look like a valid API key. Copy it again from Refuseless.'; return }
  $state.key = $k
  Add-Secret $k
  $ui.BtnContinue.IsEnabled = $false
  $ui.BtnContinue.Content = 'Checking your key...'
  Start-WorkerJob 'fetch' $null $null
}
$ui.BtnContinue.Add_Click({ Start-Fetch })
$ui.KeyPwd.Add_KeyDown({ if ($_.Key -eq 'Return') { Start-Fetch } })
$ui.KeyTxt.Add_KeyDown({ if ($_.Key -eq 'Return') { Start-Fetch } })

$ui.BtnBackModels.Add_Click({ Show-Page 'PageKey' })

$ui.BtnSetup.Add_Click({
  $sel = $ui.ModelList.SelectedItem
  if (-not $sel) { return }
  $state.chosen = [string]$sel.Name
  $mf = Join-Path (Get-TempDir) ('agentsii-models-' + [guid]::NewGuid().ToString('N') + '.json')
  [IO.File]::WriteAllText($mf, (@{ models = @($state.models); ctx = $state.ctx } | ConvertTo-Json -Depth 5 -Compress), (New-Object Text.UTF8Encoding($false)))
  $state.logLines.Clear(); $ui.LogText.Text = ''
  $ui.ProgTitle.Text = 'Setting up Codex'
  $ui.ProgSub.Text = 'Please keep this window open. Installing can take a few minutes.'
  Build-Steps @(@('node', 'Node.js'), @('codex', 'Codex CLI'), @('config', 'Codex settings'), @('test', 'Connection test'))
  Show-Page 'PageProgress'
  Add-LogLine 'info' ('Default model: ' + $state.chosen)
  Start-WorkerJob 'setup' $state.chosen $mf
})

$ui.BtnCleanup.Add_Click({ $ui.Overlay.Visibility = 'Visible' })
$ui.BtnCancelClean.Add_Click({ $ui.Overlay.Visibility = 'Collapsed' })
$ui.BtnConfirmClean.Add_Click({
  $ui.Overlay.Visibility = 'Collapsed'
  $state.logLines.Clear(); $ui.LogText.Text = ''
  $ui.ProgTitle.Text = 'Cleaning up Codex'
  $ui.ProgSub.Text = 'Please keep this window open.'
  Build-Steps @(@('close', 'Close Codex'), @('uninstall', 'Uninstall Codex CLI'), @('files', 'Delete settings and files'), @('cache', 'Clean npm cache'), @('env', 'Remove saved keys'))
  Show-Page 'PageProgress'
  Start-WorkerJob 'cleanup' $null $null
})

$ui.BtnDone.Add_Click({ $win.Close() })
$ui.BtnRetry.Add_Click({ Show-Page 'PageKey'; Clear-KeyError })

$win.Add_Closing({
  if ($state.worker -and -not $state.worker.HasExited) {
    $r = [Windows.MessageBox]::Show('Setup is still running. Close anyway?', 'agentsii Codex Setup', 'YesNo', 'Warning')
    if ($r -ne 'Yes') { $_.Cancel = $true }
  }
})

if ($env:AGENTSII_SCREENSHOT_PAGE) {
  $win.Topmost = $true
  $win.WindowStartupLocation = 'Manual'; $win.Left = 40; $win.Top = 10
  # demo content for screenshots (no real key)
  switch ($env:AGENTSII_SCREENSHOT_PAGE) {
    'models' {
      foreach ($m in @('glm-5.3-abliterated','glm-5.3-flash-abliterated','deepseek-v4.1-flash-abliterated','deepseek-v4.1-flash-fast','minimax-m3.1-flash')) {
        $note = 'Refuseless model'; if ($m -eq 'glm-5.3-abliterated') { $note = 'Recommended' }
        [void]$ui.ModelList.Items.Add([pscustomobject]@{ Name = $m; Note = $note })
      }
      $ui.ModelList.SelectedIndex = 0
      $ui.ModelsCount.Text = '5 available'
      Show-Page 'PageModels'
    }
    'progress' {
      Build-Steps @(@('node', 'Node.js'), @('codex', 'Codex CLI'), @('config', 'Codex settings'), @('test', 'Connection test'))
      Set-Step 'node' 'done' 'v22.12.0'
      Set-Step 'codex' 'running' ''
      Show-Page 'PageProgress'
      foreach ($l in @(@('ok','Node.js is installed (v22.12.0)'),@('info','Installing Codex CLI...'),@('info','This can take 1-3 minutes, please wait...'),@('dim','   npm http fetch GET 200 https://registry.npmjs.org/@openai%2fcodex 412ms'),@('dim','   npm http fetch GET 200 https://registry.npmjs.org/@openai%2fcodex-win32-x64 980ms'))) { Add-LogLine $l[0] $l[1] }
    }
    'done' {
      Show-Done 'setup' $true "You're all set" 'Close the Codex app and open it again. Your models are in the model list.' @(@('Default model', 'glm-5.3-abliterated'), @('Models added', '5'), @('Provider', 'moha (Refuseless)'), @('Connection test', 'Passed'))
    }
    'cleanup' { $ui.Overlay.Visibility = 'Visible' }
  }
}

# Fit on small screens (e.g. 1366x768 laptops): shrink the window to the work area
# and scale the content down proportionally so nothing is cut off.
try {
  $wa = [Windows.SystemParameters]::WorkArea
  $maxH = $wa.Height - 16
  $maxW = $wa.Width - 16
  if ($win.Height -gt $maxH -or $win.Width -gt $maxW) {
    $scale = [Math]::Min($maxH / $win.Height, $maxW / $win.Width)
    if ($scale -lt 1 -and $scale -gt 0.5) {
      $root = $win.Content
      if ($root) { $root.LayoutTransform = New-Object Windows.Media.ScaleTransform($scale, $scale) }
      $win.Height = [Math]::Floor($win.Height * $scale)
      $win.Width = [Math]::Floor($win.Width * $scale)
    }
  }
  if ($win.WindowStartupLocation -eq 'Manual') {
    if ($win.Top + $win.Height -gt $wa.Bottom) { $win.Top = [Math]::Max($wa.Top, $wa.Bottom - $win.Height) }
  }
} catch {}

[void]$win.ShowDialog()
