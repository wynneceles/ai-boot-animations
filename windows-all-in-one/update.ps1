# 托盘里「检查更新」用的更新脚本：旧版程序下载、核对好新版本的安装包后，调用新包里的这个脚本（用户一般不用自己跑）。
#   -Build -Out <目录>：把整个新版本项目（源码、脚本、素材）复制到 <目录> 并在那里编译。失败返回非 0，正在用的旧版完全不动
#   -Swap -From <目录> -Target <安装目录> -WaitPid <进程号> -RestartArgs "<参数>"：
#       等旧程序退出 → 把编好的新版本复制到安装目录（覆盖同名文件，和重跑一行安装命令一样，别的文件留着）→ 带着参数重新启动
# 旧版程序会调用新包里的脚本，所以这些参数名一旦发布就不能改。设置文件、开机自启都不动（安装目录不变）
param([switch]$Build, [string]$Out, [switch]$Swap, [string]$From, [string]$Target, [int]$WaitPid, [string]$RestartArgs)
$ErrorActionPreference = 'Stop'
$name = 'AIBootAnimations'
try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch { }
$logFile = Join-Path $env:LOCALAPPDATA "$name\update-log.txt"
function Write-Log([string]$m) {
  try {
    New-Item -ItemType Directory -Force -Path (Split-Path $logFile) | Out-Null
    $fi = Get-Item $logFile -ErrorAction SilentlyContinue
    if ($fi -and $fi.Length -gt 1MB) { Remove-Item $logFile -Force }
    Add-Content -Path $logFile -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m) -Encoding UTF8
  } catch { }
  Write-Host $m
}

if ($Build) {
  try {
    if (-not $Out) { throw '缺少 -Out' }
    if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Out | Out-Null
    Copy-Item "$PSScriptRoot\*" $Out -Recurse -Force
    & (Join-Path $Out 'build.ps1')
    if (-not (Test-Path (Join-Path $Out "$name.exe"))) { throw "没编出 $name.exe" }
    Write-Log "新版本编译完成：$Out"
    exit 0
  } catch {
    Write-Log "新版本编译失败：$($_.Exception.Message)"
    exit 1
  }
}

if (-not $Swap) { Write-Host '用法见脚本开头的说明'; exit 2 }

$exe = Join-Path $Target "$name.exe"
function Start-App {
  try {
    if (-not (Test-Path $exe)) { Write-Log "找不到 $exe，没法重新启动"; return }
    if ($RestartArgs) { Start-Process $exe -ArgumentList $RestartArgs } else { Start-Process $exe }
  } catch { Write-Log "重新启动失败：$($_.Exception.Message)" }
}
if (-not $Target -or -not $From -or -not (Test-Path $exe) -or -not (Test-Path (Join-Path $From "$name.exe")) -or -not (Test-Path (Join-Path $Target 'install.ps1'))) {
  Write-Log "参数不对，不换：From=$From Target=$Target"
  Start-App; exit 1
}
Set-Location $env:TEMP
if ($WaitPid) {
  try { Wait-Process -Id $WaitPid -Timeout 20 -ErrorAction Stop } catch { }
  Stop-Process -Id $WaitPid -Force -ErrorAction SilentlyContinue
}
Get-Process $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -and ($_.Path -ieq $exe) } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
# 先换 exe（最容易被占用）：换不下来就什么都不动，继续用旧版
$exeOk = $false
for ($i = 0; $i -lt 30; $i++) {
  try { Copy-Item (Join-Path $From "$name.exe") $exe -Force -ErrorAction Stop; $exeOk = $true; break } catch { Start-Sleep -Milliseconds 500 }
}
if (-not $exeOk) { Write-Log "旧版的程序文件被占用，换不下来，继续用旧版"; Start-App; exit 1 }
$failed = $false
for ($i = 0; $i -lt 10; $i++) {
  try { Copy-Item "$From\*" $Target -Recurse -Force -ErrorAction Stop; $failed = $false; break } catch { $failed = $true; $err = $_.Exception.Message; Start-Sleep -Milliseconds 500 }
}
if ($failed) { Write-Log "有文件没复制成功：$err（程序已经是新版，重跑一次一行安装命令可以补齐）" } else { Write-Log "已换上新版：$Target" }
Start-App
$work = Split-Path $From -Parent
if ((Split-Path $work -Leaf) -like ".$name-update-*") { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
if ($failed) { exit 1 } else { exit 0 }
