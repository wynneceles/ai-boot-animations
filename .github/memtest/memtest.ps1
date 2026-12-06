# Memory test for the GPT boot animation loop background (offline, Windows PowerShell 5.1).
# Unzipped somewhere other than D:\AIBA-memtest-1206? Set it first:  $MT_Root = 'E:\AIBA-memtest-1206'
# Load:   iex (Get-Content -Raw D:\AIBA-memtest-1206\memtest.ps1)
# Run:    MemTest A ; MemTest B ; MemTest C     (optional: MemTest D)
#   A = current build (standby player replaced every 10 laps)
#   B = never replace the standby player      (--recycle-every 0)
#   C = A + WPF software rendering only       (--software-only)
#   D = A + forced GC after closing a player  (--reclaim)
# Every group: fresh process, default settings (--fresh-config), auto-pause only logged (--no-auto-pause),
# its own log file, over a maximized Notepad window showing a unique empty .txt file.
# Lock screen, screen saver, minimizing / covering Notepad still interrupt a group: it is then marked INVALID.
# Results go to <root>\result-<load time>\ : <group>-<time>.csv, <group>-<time>-log.txt, summary.txt

if (-not $MT_Root) { $MT_Root = 'D:\AIBA-memtest-1206' }
if ($MT_Interactive -eq $null) { $MT_Interactive = $true }   # CI sets $false: never wait for a key press
$MT_Exe = Join-Path $MT_Root 'build\GPTBootAnimation.exe'
$MT_Out = Join-Path $MT_Root ('result-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$MT_Inv = [Globalization.CultureInfo]::InvariantCulture

if (-not ('MT.Native' -as [type])) {
  Add-Type -Namespace MT -Name Native -MemberDefinition @'
[DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr h, uint flags);
[DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
[DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
}

function MT-F($v) { if ($v -eq $null) { return 'NA' } return ([double]$v).ToString('0.0', $MT_Inv) }
function MT-Tag([int[]]$codes) { return [string]::Concat([char[]]$codes) }   # Chinese log tags from code points: script stays ASCII

function MT-Rect($h) {
  $rc = New-Object MT.Native+RECT
  if (-not [MT.Native]::GetWindowRect($h, [ref]$rc)) { return $null }
  return ('{0}x{1}' -f ($rc.Right - $rc.Left), ($rc.Bottom - $rc.Top))
}

# GPU memory (MiB) and busiest decode / 3D engine (%) of one process; $null = could not read
function MT-Gpu($procId) {
  $r = @{ ded = $null; sh = $null; dec = $null; d3 = $null; memHits = 0; engHits = 0; decHits = 0; err = '' }
  try {
    $rows = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -OperationTimeoutSec 3 -ErrorAction Stop |
      Where-Object { $_.Name -like "pid_${procId}_*" })
    $r.memHits = $rows.Count
    if ($rows.Count -gt 0) {
      $r.ded = ($rows | Measure-Object -Property DedicatedUsage -Sum).Sum / 1MB
      $r.sh = ($rows | Measure-Object -Property SharedUsage -Sum).Sum / 1MB
    }
  } catch { $r.err += 'mem:' + $_.Exception.GetType().Name + ' ' }
  try {
    $eng = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -OperationTimeoutSec 3 -ErrorAction Stop |
      Where-Object { $_.Name -like "pid_${procId}_*" })
    $r.engHits = $eng.Count
    if ($eng.Count -gt 0) {
      $dec = @($eng | Where-Object { $_.Name -like '*engtype_VideoDecode*' })
      $d3 = @($eng | Where-Object { $_.Name -like '*engtype_3D*' })
      $r.decHits = $dec.Count
      if ($dec.Count) { $r.dec = ($dec | Measure-Object -Property UtilizationPercentage -Maximum).Maximum }
      if ($d3.Count) { $r.d3 = ($d3 | Measure-Object -Property UtilizationPercentage -Maximum).Maximum }
    }
  } catch { $r.err += 'eng:' + $_.Exception.GetType().Name + ' ' }
  return $r
}

function MT-Slope($xs, $ys) {   # least squares, MiB per minute
  $n = $xs.Count; if ($n -lt 3) { return $null }
  $mx = ($xs | Measure-Object -Average).Average; $my = ($ys | Measure-Object -Average).Average
  $num = 0.0; $den = 0.0
  for ($i = 0; $i -lt $n; $i++) { $num += ($xs[$i] - $mx) * ($ys[$i] - $my); $den += ($xs[$i] - $mx) * ($xs[$i] - $mx) }
  if ($den -eq 0) { return $null }
  return $num / $den * 60
}

function MT-MaxGap($xs) { $m = 0.0; for ($i = 1; $i -lt $xs.Count; $i++) { $d = $xs[$i] - $xs[$i - 1]; if ($d -gt $m) { $m = $d } }; return $m }

# log line -> seconds since $t0 (log lines start with "yyyy-MM-dd HH:mm:ss.fff ")
function MT-LogTime($line, $t0) {
  if ($line.Length -lt 23) { return $null }
  $d = [datetime]::MinValue
  if (-not [datetime]::TryParseExact($line.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss.fff', $MT_Inv, 'None', [ref]$d)) { return $null }
  return ($d - $t0).TotalSeconds
}

# Chinese log markers, built from code points so this file stays ASCII
$MT_T = @{
  beat = (MT-Tag @(0x5FAA,0x73AF,0x80CC,0x666F,0x8FD0,0x884C,0x4E2D))
  lap = (MT-Tag @(0x5DF2,0x5FAA,0x73AF))
  covIn = (MT-Tag @(0x5FFD,0x7565,0x81EA,0x52A8,0x6682,0x505C,0xFF08,0x88AB,0x906E,0x6321))
  covOut = (MT-Tag @(0x81EA,0x52A8,0x6682,0x505C,0x539F,0x56E0,0x6D88,0x5931,0xFF08,0x88AB,0x906E,0x6321))
  idleIn = (MT-Tag @(0x5FFD,0x7565,0x81EA,0x52A8,0x6682,0x505C,0xFF08,0x6CA1,0x4EBA))
  hidIn = (MT-Tag @(0x76EE,0x6807,0x7A97,0x53E3,0x770B,0x4E0D,0x89C1))
  hidOut = (MT-Tag @(0x76EE,0x6807,0x7A97,0x53E3,0x53C8,0x770B,0x5F97,0x89C1))
  static = (MT-Tag @(0x9759,0x6001,0x80CC,0x666F))
  recover = (MT-Tag @(0x81EA,0x52A8,0x6062,0x590D,0xFF08))
  replaced = (MT-Tag @(0x5F85,0x547D,0x64AD,0x653E,0x5668,0x6362,0x65B0))
}

# spans [start, end] (seconds since $t0) between an "enter" and an "exit" log marker; an open span runs to +infinity
function MT-Spans($lines, $t0, $enter, $exit) {
  $spans = @(); $open = $null
  foreach ($l in $lines) {
    $t = MT-LogTime $l $t0; if ($t -eq $null) { continue }
    if ($l.Contains($enter)) { if ($open -eq $null) { $open = $t } }
    elseif ($l.Contains($exit)) { if ($open -ne $null) { $spans += ,@($open, $t); $open = $null } }
  }
  if ($open -ne $null) { $spans += ,@($open, [double]::PositiveInfinity) }
  return ,$spans
}

function MT-Beats($lines, $t0) {
  $beats = @()
  foreach ($l in $lines) {
    if (-not $l.Contains($MT_T.beat)) { continue }
    $i = $l.IndexOf($MT_T.lap); if ($i -lt 0) { continue }
    $m = [regex]::Match($l.Substring($i), '\d+'); $bt = MT-LogTime $l $t0
    if ($m.Success -and $bt -ne $null) { $beats += New-Object PSObject -Property @{ t = $bt; laps = [int]$m.Value } }
  }
  return ,$beats
}

# Was the loop really playing, undisturbed, from the first fitted sample ($a) to the last ($b)?
# Returns the reasons it was not (empty = fine) plus notes.
function MT-Judge($lines, $t0, $a, $b) {
  $bad = @(); $info = @()
  $beats = MT-Beats $lines $t0
  # heartbeats inside [a, b], plus at most one just outside each end (within 20 s) as a clamp
  $in = @($beats | Where-Object { $_.t -ge $a -and $_.t -le $b })
  $pre = @($beats | Where-Object { $_.t -lt $a -and $_.t -ge $a - 20 }) | Select-Object -Last 1
  $post = @($beats | Where-Object { $_.t -gt $b -and $_.t -le $b + 20 }) | Select-Object -First 1
  $seq = @(); if ($pre) { $seq += $pre }; $seq += $in; if ($post) { $seq += $post }
  if ($seq.Count -lt 2) { $bad += "too few heartbeats around the fit window ($($seq.Count))" }
  else {
    if ($seq[0].t -gt $a + 20) { $bad += ('first heartbeat at {0} s, fit starts at {1} s' -f [int]$seq[0].t, [int]$a) }
    if ($seq[-1].t -lt $b - 20) { $bad += ('last heartbeat at {0} s, fit ends at {1} s' -f [int]$seq[-1].t, [int]$b) }
    for ($i = 1; $i -lt $seq.Count; $i++) {
      if ($seq[$i].t - $seq[$i - 1].t -gt 25) { $bad += ('no heartbeat between {0} s and {1} s' -f [int]$seq[$i - 1].t, [int]$seq[$i].t); break }
    }
    for ($i = 1; $i -lt $seq.Count; $i++) {
      if ($seq[$i].laps -le $seq[$i - 1].laps) { $bad += ('loop stalled between {0} s and {1} s (laps {2} -> {3})' -f [int]$seq[$i - 1].t, [int]$seq[$i].t, $seq[$i - 1].laps, $seq[$i].laps); break }
    }
  }
  # disturbances: any span that overlaps [a, b]
  foreach ($k in @(@('covIn', 'covOut', 'Notepad covered'), @('hidIn', 'hidOut', 'target window hidden / minimized'))) {
    foreach ($sp in (MT-Spans $lines $t0 $MT_T[$k[0]] $MT_T[$k[1]])) {
      if ($sp[0] -le $b -and $sp[1] -ge $a) { $bad += ('{0} from {1} s to {2} s' -f $k[2], [int]$sp[0], $(if ([double]::IsInfinity($sp[1])) { 'end' } else { [int]$sp[1] })); break }
    }
  }
  if (@($lines | Where-Object { $_.Contains($MT_T.static) }).Count) { $bad += 'static background was used' }
  if (@($lines | Where-Object { $_.Contains($MT_T.idleIn) }).Count) { $info += 'idle auto-pause ignored (fine)' }
  $last = $null; if ($beats.Count) { $last = $beats[-1].laps }
  return @{ bad = $bad; info = $info; laps = $last
    recover = @($lines | Where-Object { $_.Contains($MT_T.recover) }).Count
    replaced = @($lines | Where-Object { $_.Contains($MT_T.replaced) }).Count }
}

function MemTest($Group, $Seconds = 300, $Warmup = 60) {
  $extra = @{ 'A' = ''; 'B' = ' --recycle-every 0'; 'C' = ' --software-only'; 'D' = ' --reclaim' }[$Group]
  if ($extra -eq $null) { Write-Host "unknown group $Group (use A B C D)"; return }
  if (-not (Test-Path $MT_Exe)) { Write-Host "missing $MT_Exe - build first"; return }
  if (Get-Process GPTBootAnimation -ErrorAction SilentlyContinue) { Write-Host "GPTBootAnimation is already running - quit it from the tray first"; return }
  New-Item -ItemType Directory -Force $MT_Out | Out-Null
  $tag = "$Group-" + (Get-Date -Format 'HHmmss')
  $csv = Join-Path $MT_Out "$tag.csv"
  $log = Join-Path $MT_Out "$tag-log.txt"
  $txtName = "memtest-$tag.txt"
  $txt = Join-Path $MT_Out $txtName
  Set-Content $txt '' -Encoding ASCII
  'time_s,private_mib,working_mib,handles,gdi,user,gpu_dedicated_mib,gpu_shared_mib,gpu_mem_instances,video_decode_max_pct,video_decode_instances,gpu3d_max_pct,gpu_engine_instances,system_committed_mib,target_ok,errors' | Set-Content $csv -Encoding ASCII
  $status = 'OK'; $notes = @()
  $np = $null; $app = $null; $win = $null; $h = [IntPtr]::Zero; $ownNotepad = $false; $size0 = $null
  $samples = @()
  $total = $Warmup + $Seconds
  $power = [MT.Native]::SetThreadExecutionState([uint32]2147483651)   # ES_CONTINUOUS|ES_DISPLAY_REQUIRED|ES_SYSTEM_REQUIRED
  if ($power -eq 0) { $notes += 'WARNING could not stop screen-off / sleep (SetThreadExecutionState failed): keep the computer awake by hand' }
  try {
    $np = Start-Process notepad -ArgumentList "`"$txt`"" -WindowStyle Maximized -PassThru
    # find the Notepad window showing our file (Windows 11 Notepad may hand it to another process)
    for ($i = 0; $i -lt 20 -and -not $win; $i++) {
      Start-Sleep -Milliseconds 500
      $win = Get-Process notepad -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -like "*$txtName*" } | Select-Object -First 1
    }
    if (-not $win) { throw 'notepad window with the test file not found' }
    $ownNotepad = ($win.Id -eq $np.Id)
    $h = $win.MainWindowHandle
    $size0 = MT-Rect $h
    $notes += ('notepad pid {0} own={1} hwnd {2} maximized={3} size {4}' -f $win.Id, $ownNotepad, $h, [MT.Native]::IsZoomed($h), $size0)
    if (-not $size0) { throw 'cannot read the Notepad window size' }
    if (-not [MT.Native]::IsZoomed($h)) { throw 'Notepad did not open maximized' }
    [void][MT.Native]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 500
    $tries = 0
    while ([MT.Native]::GetForegroundWindow() -ne $h) {
      if (-not $MT_Interactive) { $notes += 'WARNING Notepad is not the foreground window'; break }
      if (++$tries -gt 3) { throw 'Notepad could not be brought to the front' }
      [void](Read-Host "Press Enter here, then within 5 seconds click once inside the Notepad window '$txtName'")
      Start-Sleep -Seconds 6
    }

    $t0 = Get-Date
    $app = Start-Process $MT_Exe -PassThru -ArgumentList ("--target-title `"$txtName`" --play loop --exit-after " + ($total + 15) +
      " --perf-log 30 --heartbeat 15 --fresh-config --no-auto-pause --log-file `"$log`"" + $extra)
    Write-Host "group $Group started (pid $($app.Id)), $total s. Do not touch this computer."
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $next = 5.0
    while ($sw.Elapsed.TotalSeconds -lt $total) {
      $wait = $next - $sw.Elapsed.TotalSeconds; if ($wait -gt 0) { Start-Sleep -Milliseconds ([int]($wait * 1000)) }
      while ($next -le $sw.Elapsed.TotalSeconds) { $next += 5.0 }   # skip slots already missed (slow queries)
      $app.Refresh()
      if ($app.HasExited) { $status = 'INVALID'; $notes += "app exited early at $([int]$sw.Elapsed.TotalSeconds) s (code $($app.ExitCode))"; break }
      $t = $sw.Elapsed.TotalSeconds
      if ($MT_OnSample) { & $MT_OnSample $t $h }   # self-check hook only (CI): e.g. minimize the target late in a run
      $priv = $app.PrivateMemorySize64 / 1MB
      $targetOk = [MT.Native]::IsWindow($h) -and [MT.Native]::IsWindowVisible($h) -and -not [MT.Native]::IsIconic($h) -and ((MT-Rect $h) -eq $size0)
      $g = MT-Gpu $app.Id
      $commit = $null
      try { $commit = (Get-CimInstance Win32_PerfFormattedData_PerfOS_Memory -OperationTimeoutSec 3 -ErrorAction Stop).CommittedBytes / 1MB } catch { $g.err += 'commit ' }
      $gdi = [MT.Native]::GetGuiResources($app.Handle, 0); $usr = [MT.Native]::GetGuiResources($app.Handle, 1)
      $row = @((MT-F $t), (MT-F $priv), (MT-F ($app.WorkingSet64 / 1MB)), $app.HandleCount,
        $(if ($gdi) { $gdi } else { 'NA' }), $(if ($usr) { $usr } else { 'NA' }),
        (MT-F $g.ded), (MT-F $g.sh), $g.memHits, (MT-F $g.dec), $g.decHits, (MT-F $g.d3), $g.engHits, (MT-F $commit), $targetOk, $g.err.Trim()) -join ','
      Add-Content $csv $row -Encoding ASCII
      $samples += New-Object PSObject -Property @{ t = $t; priv = $priv; gpu = $(if ($g.ded -ne $null) { $g.ded + $g.sh } else { $null }); ok = $targetOk; dec = $g.decHits }
      if ([int]$t % 30 -lt 5) { Write-Host $row }
    }
  } catch {
    $status = 'INVALID'; $notes += ('error: ' + $_.Exception.Message)
  } finally {
    if ($app -and -not $app.HasExited) { $app | Wait-Process -Timeout 40 -ErrorAction SilentlyContinue }
    if ($app -and -not $app.HasExited) { $app | Stop-Process -Force -ErrorAction SilentlyContinue; $notes += 'app had to be killed' }
    if ($ownNotepad -and [MT.Native]::IsWindow($h)) { [void][MT.Native]::PostMessage($h, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) }   # WM_CLOSE (empty file: no save prompt)
    elseif ($win -and -not $ownNotepad) { $notes += "Notepad window belongs to another Notepad process: close the tab $txtName by hand" }
    if ($power -ne 0) { [void][MT.Native]::SetThreadExecutionState([uint32]2147483648) }   # ES_CONTINUOUS: back to normal
  }

  # ---- validity, from the app's own log ----
  $lines = @(Get-Content $log -Encoding UTF8 -ErrorAction SilentlyContinue)
  $beats = @(); if ($t0) { $beats = MT-Beats $lines $t0 }
  # warm-up ends no earlier than 30 s after the video is first seen advancing
  $firstLap = $beats | Where-Object { $_.laps -ge 1 } | Select-Object -First 1
  $fitStart = $Warmup
  if ($firstLap) { $fitStart = [Math]::Max($Warmup, $firstLap.t + 30) } else { $status = 'INVALID'; $notes += 'loop never seen advancing in the log' }
  $fit = @($samples | Where-Object { $_.t -ge $fitStart })
  $xs = @($fit | ForEach-Object { $_.t }); $ps = @($fit | ForEach-Object { $_.priv })
  $recover = 0; $replaced = 0; $lastLaps = $null
  if ($t0 -and $xs.Count) {
    $j = MT-Judge $lines $t0 $xs[0] $xs[-1]
    if ($j.bad.Count) { $status = 'INVALID'; $notes += $j.bad }
    $notes += $j.info
    $recover = $j.recover; $replaced = $j.replaced; $lastLaps = $j.laps
  }
  $badTarget = @($fit | Where-Object { -not $_.ok }).Count
  if ($badTarget) { $status = 'INVALID'; $notes += "Notepad window gone / hidden / resized in $badTarget sample(s)" }
  if ($recover -and $status -eq 'OK') { $status = 'REBUILT'; $notes += "player rebuilt $recover time(s): keep as evidence, rerun this group for the slope comparison" }

  # sampling coverage
  if ($xs.Count -lt 3) { $status = 'INVALID'; $notes += "only $($xs.Count) samples after warm-up" }
  else {
    $span = $xs[-1] - $xs[0]
    if ($span -lt ($total - $fitStart) * 0.85) { $status = 'INVALID'; $notes += ('samples cover only {0} s of the fit window' -f [int]$span) }
    if ((MT-MaxGap $xs) -gt 15) { $status = 'INVALID'; $notes += ('sampling gap {0} s' -f [int](MT-MaxGap $xs)) }
  }
  $gf = @($fit | Where-Object { $_.gpu -ne $null })
  $xg = @($gf | ForEach-Object { $_.t }); $gv = @($gf | ForEach-Object { $_.gpu })
  $gpuNote = 'none'
  if ($gf.Count -ge 3) { $gpuNote = '{0} -> {1} MiB ({2} MiB/min) over {3}-{4} s, n={5}' -f (MT-F $gv[0]), (MT-F $gv[-1]), (MT-F (MT-Slope $xg $gv)), [int]$xg[0], [int]$xg[-1], $gf.Count }
  if (-not @($samples | Where-Object { $_.dec -gt 0 }).Count) { $notes += 'no VideoDecode engine instance seen for this process (cannot tell hardware vs software decode)' }

  $first = $null; $last = $null; $p0 = $null; $p1 = $null
  if ($xs.Count) { $first = $xs[0]; $last = $xs[-1]; $p0 = $ps[0]; $p1 = $ps[-1] }
  $line = '{0} [{1}] fit {2}-{3} s, n={4}: private {5} -> {6} MiB ({7} MiB/min); gpu mem {8}; laps {9}; replaced {10}; rebuilt {11}' -f
    $tag, $status, (MT-F $first), (MT-F $last), $xs.Count, (MT-F $p0), (MT-F $p1), (MT-F (MT-Slope $xs $ps)), $gpuNote,
    $(if ($lastLaps -ne $null) { $lastLaps } else { 'NA' }), $replaced, $recover
  New-Item -ItemType Directory -Force $MT_Out | Out-Null
  Add-Content (Join-Path $MT_Out 'summary.txt') $line -Encoding UTF8
  foreach ($n in $notes) { Add-Content (Join-Path $MT_Out 'summary.txt') ('    ' + $n) -Encoding UTF8 }
  Write-Host $line
  $notes | ForEach-Object { Write-Host "    $_" }
}

Write-Host "memtest loaded. Results will go to $MT_Out"
Write-Host "Run: MemTest A ; MemTest B ; MemTest C   (optional: MemTest D)"
