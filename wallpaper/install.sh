#!/bin/zsh
set -eu
setopt pipefail
cd "${0:A:h}"
source tools/services.sh
lock_install
trap 'rm -f "$lock"' EXIT
trap 'exit 1' HUP INT TERM
src=.
if [[ -f Sources/main.swift ]]; then ./build.sh; src=build; fi
mkdir -p "${app:h}" "${saver:h}" "$agents" "$support/tools"
find_agents

# 每份新件暂存在目标同卷；旧件一旦移走，old 就是回滚依据。
targets=("$app" "$saver" "$agent" "$support/uninstall.sh" "$support/tools/services.sh")
new_count=${#targets}
for file in "${(@v)agent_files}"; do [[ "$file" == "$agent" ]] || targets+=("$file"); done
typeset -a stages placed previously_loaded
stopping=0
starting=0
done_install=0
finish() {
  local rc=$? i id failed=0
  trap - EXIT HUP INT TERM
  unsetopt errexit
  if (( stopping && !done_install )); then
    if (( starting )); then stop_services || failed=1; fi
    if (( !failed )); then
      for (( i=${#targets}; i>=1; --i )); do
        if [[ -e "${stages[i]}/old" || -L "${stages[i]}/old" ]]; then
          if [[ -e "${targets[i]}" || -L "${targets[i]}" ]]; then rm -rf "${targets[i]}" || { failed=1; continue; }; fi
          mv "${stages[i]}/old" "${targets[i]}" || failed=1
        elif [[ "${placed[i]:-}" == yes ]]; then
          rm -rf "${targets[i]}" || failed=1
        fi
      done
      if (( !failed )); then
        for id in "${previously_loaded[@]}"; do
          loaded "$id" || launchctl bootstrap "$gui" "${agent_files[$id]}" || failed=1
        done
      fi
    fi
  fi
  if (( failed )); then print -ru2 -- "回滚未完成，请检查备份：${stages[*]}"; rc=1
  else
    for file in "${stages[@]}"; do rm -rf "$file" || rc=1; done
  fi
  rm -f "$lock"
  exit $rc
}
trap finish EXIT
for file in "${targets[@]}"; do stages+=("$(mktemp -d "${file:h}/.AIWallpaper.XXXXXXXX")"); done
new_app="${stages[1]}/${app:t}"
new_saver="${stages[2]}/${saver:t}"
new_agent="${stages[3]}/${agent:t}"
install -m 755 uninstall.sh "${stages[4]}/uninstall.sh"
install -m 644 tools/services.sh "${stages[5]}/services.sh"
for bundle in "$new_app" "$new_saver"; do
  ditto "$src/${bundle:t}" "$bundle"
  codesign --verify --strict --deep "$bundle"
done
bin="$new_app/Contents/MacOS/AIWallpaper"
[[ -x "$bin" && -x "$new_saver/Contents/MacOS/AIWallpaperSaver" ]] || fail "暂存包缺少可执行文件"
for name in claude gpt gptsword gemini deepseek; do
  for ext in mp4 png; do [[ -s "$new_app/Contents/Resources/$name.$ext" ]] || fail "缺少 $name.$ext"; done
done
[[ -s "$new_saver/Contents/Resources/loop.mp4" ]] || fail "屏保缺少视频"
[[ "$(plutil -extract CFBundleIdentifier raw -o - "$new_app/Contents/Info.plist")" == "$label" &&
   "$(plutil -extract CFBundleIdentifier raw -o - "$new_saver/Contents/Info.plist")" == "$label.saver" &&
   "$(plutil -extract AIWallpaperBackupVersion raw -o - "$new_app/Contents/Info.plist")" == 1 ]] || fail "安装包标识不匹配"

plutil -create xml1 "$new_agent"
plutil -insert Label -string "$label" "$new_agent"
plutil -insert ProgramArguments -xml '<array/>' "$new_agent"
plutil -insert ProgramArguments.0 -string "$app/Contents/MacOS/AIWallpaper" "$new_agent"
plutil -insert RunAtLoad -bool YES "$new_agent"
plutil -insert KeepAlive -xml '<dict><key>SuccessfulExit</key><false/></dict>' "$new_agent"
plutil -lint "$new_agent" >/dev/null

for id in "$label" "$old_label"; do
  if loaded "$id"; then
    [[ -f "${agent_files[$id]:-}" ]] || fail "找不到已加载代理的原文件：$id"
    previously_loaded+=("$id")
  fi
done
"$bin" --prepare-upgrade
stopping=1
stop_services || fail "无法确认服务已停，安装中止"
for (( i=1; i<=${#targets}; ++i )); do
  file=${targets[i]}
  if [[ -e "$file" || -L "$file" ]]; then mv "$file" "${stages[i]}/old"; fi
  if (( i <= new_count )); then
    placed[i]=yes
    mv "${stages[i]}/${file:t}" "$file"
  fi
done
starting=1
launchctl bootstrap "$gui" "$agent"
loaded "$label" || fail "新登录代理未加载"
done_install=1
echo "已安装 AI Wallpaper。点菜单栏「壁纸」可以分别选择桌面和屏保动画。"
