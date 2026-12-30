# AI 开机动画 · 合并版 —— 安装 / 重新编译
# 编译 src\AIBootAnimations.cs → 项目根目录的 AIBootAnimations.exe（和 assets\ 放在一起）
# → 第一次安装时把原版四个小程序（Claude / GPT / Gemini / DeepSeek 开机动画）的设置迁移过来；
#   发现装着原版时先列出来问一句，同意了才用它们自带的 uninstall.ps1 卸掉（免得同一个窗口上叠两层动画）
# → 设为开机自启 → 启动并弹出设置窗口。
# 不会修改 Claude、ChatGPT、Antigravity、DeepSeek Harness 的任何文件。
# 用法：powershell -ExecutionPolicy Bypass -File install.ps1
#   -OnlyAssets：只下载缺的动画素材，不编译不安装
#   -RemoveOld / -KeepOld：不问，直接卸掉 / 保留原版小程序（给脚本和自动测试用）
param([switch]$OnlyAssets, [switch]$RemoveOld, [switch]$KeepOld)
$ErrorActionPreference = 'Stop'
$name = 'AIBootAnimations'
$root = $PSScriptRoot
$exe = Join-Path $root "$name.exe"
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $run)) { New-Item -Path $run -Force | Out-Null }   # 有的电脑上这个键本来不存在

