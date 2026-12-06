# Memory test for the GPT boot animation loop background (offline).
# Load with:  iex (Get-Content -Raw D:\AIBA-memtest-1206\memtest.ps1)
# Then run:   MemTest A      (or B, C, D)
# Groups:
#   A = current build (standby player replaced every 10 laps, no forced GC)
#   B = never replace the standby player      (--recycle-every 0)
#   C = A + WPF software rendering only       (--software-only)
#   D = A + forced GC after closing a player  (--reclaim)
# Each group: fresh process over a maximized Notepad, 60 s warm-up, then sampling every 5 s.
# Output: D:\AIBA-memtest-1206\result\<group>.csv and a one-line summary in summary.txt

# Unzipped somewhere else? Set it first, e.g.  $MT_Root = 'E:\AIBA-memtest-1206'  then load this file.
if (-not $MT_Root) { $MT_Root = 'D:\AIBA-memtest-1206' }
$MT_Exe = Join-Path $MT_Root 'build\GPTBootAnimation.exe'
$MT_Out = Join-Path $MT_Root 'result'
$MT_Log = Join-Path $env:LOCALAPPDATA 'GPTBootAnimation\log.txt'

if (-not ('MT.Gui' -as [type])) {
  Add-Type -Namespace MT -Name Gui -MemberDefinition '[DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr h, uint flags);'
}

function MT-Gpu($procId) {
  $ded = 0; $sh = 0; $dec = 0; $d3 = 0
  try {
    Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -ErrorAction Stop |
      Where-Object { $_.Name -like "pid_${procId}_*" } |
      ForEach-Object { $ded += [double]$_.DedicatedUsage; $sh += [double]$_.SharedUsage }
  } catch { }
  try {
    Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -ErrorAction Stop |
      Where-Object { $_.Name -like "pid_${procId}_*" } |
      ForEach-Object {
        if ($_.Name -like '*engtype_VideoDecode*') { $dec += [double]$_.UtilizationPercentage }
        elseif ($_.Name -like '*engtype_3D*') { $d3 += [double]$_.UtilizationPercentage }
      }
  } catch { }
  return @([int]($ded / 1MB), [int]($sh / 1MB), [int]$dec, [int]$d3)
}

function MT-Slope($xs, $ys) {
  $n = $xs.Count; if ($n -lt 3) { return 0 }
  $mx = ($xs | Measure-Object -Average).Average; $my = ($ys | Measure-Object -Average).Average
  $num = 0; $den = 0
  for ($i = 0; $i -lt $n; $i++) { $num += ($xs[$i] - $mx) * ($ys[$i] - $my); $den += ($xs[$i] - $mx) * ($xs[$i] - $mx) }
  if ($den -eq 0) { return 0 }
  return $num / $den * 60   # MB per minute
}

function MemTest($Group, $Seconds = 300) {
  $args2 = @{ 'A' = ''; 'B' = ' --recycle-every 0'; 'C' = ' --software-only'; 'D' = ' --reclaim' }[$Group]
  if ($args2 -eq $null) { Write-Host "unknown group $Group (use A B C D)"; return }
  if (-not (Test-Path $MT_Exe)) { Write-Host "missing $MT_Exe - build first"; return }
  if (Get-Process GPTBootAnimation -ErrorAction SilentlyContinue) { Write-Host "GPTBootAnimation is already running - quit it from the tray first"; return }
  New-Item -ItemType Directory -Force $MT_Out | Out-Null
  $csv = Join-Path $MT_Out "$Group.csv"
  'time_s,private_mb,working_mb,handles,gdi,user,gpu_dedicated_mb,gpu_shared_mb,video_decode_pct,gpu3d_pct,system_committed_mb' | Set-Content $csv -Encoding ASCII
  $before = @(Get-Content $MT_Log -Encoding UTF8 -ErrorAction SilentlyContinue).Count
  $np = Start-Process notepad -WindowStyle Maximized -PassThru
  Start-Sleep 3
  $total = 60 + $Seconds
  $app = Start-Process $MT_Exe -PassThru -ArgumentList ("--target-title Notepad --play loop --exit-after " + ($total + 15) + " --perf-log 30" + $args2)
  Write-Host "group $Group started (pid $($app.Id)), $total s ... do not touch the Notepad window"
  $t0 = Get-Date; $xs = @(); $ps = @(); $gs = @()
  while (((Get-Date) - $t0).TotalSeconds -lt $total) {
    Start-Sleep 5
    $app.Refresh()
    if ($app.HasExited) { Write-Host "app exited early (code $($app.ExitCode))"; break }
    $t = [int]((Get-Date) - $t0).TotalSeconds
    $g = MT-Gpu $app.Id
    $commit = 0
    try { $commit = [int]((Get-CimInstance Win32_PerfFormattedData_PerfOS_Memory).CommittedBytes / 1MB) } catch { }
    $priv = [int]($app.PrivateMemorySize64 / 1MB)
    $row = '{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10}' -f $t, $priv, [int]($app.WorkingSet64 / 1MB), $app.HandleCount,
      [MT.Gui]::GetGuiResources($app.Handle, 0), [MT.Gui]::GetGuiResources($app.Handle, 1), $g[0], $g[1], $g[2], $g[3], $commit
    Add-Content $csv $row -Encoding ASCII
    if ($t -ge 60) { $xs += $t; $ps += $priv; $gs += ($g[0] + $g[1]) }
    if ($t % 30 -lt 5) { Write-Host $row }
  }
  $app | Wait-Process -Timeout 60 -ErrorAction SilentlyContinue; $app | Stop-Process -Force -ErrorAction SilentlyContinue
  Stop-Process $np -Force -ErrorAction SilentlyContinue
  Get-Content $MT_Log -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -Skip $before | Set-Content (Join-Path $MT_Out "$Group-log.txt") -Encoding UTF8
  $line = '{0}: private {1}->{2} MB (slope {3:N1} MB/min), gpu mem {4}->{5} MB (slope {6:N1} MB/min), samples {7}' -f $Group,
    $ps[0], $ps[-1], (MT-Slope $xs $ps), $gs[0], $gs[-1], (MT-Slope $xs $gs), $xs.Count
  Add-Content (Join-Path $MT_Out 'summary.txt') $line -Encoding ASCII
  Write-Host $line
}

Write-Host "memtest loaded. Root: $MT_Root. Run: MemTest A ; MemTest B ; MemTest C"
