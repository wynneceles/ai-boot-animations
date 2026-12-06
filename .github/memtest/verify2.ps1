# Round 2 verification of the GPT boot animation memory fix (offline, Windows PowerShell 5.1).
# Load:  iex (Get-Content -Raw D:\AIBA-memfix-verify2-1206\verify2.ps1)      (other drive: set $VT_Root first)
# Run:   VT-Storm   (old vs new build under a long rebuild storm, about 32 minutes)
#        VT-Cycles  (open / close the target 10 times at default idle thresholds, about 23 minutes)
#        VT-Lock    (optional: lock and unlock the PC twice by hand while the loop plays, about 4 minutes)
# Uses its own target window (a plain white window titled AIBA-target-...), never ChatGPT, and the same
# single-instance lock as the installed GPT boot animation: quit the installed one first.
# Every call of a scenario gets its own folder (log, restart record) under <root>\verify2-<time>\, so a rerun
# never mixes with an earlier run; summary.txt in <root>\verify2-<time>\ collects one block per call.
# Result tags: [DATA] = measurements only (read the numbers), [INVALID] = the scenario did not happen as designed
# (rerun it), [FAIL] = something broke.
# Cleanup only ever touches processes whose command line carries this root's verify2 folder (the test builds,
# which get --log-file there) or a target window title AIBA-target-; the installed app is never touched.