# 0. 动画素材（intro.mp4 / loop.mp4 / loop-x2.mp4）不放在本仓库里：缺的话从原作者仓库的 Release 下载对应的 Windows 包，
#    原样取出（文件一个字节都不改）。素材的授权和来源见 assets\<应用>\LICENSE.md、CREDITS.md
#    still = $true 表示这个 tag 的包里带 intro-last.png：旧安装缺这张图时会重新下一次包，本地开屏视频跟包里一模一样才补图
#    （单独版发了带图的新版后，把 tag 升上去、still 改成 $true）
$releases = [ordered]@{
  claude      = @{ tag = 'v1.2.6';        zip = 'ClaudeBootAnimation-Windows.zip';      still = $false }
  gpt         = @{ tag = 'gpt-v1.2.5';    zip = 'GPTBootAnimation-Windows.zip';         still = $false }
  antigravity = @{ tag = 'gemini-v1.4.1'; zip = 'AntigravityBootAnimation-Windows.zip'; still = $true }
  deepseek    = @{ tag = 'deepseek-v1.0.1'; zip = 'DeepSeekBootAnimation-Windows.zip';  still = $false }
}
$media = @('intro.mp4', 'loop.mp4', 'loop-x2.mp4')
foreach ($k in $releases.Keys) {
  $dst = Join-Path $root "assets\$k"
  $r = $releases[$k]
  $needMedia = [bool]($media | Where-Object { -not (Test-Path (Join-Path $dst $_) -PathType Leaf) })
  # 换过视频、补不了图的，记下 tag 和当时本地 intro.mp4 的 sha256（intro-last.skip）：两样都没变就不再为这张图重下 50MB
  $skipMark = Join-Path $dst 'intro-last.skip'
  $needStill = $r.still -and -not (Test-Path (Join-Path $dst 'intro-last.png') -PathType Leaf)
  if ($needStill -and -not $needMedia -and (Test-Path $skipMark -PathType Leaf)) {
    try {
      $mark = "$(Get-Content $skipMark -Raw)".Trim()
      if ($mark -and $mark -eq "$($r.tag)|$((Get-FileHash (Join-Path $dst 'intro.mp4') -Algorithm SHA256).Hash)") { $needStill = $false }
    } catch { }   # 标记读不了就当没有
  }
  if (-not $needMedia -and -not $needStill) { continue }
  $url = "https://github.com/wynneceles/ai-boot-animations/releases/download/$($r.tag)/$($r.zip)"
  $tmp = Join-Path $env:TEMP ('aiba-' + [guid]::NewGuid().ToString('N'))
  try {
    New-Item -ItemType Directory -Force -Path $tmp, $dst | Out-Null
    Write-Host "下载 $k 的动画素材（原作者 Release $($r.tag)，约 50MB）…"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile "$tmp\pkg.zip"
    Expand-Archive -Path "$tmp\pkg.zip" -DestinationPath "$tmp\x" -Force
    $assets = Get-ChildItem "$tmp\x" -Recurse -Directory -Filter assets | Select-Object -First 1
    if (-not $assets) { throw "包里没有 assets 目录" }
    $files = @($media)
    $stillSrc = Join-Path $assets.FullName 'intro-last.png'
    if (Test-Path $stillSrc -PathType Leaf) { $files += 'intro-last.png' } elseif (-not $needMedia) { throw "包里没有 intro-last.png" }
    foreach ($f in $files) { if (-not (Test-Path (Join-Path $assets.FullName $f) -PathType Leaf)) { throw "包里缺 $f" } }
    if ($needMedia) {
      # 新装：视频本来就不全，直接取；开屏最后一帧是可选的，取不到不挡安装
      foreach ($f in $media) { Copy-Item (Join-Path $assets.FullName $f) $dst -Force }
      if ($files -contains 'intro-last.png') {
        try { Copy-Item $stillSrc $dst -Force } catch { Write-Warning "取 $k 的开屏最后一帧没成功：$($_.Exception.Message)" }
      }
    } else {
      # 旧安装补图：视频一个都不动，只加这张图。本地 intro.mp4 跟包里的一模一样（没换过的原版视频）才补，
      # 换过开屏视频的不补：图是原版开屏的最后一帧，配不上自换的视频
      $localIntro = Join-Path $dst 'intro.mp4'
      $localHash = (Get-FileHash $localIntro -Algorithm SHA256).Hash
      if ($localHash -ne (Get-FileHash (Join-Path $assets.FullName 'intro.mp4') -Algorithm SHA256).Hash) {
        try { Set-Content $skipMark "$($r.tag)|$localHash" } catch { }
        throw "本地的 intro.mp4 跟 $($r.tag) 里的不一样（换过开屏视频，或者是更早版本的视频），不补图"
      }
      # 程序看到 intro.mp4 比图新 2 秒以上就当换过视频、不用图；内容已经核对一致，把图的时间对齐到本地视频。
      # 先在临时名上对齐好再改成正式名：中途失败不会留下一张用不了、下次又不再补的图
      $part = Join-Path $dst ('intro-last.png.' + [guid]::NewGuid().ToString('N') + '.part')
      try {
        Copy-Item $stillSrc $part -Force
        (Get-Item $part).LastWriteTimeUtc = (Get-Item $localIntro).LastWriteTimeUtc
        Move-Item $part (Join-Path $dst 'intro-last.png') -Force
      } finally { Remove-Item $part -Force -ErrorAction SilentlyContinue }
      Remove-Item $skipMark -Force -ErrorAction SilentlyContinue
    }
  } catch {
    if ($needMedia) { throw }
    Write-Warning "没给 $k 补开屏最后一帧：$($_.Exception.Message)。先接着装；「背景停在开屏最后一帧」会退回放循环"
  } finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
# 只补缺失的款式，不覆盖用户替换的视频。
$variants = @(
  @{ Key = 'gpt'; Suffix = 'sword'; Title = 'GPT「龙娘拔剑」'; Release = @{ tag = 'gpt-v1.5.0'; zip = 'GPTBootAnimation-Windows.zip' } },
  @{ Key = 'antigravity'; Suffix = 'moon'; Title = 'Gemini「月下舞剑」'; Release = $releases.antigravity }
)
foreach ($variant in $variants) {
  $suffix = $variant.Suffix
  $variantFiles = @("intro_$suffix.mp4", "loop_$suffix.mp4", "loop_$suffix-x2.mp4", "intro_$suffix-last.png")
  $variantDir = Join-Path $root "assets\$($variant.Key)"
  $variantMissing = @($variantFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $variantDir $_) -PathType Leaf) })
  if ($variantMissing.Count -gt 0) {
    $tmp = Join-Path $env:TEMP ('aiba-' + [guid]::NewGuid().ToString('N'))
    try {
      New-Item -ItemType Directory -Force -Path $tmp, $variantDir | Out-Null
      Write-Host "下载 $($variant.Title)素材（原作者 Release $($variant.Release.tag)）…"
      [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
      $ProgressPreference = 'SilentlyContinue'
      Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/wynneceles/ai-boot-animations/releases/download/$($variant.Release.tag)/$($variant.Release.zip)" -OutFile "$tmp\pkg.zip"
      Expand-Archive -LiteralPath "$tmp\pkg.zip" -DestinationPath "$tmp\x" -Force
      $assets = Get-ChildItem -LiteralPath "$tmp\x" -Recurse -Directory -Filter assets | Select-Object -First 1
      if (-not $assets) { throw "包里没有 assets 目录" }
      foreach ($f in $variantFiles) { if (-not (Test-Path -LiteralPath (Join-Path $assets.FullName $f) -PathType Leaf)) { throw "包里缺 $f" } }
      # 尾图和连放两遍版是从对应视频做出来的：本地视频跟包里一样（或者本来就缺、这次一起补）才补，
      # 用户换过自己的 intro_$suffix / loop_$suffix 就不补，免得官方的图 / 连放版盖过自己的视频
      $from = @{ "intro_$suffix-last.png" = "intro_$suffix.mp4"; "loop_$suffix-x2.mp4" = "loop_$suffix.mp4" }
      $copy = @()
      foreach ($f in @("intro_$suffix.mp4", "loop_$suffix.mp4")) { if ($variantMissing -contains $f) { $copy += $f } }
      foreach ($f in @("intro_$suffix-last.png", "loop_$suffix-x2.mp4")) {
        if (-not ($variantMissing -contains $f)) { continue }
        $v = $from[$f]
        if ($copy -contains $v -or (Get-FileHash -LiteralPath (Join-Path $variantDir $v) -Algorithm SHA256).Hash -eq (Get-FileHash -LiteralPath (Join-Path $assets.FullName $v) -Algorithm SHA256).Hash) { $copy += $f }
        else { Write-Warning "本地的 $v 换过，不补 $f" }
      }
      # 先复制成临时名、核对大小再改成正式名：中途失败不会留下下次被当成完整的半截文件。视频先放，派生文件后放（程序按修改时间判断是否过期）
      foreach ($f in $copy) {
        $src = Join-Path $assets.FullName $f
        $part = Join-Path $variantDir ($f + '.' + [guid]::NewGuid().ToString('N') + '.part')
        try {
          Copy-Item -LiteralPath $src -Destination $part -Force
          if ((Get-Item -LiteralPath $part).Length -ne (Get-Item -LiteralPath $src).Length) { throw "复制 $f 不完整" }
          if ($f -like '*-last.png' -or $f -like '*-x2.mp4') { (Get-Item -LiteralPath $part).LastWriteTimeUtc = [DateTime]::UtcNow.AddMinutes(1) }
          Move-Item -LiteralPath $part -Destination (Join-Path $variantDir $f) -Force
        } finally { Remove-Item -LiteralPath $part -Force -ErrorAction SilentlyContinue }
      }
    } catch {
      Write-Warning "没取到 $($variant.Title)素材：$($_.Exception.Message)。先接着装，缺少的款式会退回默认动画"
    } finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
  }
}
foreach ($k in $releases.Keys) {
  foreach ($f in @('intro.mp4', 'loop.mp4')) {
    if (-not (Test-Path (Join-Path $root "assets\$k\$f"))) { throw "缺少素材 assets\$k\$f" }
  }
}
if ($OnlyAssets) { Write-Host '动画素材已就绪。'; return }

