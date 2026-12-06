# install.sh / uninstall.sh 共用。仅处理当前用户、两个确切标签和两个进程名。
label=io.github.celestewynne0506-pixel.ai-wallpaper
old_label=local.xiaoke.wallpaper
gui="gui/$(id -u)"
app="$HOME/Applications/AI Wallpaper.app"
saver="$HOME/Library/Screen Savers/AI Wallpaper.saver"
agents="$HOME/Library/LaunchAgents"
agent="$agents/$label.plist"
support="$HOME/Library/Application Support/AI Wallpaper"
names='(AIWallpaper|XiaokeWallpaper)'
typeset -A agent_files

fail() { print -ru2 -- "$*"; exit 1; }

lock_install() {
  lock="${TMPDIR:-/tmp}/$label.$UID.lock"
  shlock -p $$ -f "$lock" || fail "另一个安装或卸载正在运行"
}

find_agents() {
  local file id
  for file in "$agents"/*.plist(N); do
    id=$(plutil -extract Label raw -o - "$file" 2>/dev/null) || continue
    [[ "$id" == "$label" || "$id" == "$old_label" ]] || continue
    [[ -z "${agent_files[$id]:-}" ]] || fail "登录代理标签重复：$id"
    agent_files[$id]=$file
  done
  [[ ! -e "$agent" || "${agent_files[$label]:-}" == "$agent" ]] || fail "安装位置存在其他登录代理：$agent"
}

loaded() {
  local result
  result=$(LC_ALL=C launchctl print "$gui/$1" 2>&1) && return 0
  [[ "$result" == *"Could not find service \"$1\""* ]] || fail "无法核对登录代理 $1：$result"
  return 1
}

stop_services() {
  local id rc
  for id in "$label" "$old_label"; do
    if loaded "$id"; then launchctl bootout "$gui/$id" || return 1; fi
  done
  pkill -TERM -u "$UID" -x "$names" || { rc=$?; (( rc == 1 )) || return 1; }
  for tick in {1..50}; do
    if ! loaded "$label" && ! loaded "$old_label"; then
      pgrep -u "$UID" -x "$names" >/dev/null || { rc=$?; (( rc == 1 )) && return 0; return 1; }
    fi
    sleep 0.2
  done
  print -ru2 -- "登录代理或壁纸进程在 10 秒内未停止"
  return 1
}
