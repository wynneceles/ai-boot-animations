# Round 2 verification of the GPT boot animation memory fix (offline, Windows PowerShell 5.1).
# Load:  iex (Get-Content -Raw D:\AIBA-memfix-verify2-1206\verify2.ps1)      (other drive: set $VT_Root first)
# Run:   VT-Storm   (old vs new build under a long rebuild storm, about 32 minutes)
#        VT-Cycles  (open / close the target 10 times at default idle thresholds, about 23 minutes)
#        VT-Lock    (optional: lock and unlock the PC twice by hand while the loop plays, about 4 minutes)
# Uses its own target window (a plain white window titled AIBA-target-...), never ChatGPT, and the same
# single-instance lock as the installed GPT boot animation: quit the installed one first.
# Results: <root>\verify2-<time>\summary.txt plus one log per scenario.
# Result tags: [DATA] = measurements only (read the numbers), [INVALID] = the scenario did not happen as designed
# (rerun it), [FAIL] = something broke.

if (-not $VT_Root) { $VT_Root = 'D:\AIBA-memfix-verify2-1206' }
if (-not $VT_Old) { $VT_Old = 'D:\AIBA-memtest-1206\build\GPTBootAnimation.exe' }   # previous build (8f4b548), for comparison
$VT_New = Join-Path $VT_Root 'build\GPTBootAnimation.exe'
$VT_Out = Join-Path $VT_Root ('verify2-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$VT_Targets = @()

function VT-Tag([int[]]$c) { [string]::Concat([char[]]$c) }
function VT-Lines($log) { @(Get-Content $log -Encoding UTF8 -ErrorAction SilentlyContinue) }
function VT-Count($log, $tag) { @(VT-Lines $log | Where-Object { $_.Contains($tag) }).Count }
function VT-Say($msg) { New-Item -ItemType Directory -Force $VT_Out | Out-Null; Add-Content (Join-Path $VT_Out 'summary.txt') $msg -Encoding UTF8; Write-Host $msg }
function VT-Running { @(Get-Process GPTBootAnimation -ErrorAction SilentlyContinue | Where-Object { -not $_.HasExited }) }   # an exited process can stay listed while someone holds a handle to it
function VT-Mine { @(VT-Running | Where-Object { $_.Path -like "$VT_Root\*" }) }
function VT-Time($line) { try { [datetime]::ParseExact($line.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss.fff', [Globalization.CultureInfo]::InvariantCulture) } catch { $null } }
function VT-Priv($line) { $i = $line.IndexOf((VT-Tag @(0x79C1,0x6709,0x0020))); if ($i -lt 0) { return $null }; $m = [regex]::Match($line.Substring($i), '\d+'); if ($m.Success) { [int]$m.Value } else { $null } }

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
  if (@(VT-Running).Count) { Write-Host 'a test build is still running from an earlier step - cleaning it up'; VT-Cleanup; Start-Sleep 2 }
  return $true
}

$T_Rebuild = (VT-Tag @(0x5FAA,0x73AF,0x80CC,0x666F,0x81EA,0x52A8,0x6062,0x590D,0xFF08))
$T_Perf = (VT-Tag @(0x6027,0x80FD,0xFF1A))
$T_ShowEnd = (VT-Tag @(0x64AD,0x653E,0x7ED3,0x675F,0xFF0C))
$T_IdleFirst = (VT-Tag @(0x6536,0x5DE5,0x540E,0x7A7A,0x95F2,0xFF1A))

# 1) long rebuild storm: the playing loop player is paused every 4 s, so the self-heal rebuilds it again and again
#    (round 1 used 8 s, which the double buffer mostly absorbed). Old build vs new build with give-up disabled.
#    "settled" samples are taken at least 20 s after the latest rebuild, so the short spike of a fresh rebuild is left out.
function VT-StormOne($name, $exe, $extra, $min) {
  $sec = [int]($min * 60)
  $log = Join-Path $VT_Out "$name-log.txt"; New-Item -ItemType Directory -Force $VT_Out | Out-Null
  $title = "AIBA-target-$name"
  $t = VT-OpenTarget $title
  Write-Host "$name running for $min minutes..."
  $p = Start-Process $exe -PassThru -ArgumentList "--target-title $title --play loop --exit-after $sec --fresh-config --no-auto-pause --stall-test 4 --perf-log 20 --heartbeat 60 --log-file `"$log`" $extra"
  $exited = $p.WaitForExit(($sec + 90) * 1000)
  if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
  VT-CloseTarget $t
  $lines = VT-Lines $log
  $rebT = @($lines | Where-Object { $_.Contains($T_Rebuild) } | ForEach-Object { VT-Time $_ })
  $all = @(); $settled = @()
  foreach ($l in @($lines | Where-Object { $_.Contains($T_Perf) })) {
    $v = VT-Priv $l; $tl = VT-Time $l
    if ($v -eq $null -or $tl -eq $null) { continue }
    $all += $v
    $prev = @($rebT | Where-Object { $_ -le $tl }) | Select-Object -Last 1
    if (-not $prev -or ($tl - $prev).TotalSeconds -ge 20) { $settled += $v }
  }
  $floor = [math]::Max(3, [int]($min * 0.6))
  $res = if (-not $exited) { 'FAIL (did not exit on time)' } elseif ($rebT.Count -lt $floor) { "INVALID (only $($rebT.Count) rebuilds, need $floor)" } else { 'DATA' }
  $f = if ($settled.Count) { $settled[0] } else { 'NA' }; $z = if ($settled.Count) { $settled[-1] } else { 'NA' }
  $mx = if ($settled.Count) { ($settled | Measure-Object -Maximum).Maximum } else { 'NA' }
  VT-Say ("{0} [{1}] rebuilds {2}; settled private MB first {3} last {4} max {5}; settled: {6}; all: {7}" -f $name, $res, $rebT.Count, $f, $z, $mx, ($settled -join ' '), ($all -join ' '))
}
function VT-Storm($min = 15) {
  if (-not (VT-Check)) { return }
  if (Test-Path $VT_Old) { VT-StormOne 'storm-old' $VT_Old '' $min } else { VT-Say "storm-old [INVALID] old build not found at $VT_Old" }
  VT-StormOne 'storm-new' $VT_New '--rebuild-give-up 1000' $min
  VT-Cleanup
}

# 2) one resident process, default idle thresholds (baseline + 200 MB, 3 checks 10 s apart, at most 3 restarts an hour,
#    600 s apart), restart record in a test file. Target open 40 s, then idle. A self-restart is allowed here.
function VT-Cycles($n = 10, $idle = 90) {
  if (-not (VT-Check)) { return }
  $log = Join-Path $VT_Out 'cycles-log.txt'; New-Item -ItemType Directory -Force $VT_Out | Out-Null
  $title = 'AIBA-target-cycles'
  $null = Start-Process $VT_New -PassThru -ArgumentList "--resident-test --fresh-config --no-auto-pause --heartbeat 60 --perf-log 10 --target-title $title --log-file `"$log`" --restart-file `"$VT_Out\restarts-cycles.txt`""
  Start-Sleep 5
  $marks = @()
  for ($i = 1; $i -le $n; $i++) {
    $t = VT-OpenTarget $title
    Start-Sleep 40
    $closedAt = Get-Date
    VT-CloseTarget $t
    Start-Sleep $idle
    $marks += , @($closedAt, (Get-Date))
    Write-Host "cycle $i of $n done"
  }
  $lines = VT-Lines $log
  $ends = @($lines | Where-Object { $_.Contains($T_ShowEnd) } | ForEach-Object { VT-Priv $_ })
  $first = @($lines | Where-Object { $_.Contains($T_IdleFirst) } | ForEach-Object { VT-Priv $_ })
  $perf = @($lines | Where-Object { $_.Contains($T_Perf) })
  $idleEnd = @()
  foreach ($m in $marks) {
    $in = @($perf | Where-Object { $tl = VT-Time $_; $tl -ne $null -and $tl -ge $m[0].AddSeconds(60) -and $tl -le $m[1] })
    $v = if ($in.Count) { VT-Priv $in[-1] } else { 'NA' }; $idleEnd += $v
  }
  $restarts = VT-Count $log (VT-Tag @(0xFF0C,0x91CD,0x542F,0x81EA,0x5DF1,0xFF08,0x4EA4,0x63A5,0x0020))
  $handoffOk = VT-Count $log (VT-Tag @(0x6210,0x529F,0xFF0C,0x65E7,0x8FDB,0x7A0B,0x9000,0x51FA))
  $fails = (VT-Count $log (VT-Tag @(0xFF0C,0x65E7,0x8FDB,0x7A0B,0x8BD5,0x7740,0x7EE7,0x7EED,0x5E38,0x9A7B))) + (VT-Count $log (VT-Tag @(0x81EA,0x91CD,0x542F,0x5931,0x8D25))) + (VT-Count $log (VT-Tag @(0x8BA9,0x4F4D,0x9000,0x51FA)))
  $budget = @($lines | Where-Object { $_.Contains((VT-Tag @(0x8FD9,0x6B21,0x5148,0x4E0D,0x91CD,0x542F))) } | ForEach-Object { $_.Substring(11, 8) })
  $alive = @(VT-Mine).Count
  $why = @()
  if ($alive -ne 1) { $why += "expected 1 test process at the end, found $alive" }
  if ($fails) { $why += "$fails handoff failure lines" }
  if ($ends.Count -lt $n) { $why += "only $($ends.Count) of $n shows ended" }
  if ($handoffOk -lt $restarts) { $why += "$restarts restarts but $handoffOk finished handoffs" }
  $res = if ($why.Count) { 'FAIL (' + ($why -join '; ') + ')' } else { 'DATA' }
  VT-Say ("cycles [{0}] private MB at show end: {1}; idle +20s: {2}; idle end: {3}; self-restarts {4} (finished {5}); budget refusals at: {6}" -f $res, ($ends -join ' '), ($first -join ' '), ($idleEnd -join ' '), $restarts, $handoffOk, ($budget -join ' '))
  VT-Cleanup
}

# 3) optional, needs a person: while the loop plays, lock the PC (Win+L) and sign back in, twice.
#    The new build should see each unlock and, if the picture is still moving, skip the rebuild.
function VT-Lock($sec = 240) {
  if (-not (VT-Check)) { return }
  $log = Join-Path $VT_Out 'lock-log.txt'; New-Item -ItemType Directory -Force $VT_Out | Out-Null
  $title = 'AIBA-target-lock'
  $t = VT-OpenTarget $title
  $p = Start-Process $VT_New -PassThru -ArgumentList "--target-title $title --play loop --exit-after $sec --fresh-config --no-auto-pause --perf-log 15 --heartbeat 30 --log-file `"$log`""
  Write-Host "The loop is playing for $sec seconds. Starting in about 30 seconds from now, lock the PC with Win+L, wait about 10 seconds,"
  Write-Host "sign back in, wait about 40 seconds, and do it once more. Do not touch anything else."
  $exited = $p.WaitForExit(($sec + 90) * 1000)
  if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
  VT-CloseTarget $t
  $lines = VT-Lines $log
  $unlock = @($lines | Where-Object { $_.Contains((VT-Tag @(0x89E3,0x9501))) })
  $skipped = @($unlock | Where-Object { $_.Contains((VT-Tag @(0x4E0D,0x91CD,0x5EFA))) }).Count
  $rebuilt = @($unlock | Where-Object { $_.Contains($T_Rebuild) }).Count
  $perf = @($lines | Where-Object { $_.Contains($T_Perf) } | ForEach-Object { VT-Priv $_ })
  $res = if (-not $exited) { 'FAIL (did not exit on time)' } elseif ($skipped + $rebuilt -lt 1) { 'INVALID (no unlock was seen)' } else { 'DATA' }
  VT-Say ("lock [{0}] unlock handling: skipped {1}, rebuilt {2}; other rebuilds {3}; private MB {4}" -f $res, $skipped, $rebuilt, (@($lines | Where-Object { $_.Contains($T_Rebuild) }).Count - $rebuilt), ($perf -join ' '))
  VT-Cleanup
}

Write-Host "verify2 loaded. New build: $VT_New (exists: $(Test-Path $VT_New))  Old build: $VT_Old (exists: $(Test-Path $VT_Old))"
Write-Host "Results will go to $VT_Out. Run: VT-Storm, then VT-Cycles; VT-Lock only with someone at the PC."
