# CI：托盘「检查更新」的完整流程测试（不连 GitHub，用本地假发布）
#   装上当前源码 → 自测（版本号/发布说明/zip 越界）→ 做一个版本号 99.0.0 的假新包 → 程序用 --update-feed 读本地发布列表、--update-yes 直接更新
#   → 核对：exe 换成 99.0.0、还在跑、开机自启没变、设置文件没被覆盖、重启没弹设置窗、临时目录清干净
#   再测编译失败、摘要不符、仅 Mac 发布、文件占用、启动失败和改名间中断恢复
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

# 正式包不会解析假发布和自动同意参数。只在隔离的 CI 安装目录重新编译测试入口。
Stop-App
$builder = if ($Aio) { Join-Path $dest 'build.ps1' } else { Join-Path $Src 'build.ps1' }
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $builder -Out $dest -UpdateCI
if ($LASTEXITCODE) { Fail 'CI build failed' }

# 同一套目录切换代码额外跑纯文件系统断点测试。
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = @('System.Core', 'System.Web.Extensions', 'System.IO.Compression', 'System.IO.Compression.FileSystem',
          'System.Drawing', 'System.Windows.Forms', 'WPF\PresentationFramework', 'WPF\PresentationCore', 'WPF\WindowsBase', 'System.Xaml')
$refArgs = @($refs | ForEach-Object { "/r:$fw\$_.dll" })
& "$fw\csc.exe" /nologo /codepage:65001 /target:exe "/out:$root\TreeTests.exe" @refArgs "$Src\src\Updater.cs" "$PSScriptRoot\test-update-tree.cs"
if ($LASTEXITCODE) { Fail 'tree tests did not compile' }
& "$root\TreeTests.exe"
if ($LASTEXITCODE) { Fail 'tree tests failed' }

