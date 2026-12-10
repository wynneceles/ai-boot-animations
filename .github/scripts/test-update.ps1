# CI：托盘「检查更新」的完整流程测试（不连 GitHub，用本地假发布）
#   装上当前源码 → 自测（版本号/发布说明/zip 越界）→ 做一个版本号 99.0.0 的假新包 → 程序用 --update-feed 读本地发布列表、--update-yes 直接更新
#   → 核对：exe 换成 99.0.0、还在跑、开机自启没变、设置文件没被覆盖、重启没弹设置窗、临时目录清干净
#   再测三种不该更新的：新包编译失败（旧版不动）、sha256 对不上、只改了 Mac 的发布
# 用法：powershell -ExecutionPolicy Bypass -File .github\scripts\test-update.ps1 -App ClaudeBootAnimation -Src claude\windows -Prefix v
#       四合一加 -Aio，-Src windows-all-in-one
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Src, [Parameter(Mandatory)][string]$Prefix, [switch]$Aio)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$Src = (Resolve-Path $Src).Path
$base = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { $env:TEMP }
$root = Join-Path $base "upd-$App"
if (Test-Path $root) { Remove-Item $root -Recurse -Force }
New-Item -ItemType Directory -Force -Path $root | Out-Null
$log = "$env:LOCALAPPDATA\$App\log.txt"
$ulog = "$env:LOCALAPPDATA\$App\update-log.txt"
$cfg = if ($Aio) { "$env:APPDATA\$App\settings.json" } else { "$env:APPDATA\$App\config.json" }
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function LogLines { @(Get-Content $log -Encoding UTF8 -ErrorAction SilentlyContinue) }
function Dump {
  Write-Host '----- log.txt (tail) -----'; LogLines | Select-Object -Last 60 | ForEach-Object { Write-Host $_ }
  Write-Host '----- update-log.txt -----'; Get-Content $ulog -Encoding UTF8 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_ }
}
function Fail([string]$m) { Dump; throw "UPDATE TEST FAILED: $m" }
function Stop-App { Get-Process $App -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
function Wait-Log([int]$from, [string]$text, [int]$sec) {
  $t0 = Get-Date
  while (((Get-Date) - $t0).TotalSeconds -lt $sec) {
    $new = @(LogLines | Select-Object -Skip $from)
    if ($new | Where-Object { $_.Contains($text) }) { return $true }
    Start-Sleep 2
  }
  return $false
}
function Ver([string]$exe) { (Get-Item $exe).VersionInfo.FileVersion }

# ── 1. 装上当前源码 ──
if ($Aio) {
  $dest = Join-Path $root "inst\$App"
  New-Item -ItemType Directory -Force -Path $dest | Out-Null
  foreach ($i in @('src', 'assets', 'build.ps1', 'install.ps1', 'uninstall.ps1', 'update.ps1', 'README.md')) { Copy-Item (Join-Path $Src $i) $dest -Recurse -Force }
  & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$dest\install.ps1" -KeepOld
} else {
  & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$Src\install.ps1" -Dir (Join-Path $root 'inst')
  $dest = Join-Path $root "inst\$App"
}
if ($LASTEXITCODE) { Fail "install.ps1 exit $LASTEXITCODE" }
$exe = Join-Path $dest "$App.exe"
Start-Sleep 5
if (-not (Test-Path $exe)) { Fail "not installed: $exe" }
$v0 = Ver $exe
Write-Host "installed $exe version $v0"
if (-not $v0) { Fail 'exe has no FileVersion' }
$reg0 = (Get-ItemProperty $runKey -Name $App).$App
Write-Host "Run key: $reg0"

# ── 2. 自测 ──
$st = Start-Process $exe -ArgumentList "--update-selftest `"$root\selftest`"" -PassThru -Wait
$self = LogLines | Where-Object { $_.Contains('更新自测') } | Select-Object -Last 1
Write-Host "selftest: $self (exit $($st.ExitCode))"
if ($st.ExitCode -ne 0 -or -not $self -or -not $self.Contains('更新自测通过')) { Fail "selftest: $self" }

# ── 假新包 ──
function Make-Pkg([string]$ver, [switch]$Broken) {
  $stage = Join-Path $root "pkg-$ver"
  $pd = Join-Path $stage "$App-Windows"
  New-Item -ItemType Directory -Force -Path $pd | Out-Null
  $items = if ($Aio) { @('src', 'assets', 'build.ps1', 'install.ps1', 'uninstall.ps1', 'update.ps1', 'README.md') } else { @('src', 'assets', 'build.ps1', 'install.ps1', 'uninstall.ps1', 'update.ps1') }
  foreach ($i in $items) { Copy-Item (Join-Path $Src $i) $pd -Recurse -Force }
  $main = Get-ChildItem "$pd\src" -Filter *.cs | Where-Object { $_.Name -ne 'Updater.cs' -and $_.Name -ne 'MakeIcon.cs' } | Select-Object -First 1
  $text = [IO.File]::ReadAllText($main.FullName)
  $text = [regex]::Replace($text, 'public const string Version = "[0-9.]+";', "public const string Version = `"$ver`";")
  if ($Broken) { $text += "`nthis is not C# code" }
  [IO.File]::WriteAllText($main.FullName, $text, (New-Object Text.UTF8Encoding($false)))
  $zip = Join-Path $stage "$App-Windows.zip"
  [IO.Compression.ZipFile]::CreateFromDirectory($pd, $zip, [IO.Compression.CompressionLevel]::Fastest, $true)
  return $zip
}
function Write-Feed([string]$tagVer, [string]$zip, [string]$body, [string]$digest) {
  if (-not $digest) { $digest = 'sha256:' + (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant() }
  $rel = @(
    @{ tag_name = "$Prefix$tagVer"; draft = $false; prerelease = $false; body = $body
       assets = @(@{ name = "$App-Windows.zip"; browser_download_url = ([Uri]$zip).AbsoluteUri; size = (Get-Item $zip).Length; digest = $digest }) },
    # 别的产品的更高版本：不许被选上
    @{ tag_name = "zz-other-v500.0.0"; draft = $false; prerelease = $false; body = '- other'
       assets = @(@{ name = "$App-Windows.zip"; browser_download_url = ([Uri]$zip).AbsoluteUri; size = 1; digest = $digest }) }
  )
  $f = Join-Path $root ("feed-$tagVer.json")
  [IO.File]::WriteAllText($f, (ConvertTo-Json -InputObject $rel -Depth 6), (New-Object Text.UTF8Encoding($false)))
  return $f
}
function Run-Update([string]$feed) {
  Stop-App
  $from = @(LogLines).Count
  Start-Process $exe -ArgumentList "--update-feed `"$feed`" --update-yes" | Out-Null
  return $from
}

# ── 3. 正常更新到 99.0.0 ──
$zip = Make-Pkg '99.0.0'
$feed = Write-Feed '99.0.0' $zip "**macOS**`n- mac only line`n`n**Windows**`n- test update line" $null
# 改一项设置，更新后要还在
$cfgText = [IO.File]::ReadAllText($cfg)
$cfgText = [regex]::Replace($cfgText, '"residualAlpha" : [0-9.]+', '"residualAlpha" : 0.33')
[IO.File]::WriteAllText($cfg, $cfgText, (New-Object Text.UTF8Encoding($false)))
if ($Aio) { Set-Content (Join-Path $dest 'keep-me.txt') 'user file' }
$from = Run-Update $feed
$t0 = Get-Date; $ok = $false
while (((Get-Date) - $t0).TotalSeconds -lt 300) {
  if ((Test-Path $exe) -and (Ver $exe) -eq '99.0.0' -and (Get-Process $App -ErrorAction SilentlyContinue | Where-Object { $_.Path -ieq $exe })) { $ok = $true; break }
  Start-Sleep 3
}
if (-not $ok) { Fail "exe was not replaced by 99.0.0 (now $(Ver $exe))" }
Start-Sleep 8
$procs = @(Get-Process $App -ErrorAction SilentlyContinue)
if ($procs.Count -ne 1) { Fail "expected exactly one running instance, got $($procs.Count)" }
$reg1 = (Get-ItemProperty $runKey -Name $App).$App
if ($reg1 -ne $reg0) { Fail "Run key changed: $reg1" }
if (-not ([IO.File]::ReadAllText($cfg) -match '"residualAlpha" : 0\.33')) { Fail 'settings were reset by the update' }
$starts = @(LogLines | Select-Object -Skip $from | Where-Object { $_.Contains('启动 ') -and $_.Contains('版本 99.0.0') })
if ($starts.Count -eq 0) { Fail 'no startup line from version 99.0.0' }
if (-not $starts[-1].Contains("--updated-to $Prefix" + '99.0.0')) { Fail "restart args missing --updated-to: $($starts[-1])" }
if ($starts[-1].Contains('--settings')) { Fail 'settings window was opened after the update' }
if (-not (Wait-Log $from '已更新到 99.0.0' 20)) { Fail 'new version did not announce the update' }
$left = @(Get-ChildItem (Split-Path $dest -Parent) -Force -Directory | Where-Object { $_.Name -like ".$App-update-*" })
if ($left.Count) { Fail "temp dirs left behind: $($left.Name -join ', ')" }
if ($Aio -and -not (Test-Path (Join-Path $dest 'keep-me.txt'))) { Fail 'user file in install folder was deleted' }
Write-Host "OK: updated to 99.0.0, Run key/settings kept, no settings window, temp cleaned"

# ── 4. 新包编译失败：旧版（99.0.0）不动、继续跑 ──
$zip2 = Make-Pkg '99.1.0' -Broken
$feed2 = Write-Feed '99.1.0' $zip2 "- broken build" $null
$from = Run-Update $feed2
if (-not (Wait-Log $from '更新失败' 300)) { Fail 'broken package: no failure logged' }
Start-Sleep 3
if ((Ver $exe) -ne '99.0.0') { Fail "broken package changed the exe: $(Ver $exe)" }
if (-not (Get-Process $App -ErrorAction SilentlyContinue)) { Fail 'broken package: app is not running any more' }
if (@(Get-ChildItem (Split-Path $dest -Parent) -Force -Directory | Where-Object { $_.Name -like ".$App-update-*" }).Count) { Fail 'broken package: temp dir left behind' }
Write-Host 'OK: broken package refused, old version kept running'

# ── 5. sha256 对不上：不装 ──
$feed3 = Write-Feed '99.2.0' (Make-Pkg '99.2.0') "- bad digest" ('sha256:' + ('0' * 64))
$from = Run-Update $feed3
if (-not (Wait-Log $from 'sha256' 120)) { Fail 'bad digest: no sha256 mismatch logged' }
Start-Sleep 2
if ((Ver $exe) -ne '99.0.0') { Fail "bad digest changed the exe: $(Ver $exe)" }
Write-Host 'OK: sha256 mismatch refused'

# ── 6. 只改了 Mac 的发布：不用更新 ──
$feed4 = Write-Feed '99.3.0' $zip "**macOS**`n- mac only" $null
$from = Run-Update $feed4
if (-not (Wait-Log $from 'Windows 不用更新' 60)) { Fail 'mac-only release: not recognised as irrelevant' }
if ((Ver $exe) -ne '99.0.0') { Fail 'mac-only release changed the exe' }
Write-Host 'OK: mac-only release ignored'

Stop-App
Dump
Write-Host "UPDATE TEST PASSED ($App)"
