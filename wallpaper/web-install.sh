#!/bin/zsh
# 一行命令安装 AI Wallpaper（不用装 Xcode 命令行工具）：
#   curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/wallpaper/web-install.sh | zsh
# 从 GitHub Releases 下载编好的通用版程序（Apple 芯片 / Intel 都能用），再走 install.sh 安装
set -e
setopt pipefail
# 和其他版本共用一个仓库：固定指向自己的版本号（发新版时与 VERSION 同步修改）
TAG="wallpaper-v1.0.2"
VER="${TAG#wallpaper-v}"
[[ "$VER" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "错误：版本号格式无效（$VER）" >&2; exit 1; }
URL="https://github.com/wynneceles/ai-boot-animations/releases/download/$TAG/AIWallpaper-mac-v$VER.zip"
[[ "$(uname)" == Darwin ]] || { echo "只支持 macOS" >&2; exit 1; }
MAJOR=$(sw_vers -productVersion | cut -d. -f1)
(( MAJOR >= 13 )) || { echo "需要 macOS 13 或更新，你的是 $(sw_vers -productVersion)" >&2; exit 1; }
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT
echo "⬇️  正在下载 AI Wallpaper（约 60MB）…"
curl -fL --progress-bar -o "$TMP/pkg.zip" "$URL"
ditto -x -k "$TMP/pkg.zip" "$TMP/pkg"
[[ -f "$TMP/pkg/AIWallpaper/install.sh" ]] || { echo "错误：下载包缺少 install.sh" >&2; exit 1; }
[[ -d "$TMP/pkg/AIWallpaper/AI Wallpaper.app" ]] || { echo "错误：下载包缺少 AI Wallpaper.app" >&2; exit 1; }
[[ -d "$TMP/pkg/AIWallpaper/AI Wallpaper.saver" ]] || { echo "错误：下载包缺少 AI Wallpaper.saver" >&2; exit 1; }
zsh "$TMP/pkg/AIWallpaper/install.sh"