# ── 2. 自测 ──
$st = Start-Process $exe -ArgumentList "--update-selftest `"$root\selftest`"" -PassThru -Wait
$self = LogLines | Where-Object { $_.Contains('更新自测') } | Select-Object -Last 1
Write-Host "selftest: $self (exit $($st.ExitCode))"
if ($st.ExitCode -ne 0 -or -not $self -or -not $self.Contains('更新自测通过')) { Fail "selftest: $self" }

# ── 假新包 ──
function Make-Pkg([string]$ver, [switch]$Broken, [switch]$NoStartup) {
  $stage = Join-Path $root "pkg-$ver"
  $pd = Join-Path $stage "$App-Windows"
  New-Item -ItemType Directory -Force -Path $pd | Out-Null
  $items = if ($Aio) { @('src', 'assets', 'build.ps1', 'install.ps1', 'uninstall.ps1', 'update.ps1', 'README.md') } else { @('src', 'assets', 'build.ps1', 'install.ps1', 'uninstall.ps1', 'update.ps1') }
  foreach ($i in $items) { Copy-Item (Join-Path $Src $i) $pd -Recurse -Force }
  $main = Get-Item -LiteralPath "$pd\src\$App.cs"
  $text = [IO.File]::ReadAllText($main.FullName)
  $text = [regex]::Replace($text, 'public const string Version = "[0-9.]+";', "public const string Version = `"$ver`";")
  if ($NoStartup) {
    $text = $text.Replace('GpuPref.Ensure();', 'if (Array.IndexOf(args, "--updated-to") >= 0) return 11; GpuPref.Ensure();')
    if (-not $text.Contains('return 11; GpuPref.Ensure();')) { Fail 'no early-exit hook' }
  }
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
# 自动检查只提醒，用户未确认前不能升级。同版本隔天再查不重复弹气泡。
$state = Join-Path (Split-Path $cfg) 'update-state.json'
$savedState = if (Test-Path $state) { [IO.File]::ReadAllBytes($state) }
try {
  foreach ($repeat in @($false, $true)) {
    Stop-App
    $seed = if ($repeat) { $st.lastCheck = '2000-01-01T00:00:00Z'; $st | ConvertTo-Json } else { '{}' }
    [IO.File]::WriteAllText($state, $seed)
    $from = @(LogLines).Count
    Start-Process $exe -ArgumentList "--update-feed `"$feed`"" | Out-Null
    $expected = if ($repeat) { '已提醒过 99.0.0' } else { '已发出托盘提醒 99.0.0' }
    if (-not (Wait-Log $from $expected 45)) { Fail "missing notification state: $expected" }
    Start-Sleep 1
    $st = Get-Content $state -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($st.notified -ne '99.0.0' -or -not $st.lastCheck) { Fail 'notification state missing' }
    if ((Ver $exe) -ne $v0 -or ((Get-ItemProperty $runKey -Name $App).$App -ne $reg0)) { Fail 'changed install before consent' }
    if ($repeat -and (@(LogLines | Select-Object -Skip $from) -match '已发出托盘提醒')) { Fail 'repeated notification' }
  }
  if ($st.pendingVersion -ne '99.0.0') { Fail 'pending version missing' }
  Stop-App
  $from = @(LogLines).Count
  Start-Process $exe -ArgumentList "--update-feed `"$feed`"" | Out-Null
  if (-not (Wait-Log $from '恢复待更新入口 99.0.0' 25)) { Fail 'pending menu lost on restart' }
  Stop-App
  # 未带引号的启动命令必须在下载之前拒绝。
  try {
    Set-ItemProperty -Path $runKey -Name $App -Value $exe
    $from = Run-Update $feed
    if (-not (Wait-Log $from '路径或引号' 30)) { Fail 'mismatched Run not rejected' }
  } finally {
    Stop-App
    Set-ItemProperty -Path $runKey -Name $App -Value $reg0
  }
  Write-Host 'OK: restored pending version, unquoted Run rejected before download'
  Write-Host 'OK: auto check, notification once, no install before consent'
} finally {
  Stop-App
  if ($null -ne $savedState) { [IO.File]::WriteAllBytes($state, [byte[]]$savedState) }
  elseif (Test-Path $state) { Remove-Item -LiteralPath $state }
}
# 显示真正的 WPF 窗口，走稍后、再次打开、确认并取消。这里不用 --update-yes。
$longBody = "**Windows**`n" + (("- " + ('Long release notes ' * 12) + "`n") * 15)
$env:AIBA_CI_SHOTS = Join-Path (Get-Location).Path 'out'
New-Item -ItemType Directory -Force -Path $env:AIBA_CI_SHOTS | Out-Null
$longFeed = Write-Feed '99.0.1' $zip $longBody $null
try {
  $env:AIBA_CI_DIALOG = 'later'
  $from = @(LogLines).Count
  Start-Process $exe -ArgumentList "--update-feed `"$longFeed`"" | Out-Null
  foreach ($outcome in @('用户选择以后再说', '下载中取消', '用户已取消更新')) {
    if (-not (Wait-Log $from $outcome 55)) { Fail "dialog action failed: $outcome" }
  }
  if (@(LogLines | Select-Object -Skip $from | Where-Object { $_.Contains('确认窗口可见 True') }).Count -ne 2) { Fail 'did not reopen long notes in the same session' }
  if ((Ver $exe) -ne $v0 -or ((Get-ItemProperty $runKey -Name $App).$App -ne $reg0)) { Fail 'cancel changed current install' }
  if (@(Get-ChildItem (Split-Path $dest -Parent) -Force -Directory | Where-Object { $_.Name -like ".$App-update-*" }).Count) { Fail 'cancel left temporary directory' }
  Write-Host 'OK: scrollable confirmation, defer, progress cancel, install intact'
} finally {
  Remove-Item Env:AIBA_CI_SHOTS -ErrorAction SilentlyContinue
  Remove-Item Env:AIBA_CI_DIALOG -ErrorAction SilentlyContinue
  Stop-App
}
# 改一项设置，更新后要还在
$cfgText = [IO.File]::ReadAllText($cfg)
$cfgText = [regex]::Replace($cfgText, '"residualAlpha" : [0-9.]+', '"residualAlpha" : 0.33')
[IO.File]::WriteAllText($cfg, $cfgText, (New-Object Text.UTF8Encoding($false)))
Set-Content (Join-Path $dest 'keep-me.txt') 'user file'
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
$endCleanup = (Get-Date).AddSeconds(20)
do {
  $left = @(Get-ChildItem (Split-Path $dest -Parent) -Force -Directory | Where-Object { $_.Name -like ".$App-update-*" })
  if ($left.Count) { Start-Sleep 1 }
} while ($left.Count -and (Get-Date) -lt $endCleanup)
if ($left.Count) { Fail "temp dirs left behind: $($left.Name -join ', ')" }
if (-not (Test-Path (Join-Path $dest 'keep-me.txt'))) { Fail 'user file in install folder was deleted' }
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

# 7. 文件被独占时，必须在切换前放弃，旧版继续运行。
$locked = Join-Path $dest 'locked [user].txt'
[IO.File]::WriteAllText($locked, 'keep')
$zip5 = Make-Pkg '99.4.0' -NoStartup
$feed5 = Write-Feed '99.4.0' $zip5 '- startup fails' $null
$handle = [IO.File]::Open($locked, 'Open', 'ReadWrite', 'None')
try {
  $from = Run-Update $feed5
  if (-not (Wait-Log $from '更新失败' 180)) { Fail 'locked file not detected' }
  if ((Ver $exe) -ne '99.0.0' -or (Get-ItemProperty $runKey -Name $App).$App -ne $reg0) { Fail 'lock changed active installation' }
} finally { $handle.Dispose() }

# 8. 新 exe 版本正确但到不了 UI 就绪，必须恢复整个旧目录，不能宣布安装成功。
$oldHash = (Get-FileHash -LiteralPath $exe).Hash
function Check-Rollback([int]$from) {
  if (-not (Wait-Log $from '更新已回退' 180)) { Fail 'no rollback confirmation from previous app' }
  if ((Get-Content $state -Raw -Encoding UTF8 | ConvertFrom-Json).pendingVersion) { Fail 'red dot still points to a rolled-back version' }
  if ((Get-FileHash -LiteralPath $exe).Hash -ne $oldHash) { Fail 'previous executable not restored' }
  if ((Get-ItemProperty $runKey -Name $App).$App -ne $reg0) { Fail 'Run not restored' }
  if ([IO.File]::ReadAllText($locked) -ne 'keep') { Fail 'lost user file' }
  foreach ($w in @(Get-ChildItem (Split-Path $dest -Parent) -Force -Directory | Where-Object { $_.Name -like ".$App-update-*" })) {
    if ((Test-Path (Join-Path $w.FullName 'unconfirmed')) -or (Test-Path (Join-Path $w.FullName 'stage'))) { Fail 'verified candidate left after rollback' }
  }
  if (LogLines | Select-Object -Skip $from | Where-Object { $_.Contains('已更新到 99.4.0') }) { Fail 'false success' }
}
$from = Run-Update $feed5
Check-Rollback $from

# 9. 在两次目录改名之间退出助手，按登录项里的实际命令重新运行恢复入口。
$env:AIBA_CI_INTERRUPT = 'after-backup'
try { $from = Run-Update $feed5 } finally { Remove-Item Env:AIBA_CI_INTERRUPT }
$until = (Get-Date).AddSeconds(180)
do {
  Start-Sleep 1
  $entry = (Get-ItemProperty $runKey -Name $App).$App
  if ($entry -match '^"([^"]+\\recover\.exe)" --recover-update$' -and -not (Test-Path -LiteralPath $dest)) {
    $helper = $Matches[1]
    break
  }
} while ((Get-Date) -lt $until)
if (-not $helper -or -not (Test-Path -LiteralPath $helper)) { Fail 'missing recovery entry' }
if ((Get-FileHash -LiteralPath $helper).Hash -ne $oldHash) { Fail 'foreign helper' }
Start-Sleep 2
Start-Process -FilePath $helper -ArgumentList '--recover-update' | Out-Null
Check-Rollback $from
Write-Host 'OK: locked file, early exit and interrupted swap'


# 已写入 committed 但未恢复启动项时中断。模拟重新登录，不沿用新版的进程状态。
Stop-App
$zip6 = Make-Pkg '99.5.0'
$feed6 = Write-Feed '99.5.0' $zip6 '- recovery after commit' $null
$env:AIBA_CI_INTERRUPT = 'after-commit'
try { $from = Run-Update $feed6 } finally { Remove-Item Env:AIBA_CI_INTERRUPT }
$until = (Get-Date).AddSeconds(240)
$commitHelper = $null
do {
  Start-Sleep 1
  $entry = (Get-ItemProperty $runKey -Name $App).$App
  if ($entry -match '^"([^"]+\\recover\.exe)" --recover-update$') {
    $candidate = $Matches[1]
    $txn = Split-Path $candidate -Parent
    if ((Test-Path -LiteralPath (Join-Path $txn 'committed')) -and
        (Select-String -LiteralPath $ulog -SimpleMatch 'CI after-commit' -Quiet -ErrorAction SilentlyContinue)) {
      $commitHelper = $candidate
      break
    }
  }
} while ((Get-Date) -lt $until)
if (-not $commitHelper -or (Get-FileHash -LiteralPath $commitHelper).Hash -ne $oldHash) { Fail 'missing committed recovery helper' }
Stop-App
$from = @(LogLines).Count
Start-Process -FilePath $commitHelper -ArgumentList '--recover-update' | Out-Null
if (-not (Wait-Log $from '已更新到 99.5.0' 90)) { Fail 'no success after committed recovery' }
if ((Ver $exe) -ne '99.5.0' -or ((Get-ItemProperty $runKey -Name $App).$App -ne $reg0)) { Fail 'bad committed install' }
$until = (Get-Date).AddSeconds(90)
while ((Test-Path -LiteralPath $txn) -and (Get-Date) -lt $until) { Start-Sleep 1 }
if (Test-Path -LiteralPath $txn) { Fail 'committed recovery work left behind' }
Write-Host 'OK: post-commit recovery, announcement and cleanup'
Stop-App
Dump

# 手动触发 CI 时，用正式检查逻辑只读查询真实发布，不下载安装。
if ($env:GITHUB_EVENT_NAME -eq 'workflow_dispatch') {
  & "$root\TreeTests.exe" $App $Prefix
  if ($LASTEXITCODE) { Fail 'live GitHub release check failed' }
}
Write-Host "UPDATE TEST PASSED ($App)"
