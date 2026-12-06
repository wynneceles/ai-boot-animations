# Verification of the GPT boot animation memory fix (offline, Windows PowerShell 5.1).
# Load:  iex (Get-Content -Raw D:\AIBA-memfix-verify-1206\verify.ps1)      (other drive: set $VT_Root first)
# Run:   VT-All            (about 20 minutes; or one by one: VT-Handoff, VT-Cycles, VT-Stall, VT-GiveUp)
# Uses its own target window (a plain white window titled AIBA-target-...), never ChatGPT, and the same
# single-instance lock as the installed GPT boot animation: quit the installed one first.
# Results: <root>\verify-<time>\summary.txt plus one log per scenario.

if (-not $VT_Root) { $VT_Root = 'D:\AIBA-memfix-verify-1206' }
if (-not $VT_Old) { $VT_Old = 'D:\AIBA-memtest-1206\build\GPTBootAnimation.exe' }   # previous build (8f4b548), for comparison
$VT_New = Join-Path $VT_Root 'build\GPTBootAnimation.exe'
$VT_Out = Join-Path $VT_Root ('verify-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$VT_Targets = @()

function VT-Tag([int[]]$c) { [string]::Concat([char[]]$c) }
function VT-Lines($log) { @(Get-Content $log -Encoding UTF8 -ErrorAction SilentlyContinue) }
function VT-Count($log, $tag) { @(VT-Lines $log | Where-Object { $_.Contains($tag) }).Count }
function VT-Say($msg) { New-Item -ItemType Directory -Force $VT_Out | Out-Null; Add-Content (Join-Path $VT_Out 'summary.txt') $msg -Encoding UTF8; Write-Host $msg }
function VT-WaitFor($sec, $cond) { $d = (Get-Date).AddSeconds($sec); while (-not (& $cond)) { if ((Get-Date) -gt $d) { return $false }; Start-Sleep -Milliseconds 500 }; return $true }
function VT-Running { @(Get-Process GPTBootAnimation -ErrorAction SilentlyContinue | Where-Object { -not $_.HasExited }) }   # an exited process can stay listed while someone holds a handle to it

# a plain maximized white window in its own hidden PowerShell process; closing = ending that process
function VT-OpenTarget($title) {
  $cmd = "Add-Type -AssemblyName System.Windows.Forms; `$f = New-Object System.Windows.Forms.Form; `$f.Text = '$title'; `$f.BackColor = 'White'; `$f.WindowState = 'Maximized'; [System.Windows.Forms.Application]::Run(`$f)"
  $p = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', $cmd
  $script:VT_Targets += $p
  Start-Sleep 2
  return $p
}
function VT-CloseTarget($p) { if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
function VT-Cleanup {
  foreach ($p in $script:VT_Targets) { VT-CloseTarget $p }
  $script:VT_Targets = @()
  VT-Running | Where-Object { $_.Path -like "$VT_Root\*" -or $_.Path -eq $VT_Old } | Stop-Process -Force -ErrorAction SilentlyContinue
}
function VT-Check {
  if (-not (Test-Path $VT_New)) { Write-Host "missing $VT_New - build first"; return $false }
  $other = @(VT-Running | Where-Object { $_.Path -notlike "$VT_Root\*" -and $_.Path -ne $VT_Old })
  if ($other.Count) { Write-Host ("the installed GPT boot animation is running (pid " + ($other.Id -join ',') + ") - quit it first"); return $false }
  return $true
}
function VT-Priv($line) { $i = $line.IndexOf((VT-Tag @(0x79C1,0x6709,0x20))); if ($i -lt 0) { return $null }; $m = [regex]::Match($line.Substring($i), '\d+'); if ($m.Success) { [int]$m.Value } else { $null } }

$VT_Resident = '--resident-test --fresh-config --no-auto-pause --heartbeat 30 --perf-log 30'

# 1) idle self-restart handoff on this machine
function VT-Handoff {
  if (-not (VT-Check)) { return }
  $log = Join-Path $VT_Out 'handoff-log.txt'; New-Item -ItemType Directory -Force $VT_Out | Out-Null
  $title = 'AIBA-target-handoff'
  $p1 = Start-Process $VT_New -PassThru -ArgumentList "$VT_Resident --target-title $title --log-file `"$log`" --restart-file `"$VT_Out\restarts.txt`" --idle-check 2 --idle-settle 5 --idle-margin -100000 --idle-cap 1 --restart-min-gap 0"
  Start-Sleep 5
  $t = VT-OpenTarget $title
  $ok = VT-WaitFor 30 { (VT-Count $log (VT-Tag @(0x5F00,0x59CB,0x64AD,0x653E,0x5F00,0x5C4F,0x52A8,0x753B))) -ge 1 }
  if (-not $ok) { VT-Say 'handoff [FAIL] intro never started on the target'; VT-Cleanup; return }
  Start-Sleep 35
  VT-CloseTarget $t
  $ok = VT-WaitFor 60 { $p1.HasExited }
  $null = VT-WaitFor 10 { @(VT-Running | Where-Object { $_.Path -like "$VT_Root\*" }).Count -eq 1 }   # the old one may linger in the process list for a moment
  $procs = @(VT-Running | Where-Object { $_.Path -like "$VT_Root\*" })
  $res = 'OK'; $why = @()
  if (-not $ok) { $res = 'FAIL'; $why += 'old process did not hand off within 60 s' }
  foreach ($k in @((VT-Tag @(0x64AD,0x653E,0x7ED3,0x675F,0xFF0C)), (VT-Tag @(0x7A7A,0x95F2,0x5185,0x5B58,0x57FA,0x7EBF)), (VT-Tag @(0x91CD,0x542F,0x81EA,0x5DF1,0xFF08,0x4EA4,0x63A5)), (VT-Tag @(0x91CD,0x542F,0x63A5,0x624B,0x6210,0x529F)), (VT-Tag @(0x6210,0x529F,0xFF0C,0x65E7,0x8FDB,0x7A0B,0x9000,0x51FA)))) { if ((VT-Count $log $k) -lt 1) { $res = 'FAIL'; $why += "missing log line $k" } }
  if (VT-Count $log (VT-Tag @(0x5931,0x8D25,0xFF1A))) { $res = 'FAIL'; $why += 'a failure was logged' }
  if ($procs.Count -ne 1) { $res = 'FAIL'; $why += "expected 1 process after handoff, found $($procs.Count)" }
  elseif ($procs[0].Id -eq $p1.Id) { $res = 'FAIL'; $why += 'same pid' }
  if ($procs.Count -eq 1) {
    $n = VT-Count $log (VT-Tag @(0x5F00,0x59CB,0x64AD,0x653E,0x5F00,0x5C4F,0x52A8,0x753B))
    $t2 = VT-OpenTarget $title
    if (-not (VT-WaitFor 30 { (VT-Count $log (VT-Tag @(0x5F00,0x59CB,0x64AD,0x653E,0x5F00,0x5C4F,0x52A8,0x753B))) -gt $n })) { $res = 'FAIL'; $why += 'new process did not play the reopened target' }
    Start-Sleep 3
    VT-CloseTarget $t2
  }
  $hand = VT-Lines $log | Where-Object { $_.Contains((VT-Tag @(0x91CD,0x542F,0x81EA,0x5DF1,0xFF08,0x4EA4,0x63A5))) -or $_.Contains((VT-Tag @(0x6210,0x529F,0xFF0C,0x65E7,0x8FDB,0x7A0B,0x9000,0x51FA))) } | ForEach-Object { $_.Substring(11, 12) }
  VT-Say ("handoff [{0}] old pid {1} -> {2}; times {3} {4}" -f $res, $p1.Id, ($procs.Id -join ','), ($hand -join ' / '), ($why -join '; '))
  VT-Cleanup
}

# 2) open / close the target several times in one resident process (restart disabled): memory after each show
function VT-Cycles($n = 6) {
  if (-not (VT-Check)) { return }
  $log = Join-Path $VT_Out 'cycles-log.txt'; New-Item -ItemType Directory -Force $VT_Out | Out-Null
  $title = 'AIBA-target-cycles'
  $p = Start-Process $VT_New -PassThru -ArgumentList "$VT_Resident --target-title $title --log-file `"$log`" --restart-file `"$VT_Out\restarts.txt`" --idle-check 5 --idle-settle 10 --idle-margin 100000 --idle-cap 100000"
  Start-Sleep 5
  for ($i = 1; $i -le $n; $i++) {
    $t = VT-OpenTarget $title
    Start-Sleep 40
    VT-CloseTarget $t
    Start-Sleep 18
    Write-Host "cycle $i done"
  }
  $ends = @(VT-Lines $log | Where-Object { $_.Contains((VT-Tag @(0x64AD,0x653E,0x7ED3,0x675F,0xFF0C))) } | ForEach-Object { VT-Priv $_ })
  $idle = @(VT-Lines $log | Where-Object { $_.Contains((VT-Tag @(0x6536,0x5DE5,0x540E,0x7A7A,0x95F2))) } | ForEach-Object { VT-Priv $_ })
  $res = if ($p.HasExited) { 'FAIL (process exited)' } elseif ($ends.Count -lt $n) { "FAIL (only $($ends.Count) shows ended)" } else { 'OK' }
  VT-Say ("cycles [{0}] private MB at show end: {1}; idle after show: {2}" -f $res, ($ends -join ' '), ($idle -join ' '))
  VT-Cleanup
}

# 3) forced stalls (player paused every 8 s, so it gets rebuilt again and again): old build vs new build
function VT-StallOne($name, $exe, $extra, $sec) {
  $log = Join-Path $VT_Out "$name-log.txt"; New-Item -ItemType Directory -Force $VT_Out | Out-Null
  $title = "AIBA-target-$name"
  $t = VT-OpenTarget $title
  $p = Start-Process $exe -PassThru -ArgumentList "--target-title $title --play loop --exit-after $sec --fresh-config --no-auto-pause --stall-test 8 --perf-log 20 --heartbeat 20 --log-file `"$log`" $extra"
  if (-not $p.WaitForExit(($sec + 60) * 1000)) { Stop-Process -Id $p.Id -Force; VT-Say "$name [FAIL] did not exit" }
  VT-CloseTarget $t
  $perf = @(VT-Lines $log | Where-Object { $_.Contains((VT-Tag @(0x6027,0x80FD,0xFF1A))) } | ForEach-Object { VT-Priv $_ })
  $reb = VT-Count $log (VT-Tag @(0x5FAA,0x73AF,0x80CC,0x666F,0x81EA,0x52A8,0x6062,0x590D,0xFF08))
  $first = if ($perf.Count) { $perf[0] } else { 'NA' }; $last = if ($perf.Count) { $perf[-1] } else { 'NA' }
  VT-Say ("{0} private MB {1} -> {2} (all: {3}); rebuilds {4}" -f $name, $first, $last, ($perf -join ' '), $reb)
}
function VT-Stall($sec = 240) {
  if (-not (VT-Check)) { return }
  if (Test-Path $VT_Old) { VT-StallOne 'stall-old' $VT_Old '' $sec } else { VT-Say "stall-old skipped (no $VT_Old)" }
  VT-StallOne 'stall-new' $VT_New '--rebuild-give-up 1000' $sec
  VT-Cleanup
}

# 4) new build gives up after repeated failed rebuilds and stays on the last intro frame
function VT-GiveUp {
  if (-not (VT-Check)) { return }
  $log = Join-Path $VT_Out 'giveup-log.txt'; New-Item -ItemType Directory -Force $VT_Out | Out-Null
  $title = 'AIBA-target-giveup'
  $t = VT-OpenTarget $title
  $p = Start-Process $VT_New -PassThru -ArgumentList "--target-title $title --play loop --exit-after 120 --fresh-config --no-auto-pause --stall-test 4 --rebuild-give-up 3 --perf-log 15 --heartbeat 15 --log-file `"$log`""
  if (-not $p.WaitForExit(180000)) { Stop-Process -Id $p.Id -Force }
  VT-CloseTarget $t
  $perf = @(VT-Lines $log | Where-Object { $_.Contains((VT-Tag @(0x6027,0x80FD,0xFF1A))) } | ForEach-Object { VT-Priv $_ })
  $res = if ((VT-Count $log (VT-Tag @(0x81EA,0x6108,0x90FD,0x6CA1,0x7A33,0x4F4F))) -ge 1 -and (VT-Count $log (VT-Tag @(0x9759,0x6001,0x80CC,0x666F,0xFF1A,0x505C,0x5728,0x5F00,0x5C4F,0x6700,0x540E,0x4E00,0x5E27))) -ge 1) { 'OK' } else { 'FAIL' }
  VT-Say ("giveup [{0}] rebuilds {1}; private MB {2}" -f $res, (VT-Count $log (VT-Tag @(0x5FAA,0x73AF,0x80CC,0x666F,0x81EA,0x52A8,0x6062,0x590D,0xFF08))), ($perf -join ' '))
  VT-Cleanup
}

function VT-All { VT-Handoff; VT-Cycles; VT-Stall; VT-GiveUp; Write-Host "done. Results: $VT_Out" }

Write-Host "verify loaded. New build: $VT_New  Old build: $VT_Old (exists: $(Test-Path $VT_Old))"
Write-Host "Results will go to $VT_Out. Run: VT-All"
