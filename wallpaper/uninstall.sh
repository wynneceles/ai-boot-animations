#!/bin/zsh
set -eu
setopt pipefail
source "${0:A:h}/tools/services.sh"
cd /
lock_install
trap 'rm -f "$lock"' EXIT
trap 'exit 1' HUP INT TERM
find_agents
manual='请到「系统设置 → 墙纸 / 屏幕保护程序」手动选回，接回缺席的显示器后重试。'
bin="$app/Contents/MacOS/AIWallpaper"
[[ -x "$bin" && "$(plutil -extract AIWallpaperBackupVersion raw -o - "$app/Contents/Info.plist")" == 1 ]] ||
  fail "缺少支持恢复核对的 AI Wallpaper，已保留安装文件。$manual"
"$bin" --prepare-upgrade || fail "无法保全旧备份。$manual"
stop_services || fail "无法确认服务与进程已停，已中止卸载。$manual"
"$bin" --restore-and-quit || fail "恢复未完成，安装文件和剩余备份已保留。$manual"
for file in "${(@v)agent_files}"; do rm -f "$file"; done
rm -rf "$app" "$saver" "$support"
defaults delete "$label" 2>/dev/null || true
echo "壁纸与屏保已核对，AI Wallpaper 已卸载。"
