# 托盘里「检查更新」用的更新脚本：旧版程序下载、核对好新版本的安装包后，调用新包里的这个脚本（用户一般不用自己跑）。
#   -Build -Out <目录>：在 <目录> 编译出完整的程序目录（exe + assets + uninstall.ps1）。失败返回非 0，正在用的旧版完全不动
#   -Swap -From <目录> -Target <安装目录> -WaitPid <进程号> -RestartArgs "<参数>"：
#       等旧程序退出 → 把安装目录整个换成编好的新目录（换不成就放回旧的）→ 带着参数重新启动
# 旧版程序会调用新包里的脚本，所以这些参数名一旦发布就不能改。设置文件、开机自启都不动（安装目录不变）
param([switch]$Build, [string]$Out, [switch]$Swap, [string]$From, [string]$Target, [int]$WaitPid, [string]$RestartArgs)
$ErrorActionPreference = 'Stop'
$name = 'AntigravityBootAnimation'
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
    & "$PSScriptRoot\build.ps1" -Out $Out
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
# 只换安装命令装出来的目录（文件夹名就是程序名），别的位置不碰
if (-not $Target -or -not $From -or (Split-Path $Target -Leaf) -ne $name -or -not (Test-Path $exe) -or -not (Test-Path (Join-Path $From "$name.exe"))) {
  Write-Log "参数不对，不换：From=$From Target=$Target"
  Start-App; exit 1
}
Set-Location $env:TEMP
# 等旧程序自己退出；20 秒还没退就结束掉。同一个安装目录里别的实例也停掉（exe 被占用就换不了）
if ($WaitPid) {
  try { Wait-Process -Id $WaitPid -Timeout 20 -ErrorAction Stop } catch { }
  Stop-Process -Id $WaitPid -Force -ErrorAction SilentlyContinue
}
Get-Process $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -and ($_.Path -ieq $exe) } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
$parent = Split-Path $Target -Parent
# 旧目录先挪到一边（名字带 .<程序名>-update-，万一没删掉，程序下次启动会清）
$old = Join-Path $parent (".$name-update-old-" + [guid]::NewGuid().ToString('N'))
$moved = $false
for ($i = 0; $i -lt 30; $i++) {
  try { Move-Item -LiteralPath $Target -Destination $old -ErrorAction Stop; $moved = $true; break } catch { Start-Sleep -Milliseconds 500 }
}
if (-not $moved) { Write-Log "旧版的文件被占用，换不下来，继续用旧版"; Start-App; exit 1 }
try {
  Move-Item -LiteralPath $From -Destination $Target -ErrorAction Stop
} catch {
  Write-Log "换上新版失败：$($_.Exception.Message)，放回旧版"
  try { Move-Item -LiteralPath $old -Destination $Target -ErrorAction Stop } catch { Write-Log "放回旧版也失败：$($_.Exception.Message)（旧版在 $old）" }
  Start-App; exit 1
}
Write-Log "已换上新版：$Target"
Start-App
# 清理：旧目录、下载解压用的临时目录（-From 的上一级，名字是 .<程序名>-update-…）
for ($i = 0; $i -lt 10 -and (Test-Path $old); $i++) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue; if (Test-Path $old) { Start-Sleep -Milliseconds 500 } }
$work = Split-Path $From -Parent
if ((Split-Path $work -Leaf) -like ".$name-update-*") { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
exit 0
