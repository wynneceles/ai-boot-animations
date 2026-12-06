# Memory test for the GPT boot animation loop background (offline, Windows PowerShell 5.1).
# Unzipped somewhere other than D:\AIBA-memtest-1206? Set it first:  $MT_Root = 'E:\AIBA-memtest-1206'
# Load:   iex (Get-Content -Raw D:\AIBA-memtest-1206\memtest.ps1)
# Run:    MemTest A ; MemTest B ; MemTest C     (optional: MemTest D)
#   A = current build (standby player replaced every 10 laps)
#   B = never replace the standby player      (--recycle-every 0)
#   C = A + WPF software rendering only       (--software-only)
#   D = A + forced GC after closing a player  (--reclaim)
# Every group: fresh process, default settings (--fresh-config), auto-pause disabled (--no-auto-pause),
# its own log file, over a Notepad window showing a unique empty .txt file.
# Results go to <root>\result-<load time>\ : <group>-<time>.csv, <group>-<time>-log.txt, summary.txt

if (-not $MT_Root) { $MT_Root = 'D:\AIBA-memtest-1206' }
$MT_Exe = Join-Path $MT_Root 'build\GPTBootAnimation.exe'
$MT_Out = Join-Path $MT_Root ('result-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$MT_Inv = [Globalization.CultureInfo]::InvariantCulture

if (-not ('MT.Native' -as [type])) {
  Add-Type -Namespace MT -Name Native -MemberDefinition @'
[DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr h, uint flags);
[DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
}

function MT-F($v) { if ($v -eq $null) { return 'NA' } return ([double]$v).ToString('0.0', $MT_Inv) }

# GPU memory (MiB) and busiest decode / 3D engine (%) of one process; $null = could not read
function MT-Gpu($procId) {
  $r = @{ ded = $null; sh = $null; dec = $null; d3 = $null; memHits = 0; engHits = 0; err = '' }
  try {
    $rows = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -ErrorAction Stop |
      Where-Object { $_.Name -like "pid_${procId}_*" })
    $r.memHits = $rows.Count
    if ($rows.Count -gt 0) {
      $r.ded = ($rows | Measure-Object -Property DedicatedUsage -Sum).Sum / 1MB
      $r.sh = ($rows | Measure-Object -Property SharedUsage -Sum).Sum / 1MB
    }
  } catch { $r.err += 'mem:' + $_.Exception.GetType().Name + ' ' }
  try {
    $eng = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -ErrorAction Stop |
      Where-Object { $_.Name -like "pid_${procId}_*" })
    $r.engHits = $eng.Count
    if ($eng.Count -gt 0) {
      $dec = @($eng | Where-Object { $_.Name -like '*engtype_VideoDecode*' })
      $d3 = @($eng | Where-Object { $_.Name -like '*engtype_3D*' })
      $r.dec = if ($dec.Count) { ($dec | Measure-Object -Property UtilizationPercentage -Maximum).Maximum } else { 0 }
      $r.d3 = if ($d3.Count) { ($d3 | Measure-Object -Property UtilizationPercentage -Maximum).Maximum } else { 0 }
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

function MT-Count($lines, [int[]]$codes) {   # count log lines containing a Chinese tag (built from code points: script stays ASCII)
  $s = [string]::Concat([char[]]$codes)
  return @($lines | Where-Object { $_.Contains($s) }).Count
}

function MT-Laps($lines) {   # loop count from heartbeat lines ("... N laps ...", tag built from code points)
  $tag = [string]::Concat([char[]](0x5DF2,0x5FAA,0x73AF))
  $out = @()
  foreach ($l in $lines) { $i = $l.IndexOf($tag); if ($i -ge 0) { $m = [regex]::Match($l.Substring($i), '\d+'); if ($m.Success) { $out += [int]$m.Value } } }
  return ,$out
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
  'time_s,private_mib,working_mib,handles,gdi,user,gpu_dedicated_mib,gpu_shared_mib,gpu_mem_instances,video_decode_max_pct,gpu3d_max_pct,gpu_engine_instances,system_committed_mib,errors' | Set-Content $csv -Encoding ASCII
  $status = 'OK'; $notes = @()
  $np = $null; $app = $null; $win = $null; $ownNotepad = $false
  $xs = @(); $ps = @(); $gs = @()
  $total = $Warmup + $Seconds
  [void][MT.Native]::SetThreadExecutionState([uint32]2147483651)   # ES_CONTINUOUS|ES_DISPLAY_REQUIRED|ES_SYSTEM_REQUIRED: no screen-off / sleep while testing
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
    $rc = New-Object MT.Native+RECT; [void][MT.Native]::GetWindowRect($h, [ref]$rc)
    $notes += ('notepad pid {0} own={1} hwnd {2} maximized={3} rect {4}x{5}' -f $win.Id, $ownNotepad, $h, [MT.Native]::IsZoomed($h), ($rc.Right - $rc.Left), ($rc.Bottom - $rc.Top))
    if (-not [MT.Native]::IsZoomed($h)) { $notes += 'WARNING notepad not maximized' }
    [void][MT.Native]::SetForegroundWindow($h)

    $app = Start-Process $MT_Exe -PassThru -ArgumentList ("--target-title `"$txtName`" --play loop --exit-after " + ($total + 15) +
      " --perf-log 30 --heartbeat 15 --fresh-config --no-auto-pause --log-file `"$log`"" + $extra)
    Write-Host "group $Group started (pid $($app.Id)), $total s. Do not touch this computer."
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $next = 5.0
    while ($sw.Elapsed.TotalSeconds -lt $total) {
      $wait = $next - $sw.Elapsed.TotalSeconds; if ($wait -gt 0) { Start-Sleep -Milliseconds ([int]($wait * 1000)) }
      $next += 5.0
      $app.Refresh()
      if ($app.HasExited) { $status = 'INVALID'; $notes += "app exited early at $([int]$sw.Elapsed.TotalSeconds) s (code $($app.ExitCode))"; break }
      $t = $sw.Elapsed.TotalSeconds
      $priv = $app.PrivateMemorySize64 / 1MB
      $g = MT-Gpu $app.Id
      $commit = $null
      try { $commit = (Get-CimInstance Win32_PerfFormattedData_PerfOS_Memory -ErrorAction Stop).CommittedBytes / 1MB } catch { $g.err += 'commit ' }
      $gdi = [MT.Native]::GetGuiResources($app.Handle, 0); $usr = [MT.Native]::GetGuiResources($app.Handle, 1)
      $row = @((MT-F $t), (MT-F $priv), (MT-F ($app.WorkingSet64 / 1MB)), $app.HandleCount,
        $(if ($gdi) { $gdi } else { 'NA' }), $(if ($usr) { $usr } else { 'NA' }),
        (MT-F $g.ded), (MT-F $g.sh), $g.memHits, (MT-F $g.dec), (MT-F $g.d3), $g.engHits, (MT-F $commit), $g.err.Trim()) -join ','
      Add-Content $csv $row -Encoding ASCII
      if ($t -ge $Warmup) {
        $xs += $t; $ps += $priv
        if ($g.ded -ne $null) { $gs += ($g.ded + $g.sh) } else { $gs += [double]::NaN }
      }
      if (($next - 5.0) % 30 -eq 0) { Write-Host $row }
    }
  } catch {
    $status = 'INVALID'; $notes += ('error: ' + $_.Exception.Message)
  } finally {
    if ($app -and -not $app.HasExited) { $app | Wait-Process -Timeout 40 -ErrorAction SilentlyContinue }
    if ($app -and -not $app.HasExited) { $app | Stop-Process -Force -ErrorAction SilentlyContinue; $notes += 'app had to be killed' }
    if ($ownNotepad) { Stop-Process -Id $win.Id -Force -ErrorAction SilentlyContinue }
    elseif ($win) { $notes += "Notepad window belongs to another Notepad process: close the tab $txtName by hand" }
    [void][MT.Native]::SetThreadExecutionState([uint32]2147483648)   # ES_CONTINUOUS: back to normal
  }

  # validity, from the app's own log
  $lines = @(Get-Content $log -Encoding UTF8 -ErrorAction SilentlyContinue)
  $laps = MT-Laps $lines
  $ignoredPause = MT-Count $lines @(0x5FFD,0x7565,0x81EA,0x52A8,0x6682,0x505C)   # "auto-pause ignored"
  $recover = MT-Count $lines @(0x81EA,0x52A8,0x6062,0x590D,0xFF08)              # "auto recovery ("
  $replaced = MT-Count $lines @(0x5F85,0x547D,0x64AD,0x653E,0x5668,0x6362,0x65B0) # "standby player replaced"
  $static = MT-Count $lines @(0x9759,0x6001,0x80CC,0x666F)                      # "static background"
  $hidden = MT-Count $lines @(0x76EE,0x6807,0x7A97,0x53E3,0x770B,0x4E0D,0x89C1)   # "target window not visible"
  if ($laps.Count -lt 3) { $status = 'INVALID'; $notes += "too few heartbeats ($($laps.Count))" }
  elseif ($laps[-1] -le $laps[1]) { $status = 'INVALID'; $notes += "loop not advancing (laps $($laps -join ' '))" }
  if ($static -gt 0) { $status = 'INVALID'; $notes += 'static background was used' }
  if ($ignoredPause -gt 0) { $notes += "WARNING auto-pause would have triggered $ignoredPause time(s) (window covered / idle): rerun if the picture was hidden" }
  if ($hidden -gt 0) { $notes += "WARNING overlay hidden $hidden time(s) (target minimized / hidden)" }
  if ($recover -gt 0) { $notes += "player rebuilt $recover time(s)" }
  if ($xs.Count -lt [int]($Seconds / 5 * 0.8)) { $status = 'INVALID'; $notes += "only $($xs.Count) samples after warm-up" }

  $gOk = @(); $xg = @()
  for ($i = 0; $i -lt $gs.Count; $i++) { if (-not [double]::IsNaN($gs[$i])) { $gOk += $gs[$i]; $xg += $xs[$i] } }
  $first = $null; $last = $null; if ($xs.Count) { $first = $xs[0]; $last = $xs[-1] }
  $p0 = $null; $p1 = $null; if ($ps.Count) { $p0 = $ps[0]; $p1 = $ps[-1] }
  $g0 = $null; $g1 = $null; if ($gOk.Count) { $g0 = $gOk[0]; $g1 = $gOk[-1] }
  $line = '{0} [{1}] fit {2}-{3} s, n={4}: private {5} -> {6} MiB ({7} MiB/min); gpu mem n={8} {9} -> {10} MiB ({11} MiB/min); laps {12}; replaced {13}; rebuilt {14}' -f
    $tag, $status, (MT-F $first), (MT-F $last), $xs.Count, (MT-F $p0), (MT-F $p1), (MT-F (MT-Slope $xs $ps)),
    $gOk.Count, (MT-F $g0), (MT-F $g1), (MT-F (MT-Slope $xg $gOk)), $(if ($laps.Count) { $laps[-1] } else { 'NA' }), $replaced, $recover
  New-Item -ItemType Directory -Force $MT_Out | Out-Null
  Add-Content (Join-Path $MT_Out 'summary.txt') $line -Encoding UTF8
  foreach ($n in $notes) { Add-Content (Join-Path $MT_Out 'summary.txt') ('    ' + $n) -Encoding UTF8 }
  Write-Host $line
  $notes | ForEach-Object { Write-Host "    $_" }
}

Write-Host "memtest loaded. Results will go to $MT_Out"
Write-Host "Run: MemTest A ; MemTest B ; MemTest C   (optional: MemTest D)"
