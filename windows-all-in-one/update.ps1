# 只在全新的暂存目录构建。目录切换由正在运行的版本负责，不执行包里的替换逻辑。
param([switch]$Build, [string]$Out, [switch]$UpdateCI)
$ErrorActionPreference = 'Stop'
try {
  if (-not $Build -or -not $Out -or (Test-Path -LiteralPath $Out)) { throw '需要新的 -Build -Out 目录' }
  Copy-Item -LiteralPath $PSScriptRoot -Destination $Out -Recurse -Force
  & (Join-Path $Out 'build.ps1') -UpdateCI:$UpdateCI
  if (-not (Test-Path -LiteralPath (Join-Path $Out 'AIBootAnimations.exe') -PathType Leaf)) { throw '未生成新程序' }
  exit 0
} catch {
  Write-Host "新版本编译失败 $($_.Exception.Message)"
  exit 1
}
