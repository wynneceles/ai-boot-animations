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
# Cleanup only stops processes this script started itself (checked by PID, start time and exact path; test builds also by
# their exact --log-file of this run, including the child of a self-restart). Anything else is only listed for a person
# to check: the installed app is never touched. If the process list cannot be read, nothing runs.

if (-not $VT_Root) { $VT_Root = 'D:\AIBA-memfix-verify2-1206' }
if (-not $VT_Old) { $VT_Old = 'D:\AIBA-memtest-1206\build\GPTBootAnimation.exe' }   # previous build (8f4b548), for comparison
$VT_Root = $VT_Root.TrimEnd('\')
$VT_New = Join-Path $VT_Root 'build\GPTBootAnimation.exe'
$VT_Out = Join-Path $VT_Root ('verify2-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))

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

function VT-Procs { @(Get-CimInstance Win32_Process -Filter "Name='GPTBootAnimation.exe'" -ErrorAction Stop) }
# the child of a self-restart gets the arguments rebuilt by the app, which drops the quotes around a path without spaces:
# accept --log-file <path> with or without quotes, followed by a space or the end
function VT-LogMatch($cmd, $log) { if (-not $cmd) { return $false }; return [regex]::IsMatch($cmd, '(^|\s)--log-file\s+"?' + [regex]::Escape($log) + '"?(\s|$)', 'IgnoreCase') }
function VT-Ours($log) { @(VT-Procs | Where-Object { VT-LogMatch $_.CommandLine $log }) }
function VT-Num($v) { if ($v -eq $null -or "$v" -eq '') { 'NA' } else { $v } }

# processes started by this script: PID + start time + exact path (+ exact --log-file for test builds)
$script:VT_Track = @()
function VT-Track($p, $path, $log) {
  if (-not $p) { return }
  $st = $null; try { $st = $p.StartTime } catch { }
  $script:VT_Track += New-Object psobject -Property @{ Id = $p.Id; Start = $st; Path = $path; Log = $log }
}
function VT-TrackId($id, $path, $log) { if (@($script:VT_Track | Where-Object { $_.Id -eq $id }).Count) { return }; VT-Track (Get-Process -Id $id -ErrorAction SilentlyContinue) $path $log }
function VT-Live($t) {
  $p = Get-Process -Id $t.Id -ErrorAction SilentlyContinue
  if (-not $p -or $p.HasExited) { return $null }
  try { if ($t.Start -eq $null -or $p.StartTime -ne $t.Start) { return $null } } catch { return $null }
  try { if (-not $t.Path -or $p.Path -ne $t.Path) { return $null } } catch { return $null }
  if ($t.Log) {
    $c = Get-CimInstance Win32_Process -Filter "ProcessId=$($t.Id)" -ErrorAction SilentlyContinue
    if (-not $c -or -not (VT-LogMatch $c.CommandLine $t.Log)) { return $null }
  }
  return $p
}
function VT-Cleanup {
  foreach ($t in $script:VT_Track) { $p = VT-Live $t; if ($p) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
  $script:VT_Track = @()
  Start-Sleep 1
  try { $left = VT-Procs } catch { Write-Host "could not read the process list: $($_.Exception.Message)"; return }
  foreach ($q in $left) { Write-Host ("still running, not started by this call - check by hand: pid {0} {1} {2}" -f $q.ProcessId, $q.ExecutablePath, $q.CommandLine) }
}
function VT-Check {
  if (-not (Test-Path $VT_New)) { Write-Host "missing $VT_New - build first"; return $false }
  try { $all = VT-Procs } catch { Write-Host "could not read the process list ($($_.Exception.Message)) - not starting"; return $false }
  if ($all.Count) {
    foreach ($q in $all) { Write-Host ("GPTBootAnimation already running: pid {0} {1} {2}" -f $q.ProcessId, $q.ExecutablePath, $q.CommandLine) }
    Write-Host 'quit it first (the installed one as in the instructions; a test leftover by its PID after checking the path) - not starting'
    return $false
  }
  return $true
}
function VT-Start($exe, $argline, $log) { $p = Start-Process $exe -PassThru -ArgumentList $argline; $null = $p.Handle; VT-Track $p $exe $log; return $p }
function VT-Exit($p) { try { $p.ExitCode } catch { $null } }

# a plain maximized white window in its own hidden PowerShell process; closing = ending that process
function VT-OpenTarget($title) {
  $cmd = "Add-Type -AssemblyName System.Windows.Forms; `$f = New-Object System.Windows.Forms.Form; `$f.Text = '$title'; `$f.BackColor = 'White'; `$f.WindowState = 'Maximized'; [System.Windows.Forms.Application]::Run(`$f)"
  $p = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', $cmd
  $path = $null; try { $path = $p.Path } catch { }
  if (-not $path) { Start-Sleep -Milliseconds 300; try { $path = $p.Path } catch { } }
  VT-Track $p $path $null
  Start-Sleep 2
  return $p
}
function VT-CloseTarget($p) { if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }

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
$T_NewPid = (VT-Tag @(0xFF0C,0x65B0,0x8FDB,0x7A0B,0x0020,0x0070,0x0069,0x0064,0x003D))
$T_Beat = (VT-Tag @(0x5FAA,0x73AF,0x80CC,0x666F,0x8FD0,0x884C,0x4E2D,0xFF1A,0x5DF2,0x5FAA,0x73AF,0x0020))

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
  $p = VT-Start $exe "--target-title $title --play loop --exit-after $sec --fresh-config --no-auto-pause --stall-test 4 --perf-log 20 --heartbeat 60 --log-file `"$log`" $extra" $log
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
  $code = VT-Exit $p
  if ($exited -and $code -ne 0) { $why += "exit code $(VT-Num $code)" }
  if ($dur -lt $sec * 0.9) { $why += "ended after $dur s of $sec s" }
  if ($reb.Count -lt $floor) { $why += "only $($reb.Count) rebuilds, need $floor" }
  if ($settled.Count -lt 3 -or $gaps.Count -lt 2) { $why += "settled samples $($settled.Count) over $($gaps.Count) rebuild gaps (need 3 over 2): raw curve only, no settled comparison" }
  $res = if (-not $exited) { 'FAIL (did not exit on time)' } elseif ($why.Count) { 'INVALID (' + ($why -join '; ') + ')' } else { 'DATA' }
  VT-Say ("{0} [{1}] folder {2}; exit code {8}; rebuilds {3}; baseline private MB: {4}; settled (rebuild#:MB@time): {5}; raw: {6}; bad log lines {7}" -f $name, $res, (Split-Path $run -Leaf), $reb.Count, ($base -join ' '), ($settled -join ' '), ($raw -join ' '), $script:VT_Bad, (VT-Num $code))
}
function VT-Storm($min = 15) {
  if (-not (VT-Check)) { return }
  try {
    if (Test-Path $VT_Old) { VT-StormOne 'storm-old' $VT_Old '' $min } else { VT-Say "storm-old [INVALID] old build not found at $VT_Old" }
    VT-StormOne 'storm-new' $VT_New '--rebuild-give-up 1000' $min
  } finally { VT-Cleanup }
}

# self-restart requests: id, new pid, old pid (from the child's --restart-after in the same line)
function VT-Restarts($lines) {
  @($lines | ForEach-Object {
    $m = [regex]::Match($_, [regex]::Escape($T_RestartAt) + '(\S+?)' + [regex]::Escape($T_NewPid) + '(\d+)')
    if ($m.Success) {
      $o = [regex]::Match($_, '--restart-after (\d+)')
      New-Object psobject -Property @{ Id = $m.Groups[1].Value; New = [int]$m.Groups[2].Value; Old = $(if ($o.Success) { [int]$o.Groups[1].Value } else { 0 }) }
    }
  })
}
function VT-Finished($lines) { @($lines | ForEach-Object { [regex]::Match($_, [regex]::Escape(((VT-Tag @(0x4EA4,0x63A5,0x0020)))) + '(\S+) ' + [regex]::Escape(((VT-Tag @(0x6210,0x529F,0xFF0C,0x65E7,0x8FDB,0x7A0B,0x9000,0x51FA))))) } | Where-Object { $_.Success } | ForEach-Object { $_.Groups[1].Value }) }
function VT-Running1($id) { $p = Get-Process -Id $id -ErrorAction SilentlyContinue; return ($p -and -not $p.HasExited) }

# 2) one resident process, default idle thresholds (baseline + 200 MB, 3 checks 10 s apart, at most 3 restarts an hour,
#    600 s apart), restart record in this run's folder. Each cycle: open the target, wait for the intro, require at least
#    one real loop lap (heartbeat every 5 s) before closing at 40 s, wait for the show end, then stay idle. The idle-end
#    value is read from the one test process running at that moment, with its PID and start time.
#    A self-restart is allowed and is checked handoff by handoff.
function VT-Cycles($n = 10, $idle = 90, $extra = '') {
  if (-not (VT-Check)) { return }
  $run = VT-NewRun 'cycles'; $log = Join-Path $run 'log.txt'
  $title = 'AIBA-target-' + (Split-Path $run -Leaf)
  $rows = @(); $broken = @()
  try {
    $null = VT-Start $VT_New "--resident-test --fresh-config --no-auto-pause --heartbeat 5 --perf-log 10 --target-title $title --log-file `"$log`" --restart-file `"$run\restarts.txt`" $extra" $log
    Start-Sleep 5
    for ($i = 1; $i -le $n; $i++) {
      $before = (VT-Lines $log).Count
      $opened = Get-Date
      $t = VT-OpenTarget $title
      $intro = VT-WaitFor 30 { @(VT-Lines $log | Select-Object -Skip $before | Where-Object { $_.Contains($T_IntroStart) }).Count -gt 0 }
      $left = 40 - ((Get-Date) - $opened).TotalSeconds; if ($left -gt 0) { Start-Sleep -Seconds ([int]$left) }
      $laps = 0
      foreach ($l in @(VT-Lines $log | Select-Object -Skip $before | Where-Object { $_.Contains($T_Beat) })) { $m = [regex]::Match($l.Substring($l.IndexOf($T_Beat) + $T_Beat.Length), '^\d+'); if ($m.Success -and [int]$m.Value -gt $laps) { $laps = [int]$m.Value } }
      VT-CloseTarget $t
      $ended = VT-WaitFor 20 { @(VT-Lines $log | Select-Object -Skip $before | Where-Object { $_.Contains($T_ShowEnd) }).Count -gt 0 }
      Start-Sleep $idle
      # idle end: read straight from the one test process running now (a log line carries no PID)
      $ours = @(VT-Ours $log)
      $lastMB = 'NA'; $who = 'none'
      if ($ours.Count -eq 1) {
        $gp = Get-Process -Id $ours[0].ProcessId -ErrorAction SilentlyContinue
        if ($gp -and -not $gp.HasExited) { $lastMB = [int]($gp.PrivateMemorySize64 / 1MB); $who = "$($gp.Id) (started $($gp.StartTime.ToString('HH:mm:ss')), read $((Get-Date).ToString('HH:mm:ss')))" }
      } elseif ($ours.Count -gt 1) { $who = (($ours | ForEach-Object { $_.ProcessId }) -join '/') + ' (more than one)' }
      $script:VT_Bad = 0
      $slice = @(VT-Lines $log | Select-Object -Skip $before)
      $recs = VT-Parse $slice
      $endRec = @($recs | Where-Object { $_.L.Contains($T_ShowEnd) }) | Select-Object -First 1
      $endMB = 'NA'; $firstMB = 'NA'
      if ($endRec) {
        $endMB = VT-Num (VT-Priv $endRec.L)
        $f = @($recs | Where-Object { $_.T -ge $endRec.T -and $_.L.Contains($T_IdleFirst) }) | Select-Object -First 1
        if ($f) { $firstMB = VT-Num (VT-Priv $f.L) }
      }
      $rq = @(VT-Restarts $slice)
      $fin = VT-Finished (VT-Lines $log)
      foreach ($r in $rq) { VT-TrackId $r.New $VT_New $log }
      $flags = @()
      if (-not $intro) { $flags += 'intro not seen' }
      if ($laps -lt 1) { $flags += 'no loop lap completed in 40 s' }
      if (-not $ended) { $flags += 'show end not seen' }
      foreach ($v in @($endMB, $firstMB, $lastMB)) { if ("$v" -eq 'NA') { $flags += 'missing value'; break } }
      if ($flags.Count) { $broken += "cycle $i" }
      $rs = ($rq | ForEach-Object { ", self-restart {0} (pid {1} -> {2}, {3})" -f $_.Id, $_.Old, $_.New, $(if ($fin -contains $_.Id) { 'finished' } else { 'NOT finished' }) }) -join ''
      $fs = if ($flags.Count) { ' [' + ($flags -join '; ') + ']' } else { '' }
      $rows += ("  c{0}: end {1}, idle+20s {2}, idle end {3}, laps {4}, idle end read from pid {5}{6}{7}; bad log lines {8}" -f $i, $endMB, $firstMB, $lastMB, $laps, $who, $rs, $fs, $script:VT_Bad)
      Write-Host "cycle $i of $n done"
    }
    # a handoff may still be finishing: wait until every requested one finished, its old PID is gone and only the newest child runs
    $settle = {
      $script:c_lines = VT-Lines $log; $script:c_rq = @(VT-Restarts $script:c_lines); $script:c_fin = VT-Finished $script:c_lines; $script:c_ours = @(VT-Ours $log)
      foreach ($r in $script:c_rq) { if ($script:c_fin -notcontains $r.Id) { return $false }; if ($r.Old -and (VT-Running1 $r.Old)) { return $false } }
      if ($script:c_ours.Count -ne 1) { return $false }
      if ($script:c_rq.Count -and $script:c_ours[0].ProcessId -ne $script:c_rq[-1].New) { return $false }
      return $true
    }
    $null = VT-WaitFor 20 $settle
    $null = & $settle
    $lines = $script:c_lines; $rq = $script:c_rq; $fin = $script:c_fin; $ours = $script:c_ours
    foreach ($r in $rq) { VT-TrackId $r.New $VT_New $log }
    $fails = @($lines | Where-Object { $_.Contains((VT-Tag @(0xFF0C,0x65E7,0x8FDB,0x7A0B,0x8BD5,0x7740,0x7EE7,0x7EED,0x5E38,0x9A7B))) -or $_.Contains((VT-Tag @(0x81EA,0x91CD,0x542F,0x5931,0x8D25))) -or $_.Contains((VT-Tag @(0x8BA9,0x4F4D,0x9000,0x51FA))) -or $_.Contains((VT-Tag @(0x91CD,0x542F,0x63A5,0x624B,0x5931,0x8D25))) }).Count
    $budget = @($lines | Where-Object { $_.Contains((VT-Tag @(0x8FD9,0x6B21,0x5148,0x4E0D,0x91CD,0x542F))) } | ForEach-Object { $_.Substring(11, 8) })
    $why = @()
    if ($ours.Count -ne 1) { $why += "expected 1 test process at the end, found $($ours.Count)" }
    foreach ($r in $rq) {
      if ($fin -notcontains $r.Id) { $why += "handoff $($r.Id) never finished" }
      if ($r.Old -and (VT-Running1 $r.Old)) { $why += "old pid $($r.Old) of handoff $($r.Id) still running" }
    }
    if ($rq.Count -and $ours.Count -eq 1 -and $ours[0].ProcessId -ne $rq[-1].New) { $why += "running pid $($ours[0].ProcessId) is not the newest handoff child $($rq[-1].New)" }
    if ($fails) { $why += "$fails handoff failure lines" }
    if ($broken.Count) { $why += ($broken -join ', ') + ' incomplete' }
    $res = if ($why.Count) { 'FAIL (' + ($why -join '; ') + ')' } else { 'DATA' }
    $rs = if ($rq.Count) { "self-restarts $($rq.Count): " + (($rq | ForEach-Object { $_.Id }) -join ',') } else { 'self-restart not triggered' }
    $fp = if ($ours.Count -eq 1) { $ours[0].ProcessId } else { 'NA' }
    VT-Say ("cycles [{0}] folder {1}; {2}; final pid {3}; budget refusals at: {4}" -f $res, (Split-Path $run -Leaf), $rs, $fp, ($budget -join ' '))
    foreach ($r in $rows) { VT-Say $r }
  } finally { foreach ($r in @(VT-Restarts (VT-Lines $log))) { VT-TrackId $r.New $VT_New $log }; VT-Cleanup }
}

# 3) optional, needs a person at the PC itself (not remote): while the loop plays, lock (Win+L) and sign back in, twice.
#    Each unlock should leave one line: either "picture still moving, no rebuild" or a rebuild.
function VT-Lock($sec = 240) {
  if (-not (VT-Check)) { return }
  $run = VT-NewRun 'lock'; $log = Join-Path $run 'log.txt'
  $title = 'AIBA-target-' + (Split-Path $run -Leaf)
  try {
    $t = VT-OpenTarget $title
    $p = VT-Start $VT_New "--target-title $title --play loop --exit-after $sec --fresh-config --no-auto-pause --perf-log 15 --heartbeat 30 --log-file `"$log`"" $log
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
    $code = VT-Exit $p
    $res = if (-not $exited) { 'FAIL (did not exit on time)' } elseif ($code -ne 0) { "FAIL (exit code $(VT-Num $code))" } elseif ($skipped + $rebuilt -lt 2) { "INVALID (handling seen for $($skipped + $rebuilt) unlocks, need 2; a missing line means no handling was observed)" } else { 'DATA' }
    VT-Say ("lock [{0}] folder {1}; unlock handled: no rebuild {2}, rebuilt {3}; remote/console reconnect lines {4}; other rebuilds {5}; private MB {6}" -f $res, (Split-Path $run -Leaf), $skipped, $rebuilt, $remote, (@($lines | Where-Object { $_.Contains($T_Rebuild) }).Count - $rebuilt), ($perf -join ' '))
  } finally { VT-Cleanup }
}

Write-Host "verify2 loaded. New build: $VT_New (exists: $(Test-Path $VT_New))  Old build: $VT_Old (exists: $(Test-Path $VT_Old))"
Write-Host "Results will go to $VT_Out. Run: VT-Storm, then VT-Cycles; VT-Lock only with someone at the PC."