if (-not $VT_Root) { $VT_Root = 'D:\AIBA-memfix-verify2-1206' }
if (-not $VT_Old) { $VT_Old = 'D:\AIBA-memtest-1206\build\GPTBootAnimation.exe' }   # previous build (8f4b548), for comparison
$VT_Root = $VT_Root.TrimEnd('\')
$VT_New = Join-Path $VT_Root 'build\GPTBootAnimation.exe'
$VT_Out = Join-Path $VT_Root ('verify2-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$VT_Mark = "$VT_Root\verify2-"   # every test process has a --log-file under this prefix

function VT-Tag([int[]]$c) { [string]::Concat([char[]]$c) }
function VT-Lines($log) { @(Get-Content $log -Encoding UTF8 -ErrorAction SilentlyContinue) }
function VT-Say($msg) { New-Item -ItemType Directory -Force $VT_Out | Out-Null; Add-Content (Join-Path $VT_Out 'summary.txt') $msg -Encoding UTF8; Write-Host $msg }
function VT-WaitFor($sec, $cond) { $d = (Get-Date).AddSeconds($sec); while (-not (& $cond)) { if ((Get-Date) -gt $d) { return $false }; Start-Sleep -Milliseconds 500 }; return $true }
function VT-NewRun($name) { $d = Join-Path $VT_Out ($name + '-' + (Get-Date -Format 'HHmmss')); New-Item -ItemType Directory -Force $d | Out-Null; return $d }
function VT-Priv($line) { $i = $line.IndexOf((VT-Tag @(0x79C1,0x6709,0x0020))); if ($i -lt 0) { return $null }; $m = [regex]::Match($line.Substring($i), '\d+'); if ($m.Success) { [int]$m.Value } else { $null } }

# log lines as objects with a parsed time; lines without a valid time or going back in time are counted and left out
$script:VT_Bad = 0
function VT-Parse($lines) {
  $out = @(); $prev = $null
  foreach ($l in $lines) {
    $t = $null
    if ($l.Length -ge 23) { try { $t = [datetime]::ParseExact($l.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss.fff', [Globalization.CultureInfo]::InvariantCulture) } catch { } }
    if ($t -eq $null) { if ($l.Length -ge 4 -and $l.Substring(0, 2) -eq '20') { $script:VT_Bad++ }; continue }
    if ($prev -ne $null -and $t -lt $prev.AddSeconds(-1)) { $script:VT_Bad++; continue }
    $prev = $t
    $out += New-Object psobject -Property @{ T = $t; L = $l }
  }
  return $out
}
function VT-Has($recs, $tag) { @($recs | Where-Object { $_.L.Contains($tag) }).Count -gt 0 }

function VT-Procs { @(Get-CimInstance Win32_Process -Filter "Name='GPTBootAnimation.exe'" -ErrorAction SilentlyContinue) }
function VT-Ours($runDir) { @(VT-Procs | Where-Object { $_.CommandLine -and $_.CommandLine.Contains($runDir) }) }

# a plain maximized white window in its own hidden PowerShell process; closing = ending that process
function VT-OpenTarget($title) {
  $cmd = "Add-Type -AssemblyName System.Windows.Forms; `$f = New-Object System.Windows.Forms.Form; `$f.Text = '$title'; `$f.BackColor = 'White'; `$f.WindowState = 'Maximized'; [System.Windows.Forms.Application]::Run(`$f)"
  $p = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', $cmd
  Start-Sleep 2
  return $p
}
function VT-CloseTarget($p) { if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
function VT-Cleanup {
  foreach ($q in @(VT-Procs | Where-Object { $_.CommandLine -and $_.CommandLine.Contains($VT_Mark) })) { Stop-Process -Id $q.ProcessId -Force -ErrorAction SilentlyContinue }
  foreach ($q in @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -and $_.CommandLine.Contains("Text = 'AIBA-target-") })) { Stop-Process -Id $q.ProcessId -Force -ErrorAction SilentlyContinue }
}
function VT-Check {
  if (-not (Test-Path $VT_New)) { Write-Host "missing $VT_New - build first"; return $false }
  $all = VT-Procs
  if (@($all | Where-Object { -not $_.CommandLine }).Count) { Write-Host 'a GPTBootAnimation process has an unreadable command line - check it by hand before testing'; return $false }
  $other = @($all | Where-Object { -not $_.CommandLine.Contains($VT_Mark) })
  if ($other.Count) { Write-Host ("a GPTBootAnimation that is not a test build is running (pid " + (($other | ForEach-Object { $_.ProcessId }) -join ',') + ", " + (($other | ForEach-Object { $_.ExecutablePath }) -join ', ') + ") - quit it first"); return $false }
  if ($all.Count) { Write-Host 'a test build from an earlier step is still running - cleaning it up'; VT-Cleanup; Start-Sleep 2 }
  return $true
}

$T_Rebuild = (VT-Tag @(0x5FAA,0x73AF,0x80CC,0x666F,0x81EA,0x52A8,0x6062,0x590D,0xFF08))
$T_Perf = (VT-Tag @(0x6027,0x80FD,0xFF1A))
$T_ShowEnd = (VT-Tag @(0x64AD,0x653E,0x7ED3,0x675F,0xFF0C))
$T_IdleFirst = (VT-Tag @(0x6536,0x5DE5,0x540E,0x7A7A,0x95F2,0xFF1A))
$T_IntroStart = (VT-Tag @(0x5F00,0x59CB,0x64AD,0x653E,0x5F00,0x5C4F,0x52A8,0x753B))
$T_LoopOn = (VT-Tag @(0x5F00,0x5C4F,0x653E,0x5B8C,0xFF0C,0x63A5,0x5FAA,0x73AF,0x6BB5))
$T_DirectLoop = (VT-Tag @(0x76F4,0x63A5,0x5F00,0x542F,0x5FAA,0x73AF,0x80CC,0x666F))
$T_TestEnd = (VT-Tag @(0x6D4B,0x8BD5,0x7ED3,0x675F))
$T_RestartAt = (VT-Tag @(0xFF0C,0x91CD,0x542F,0x81EA,0x5DF1,0xFF08,0x4EA4,0x63A5,0x0020))
$T_Comma = (VT-Tag @(0xFF0C))

# 1) long rebuild storm: the playing loop player is paused every 4 s, so the self-heal rebuilds it again and again
#    (round 1 used 8 s, which the double buffer mostly absorbed). Old build vs new build with give-up disabled.
#    baseline = samples before the first rebuild; settled = samples at least 20 s after the latest rebuild, tagged with
#    that rebuild's number. The settled comparison needs at least 3 samples over at least 2 different rebuild gaps.
function VT-StormOne($name, $exe, $extra, $min) {
  $run = VT-NewRun $name; $log = Join-Path $run 'log.txt'
  $sec = [int]($min * 60)
  $title = 'AIBA-target-' + (Split-Path $run -Leaf)
  $t = VT-OpenTarget $title
  Write-Host "$name running for $min minutes (folder $run)..."
  $start = Get-Date
  $p = Start-Process $exe -PassThru -ArgumentList "--target-title $title --play loop --exit-after $sec --fresh-config --no-auto-pause --stall-test 4 --perf-log 20 --heartbeat 60 --log-file `"$log`" $extra"
  $exited = $p.WaitForExit(($sec + 90) * 1000)
  $dur = [int]((Get-Date) - $start).TotalSeconds
  if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
  VT-CloseTarget $t
  $script:VT_Bad = 0
  $recs = VT-Parse (VT-Lines $log)
  $reb = @($recs | Where-Object { $_.L.Contains($T_Rebuild) } | ForEach-Object { $_.T })
  $base = @(); $settled = @(); $gaps = @{}; $raw = @()
  foreach ($r in @($recs | Where-Object { $_.L.Contains($T_Perf) })) {
    $v = VT-Priv $r.L; if ($v -eq $null) { continue }
    $raw += $v
    $k = @($reb | Where-Object { $_ -le $r.T }).Count
    if ($k -eq 0) { $base += $v; continue }
    if (($r.T - $reb[$k - 1]).TotalSeconds -ge 20) { $settled += ("#{0}:{1}@{2}" -f $k, $v, $r.T.ToString('HH:mm:ss')); $gaps[$k] = 1 }
  }
  $floor = [math]::Max(3, [int][math]::Ceiling($min * 0.6))
  $why = @()
  if (-not (VT-Has $recs $T_DirectLoop)) { $why += 'the loop never started on the target' }
  if (-not (VT-Has $recs $T_TestEnd)) { $why += 'no normal test end in the log' }
  if ($dur -lt $sec * 0.9) { $why += "ended after $dur s of $sec s" }
  if ($reb.Count -lt $floor) { $why += "only $($reb.Count) rebuilds, need $floor" }
  if ($settled.Count -lt 3 -or $gaps.Count -lt 2) { $why += "settled samples $($settled.Count) over $($gaps.Count) rebuild gaps (need 3 over 2): raw curve only, no settled comparison" }
  $res = if (-not $exited) { 'FAIL (did not exit on time)' } elseif ($why.Count) { 'INVALID (' + ($why -join '; ') + ')' } else { 'DATA' }
  VT-Say ("{0} [{1}] folder {2}; rebuilds {3}; baseline private MB: {4}; settled (rebuild#:MB@time): {5}; raw: {6}; bad log lines {7}" -f $name, $res, (Split-Path $run -Leaf), $reb.Count, ($base -join ' '), ($settled -join ' '), ($raw -join ' '), $script:VT_Bad)
}
function VT-Storm($min = 15) {
  if (-not (VT-Check)) { return }
  try {
    if (Test-Path $VT_Old) { VT-StormOne 'storm-old' $VT_Old '' $min } else { VT-Say "storm-old [INVALID] old build not found at $VT_Old" }
    VT-StormOne 'storm-new' $VT_New '--rebuild-give-up 1000' $min
  } finally { VT-Cleanup }
}

function VT-RestartIds($lines) { @($lines | ForEach-Object { [regex]::Match($_, [regex]::Escape($T_RestartAt) + '(\S+?)' + [regex]::Escape($T_Comma)) } | Where-Object { $_.Success } | ForEach-Object { $_.Groups[1].Value }) }

# 2) one resident process, default idle thresholds (baseline + 200 MB, 3 checks 10 s apart, at most 3 restarts an hour,
#    600 s apart), restart record in this run's folder. Each cycle: open the target, wait for the intro and the loop,
#    close at 40 s, wait for the show end, then stay idle. A self-restart is allowed and is checked handoff by handoff.
function VT-Cycles($n = 10, $idle = 90) {
  if (-not (VT-Check)) { return }
  $run = VT-NewRun 'cycles'; $log = Join-Path $run 'log.txt'
  $title = 'AIBA-target-' + (Split-Path $run -Leaf)
  $rows = @(); $broken = @()
  try {
    $null = Start-Process $VT_New -PassThru -ArgumentList "--resident-test --fresh-config --no-auto-pause --heartbeat 60 --perf-log 10 --target-title $title --log-file `"$log`" --restart-file `"$run\restarts.txt`""
    Start-Sleep 5
    for ($i = 1; $i -le $n; $i++) {
      $before = (VT-Lines $log).Count
      $opened = Get-Date
      $t = VT-OpenTarget $title
      $intro = VT-WaitFor 30 { @(VT-Lines $log | Select-Object -Skip $before | Where-Object { $_.Contains($T_IntroStart) }).Count -gt 0 }
      $left = 40 - ((Get-Date) - $opened).TotalSeconds; if ($left -gt 0) { Start-Sleep -Seconds ([int]$left) }
      $loop = @(VT-Lines $log | Select-Object -Skip $before | Where-Object { $_.Contains($T_LoopOn) }).Count -gt 0
      VT-CloseTarget $t
      $ended = VT-WaitFor 20 { @(VT-Lines $log | Select-Object -Skip $before | Where-Object { $_.Contains($T_ShowEnd) }).Count -gt 0 }
      Start-Sleep $idle
      $script:VT_Bad = 0
      $slice = @(VT-Lines $log | Select-Object -Skip $before)
      $recs = VT-Parse $slice
      $endRec = @($recs | Where-Object { $_.L.Contains($T_ShowEnd) }) | Select-Object -First 1
      $endMB = 'NA'; $firstMB = 'NA'; $lastMB = 'NA'
      if ($endRec) {
        $endMB = VT-Priv $endRec.L
        $f = @($recs | Where-Object { $_.T -ge $endRec.T -and $_.L.Contains($T_IdleFirst) }) | Select-Object -First 1
        if ($f) { $firstMB = VT-Priv $f.L }
        $w = @($recs | Where-Object { $_.T -ge $endRec.T.AddSeconds(60) -and $_.L.Contains($T_Perf) }) | Select-Object -Last 1
        if ($w) { $lastMB = VT-Priv $w.L }
      }
      $rid = VT-RestartIds $slice
      $ours = VT-Ours $run
      $pids = if ($ours.Count) { ($ours | ForEach-Object { $_.ProcessId }) -join '/' } else { 'none' }
      $flags = @()
      if (-not $intro) { $flags += 'intro not seen' }
      if (-not $loop) { $flags += 'loop not reached in 40 s' }
      if (-not $ended) { $flags += 'show end not seen' }
      if ($flags.Count) { $broken += "cycle $i" }
      $rs = if ($rid.Count) { ', self-restart ' + ($rid -join ',') + ' (idle end belongs to the new process)' } else { '' }
      $fs = if ($flags.Count) { ' [' + ($flags -join '; ') + ']' } else { '' }
      $rows += ("  c{0}: end {1}, idle+20s {2}, idle end {3}, pid {4}{5}{6}; bad log lines {7}" -f $i, $endMB, $firstMB, $lastMB, $pids, $rs, $fs, $script:VT_Bad)
      Write-Host "cycle $i of $n done"
    }
    $null = VT-WaitFor 15 { (VT-Ours $run).Count -eq 1 }   # a handoff may be finishing: parent and child for a moment
    $lines = VT-Lines $log
    $started = VT-RestartIds $lines
    $done = @($lines | ForEach-Object { [regex]::Match($_, [regex]::Escape(((VT-Tag @(0x4EA4,0x63A5,0x0020)))) + '(\S+) ' + [regex]::Escape(((VT-Tag @(0x6210,0x529F,0xFF0C,0x65E7,0x8FDB,0x7A0B,0x9000,0x51FA))))) } | Where-Object { $_.Success } | ForEach-Object { $_.Groups[1].Value })
    $fails = @($lines | Where-Object { $_.Contains((VT-Tag @(0xFF0C,0x65E7,0x8FDB,0x7A0B,0x8BD5,0x7740,0x7EE7,0x7EED,0x5E38,0x9A7B))) -or $_.Contains((VT-Tag @(0x81EA,0x91CD,0x542F,0x5931,0x8D25))) -or $_.Contains((VT-Tag @(0x8BA9,0x4F4D,0x9000,0x51FA))) -or $_.Contains((VT-Tag @(0x91CD,0x542F,0x63A5,0x624B,0x5931,0x8D25))) }).Count
    $budget = @($lines | Where-Object { $_.Contains((VT-Tag @(0x8FD9,0x6B21,0x5148,0x4E0D,0x91CD,0x542F))) } | ForEach-Object { $_.Substring(11, 8) })
    $ours = VT-Ours $run
    $why = @()
    if ($ours.Count -ne 1) { $why += "expected 1 test process at the end, found $($ours.Count)" }
    foreach ($id in $started) { if ($done -notcontains $id) { $why += "handoff $id never finished" } }
    if ($fails) { $why += "$fails handoff failure lines" }
    if ($broken.Count) { $why += ($broken -join ', ') + ' incomplete' }
    $res = if ($why.Count) { 'FAIL (' + ($why -join '; ') + ')' } else { 'DATA' }
    $rs = if ($started.Count) { "self-restarts $($started.Count): " + ($started -join ',') } else { 'self-restart not triggered' }
    VT-Say ("cycles [{0}] folder {1}; {2}; budget refusals at: {3}" -f $res, (Split-Path $run -Leaf), $rs, ($budget -join ' '))
    foreach ($r in $rows) { VT-Say $r }
  } finally { VT-Cleanup }
}

# 3) optional, needs a person at the PC itself (not remote): while the loop plays, lock (Win+L) and sign back in, twice.
#    Each unlock should leave one line: either "picture still moving, no rebuild" or a rebuild.
function VT-Lock($sec = 240) {
  if (-not (VT-Check)) { return }
  $run = VT-NewRun 'lock'; $log = Join-Path $run 'log.txt'
  $title = 'AIBA-target-' + (Split-Path $run -Leaf)
  try {
    $t = VT-OpenTarget $title
    $p = Start-Process $VT_New -PassThru -ArgumentList "--target-title $title --play loop --exit-after $sec --fresh-config --no-auto-pause --perf-log 15 --heartbeat 30 --log-file `"$log`""
    Write-Host "The loop is playing for $sec seconds. Once it is visibly moving (about 30 s), lock the PC with Win+L, wait about 10 s,"
    Write-Host "sign back in, wait about 40 s, and do it once more. Do not touch anything else."
    $exited = $p.WaitForExit(($sec + 90) * 1000)
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    VT-CloseTarget $t
    $lines = VT-Lines $log
    $u = @($lines | Where-Object { $_.Contains('SessionUnlock') })
    $skipped = @($u | Where-Object { $_.Contains((VT-Tag @(0x4E0D,0x91CD,0x5EFA))) }).Count
    $rebuilt = @($u | Where-Object { $_.Contains($T_Rebuild) }).Count
    $remote = @($lines | Where-Object { $_.Contains('RemoteConnect') -or $_.Contains('ConsoleConnect') }).Count
    $perf = @($lines | Where-Object { $_.Contains($T_Perf) } | ForEach-Object { VT-Priv $_ })
    $res = if (-not $exited) { 'FAIL (did not exit on time)' } elseif ($skipped + $rebuilt -lt 2) { "INVALID (handling seen for $($skipped + $rebuilt) unlocks, need 2; a missing line means no handling was observed)" } else { 'DATA' }
    VT-Say ("lock [{0}] folder {1}; unlock handled: no rebuild {2}, rebuilt {3}; remote/console reconnect lines {4}; other rebuilds {5}; private MB {6}" -f $res, (Split-Path $run -Leaf), $skipped, $rebuilt, $remote, (@($lines | Where-Object { $_.Contains($T_Rebuild) }).Count - $rebuilt), ($perf -join ' '))
  } finally { VT-Cleanup }
}

Write-Host "verify2 loaded. New build: $VT_New (exists: $(Test-Path $VT_New))  Old build: $VT_Old (exists: $(Test-Path $VT_Old))"
Write-Host "Results will go to $VT_Out. Run: VT-Storm, then VT-Cycles; VT-Lock only with someone at the PC."