# 1. 停掉正在运行的合并版，再编译
Get-Process $name -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process $name -ErrorAction SilentlyContinue | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300
& "$root\build.ps1"

# 2. 原版小程序：先迁移设置（合并版还没有这份设置时），再问用户要不要卸掉
$cfgDir = Join-Path $env:APPDATA $name
New-Item -ItemType Directory -Force -Path $cfgDir | Out-Null
$old = [ordered]@{ claude = 'ClaudeBootAnimation'; gpt = 'GPTBootAnimation'; antigravity = 'AntigravityBootAnimation'; deepseek = 'DeepSeekBootAnimation' }
$found = @()
foreach ($k in $old.Keys) {
  $n = $old[$k]
  $src = Join-Path $env:APPDATA "$n\config.json"
  $dst = Join-Path $cfgDir "$k.json"
  if ((Test-Path $src) -and -not (Test-Path $dst)) { Copy-Item $src $dst; Write-Host "已迁移 $n 的设置 → $dst" }
  $reg = (Get-ItemProperty -Path $run -Name $n -ErrorAction SilentlyContinue).$n
  if ($reg -or (Get-Process $n -ErrorAction SilentlyContinue)) { $found += $k }
}
if ($found.Count -gt 0) {
  $names = ($found | ForEach-Object { $old[$_] }) -join '、'
  if ($RemoveOld) { $yes = $true }
  elseif ($KeepOld) { $yes = $false }
  else {
    Write-Host ''
    Write-Host "发现已经装着原版小程序：$names"
    Write-Host '合并版已经包含它们的动画。两个都开着的话，同一个窗口上会叠两层动画。'
    $ans = Read-Host '要卸掉这些原版吗？设置已经迁移过来了 [Y/n]'
    $yes = ($ans -eq '' -or $ans -match '^[yY]')
  }
  foreach ($k in $found) {
    $n = $old[$k]
    if (-not $yes) { continue }
    $reg = (Get-ItemProperty -Path $run -Name $n -ErrorAction SilentlyContinue).$n
    $oldDir = if ($reg) { Split-Path ($reg.Trim('"')) -Parent } else { $null }
    if ($oldDir -and (Test-Path (Join-Path $oldDir 'uninstall.ps1'))) {
      & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $oldDir 'uninstall.ps1') -Quiet
      Write-Host "已卸载原版 $n（$oldDir）"
    } else {
      Get-Process $n -ErrorAction SilentlyContinue | Stop-Process -Force
      Remove-ItemProperty -Path $run -Name $n -ErrorAction SilentlyContinue
      Write-Host "已停掉原版 $n"
    }
  }
  if (-not $yes) {
    Write-Host "保留了原版：$names。建议在合并版的「启动设置」里关掉对应的应用，免得叠两层。"
  }
}

# 3. 开机自启 + 启动
Set-ItemProperty -Path $run -Name $name -Value "`"$exe`""
Start-Process $exe -ArgumentList '--settings'
Write-Host ''
Write-Host "装好了：$exe"
Write-Host '   右下角托盘只有一个图标（Claude 的三颗金色小星星）：左键打开「启动设置」；右键先选应用，再调那个应用的动画。'
Write-Host '   设置文件：%APPDATA%\AIBootAnimations\settings.json；日志：%LOCALAPPDATA%\AIBootAnimations\log.txt'
