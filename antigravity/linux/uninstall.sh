#!/usr/bin/env bash
# 彻底卸载 Antigravity 开机动画（Linux 版）。Antigravity 本体从来没被改过。
# Copyright (C) 2026 wynneceles
# Licensed under the GNU General Public License v3 (see repository LICENSE).

set -euo pipefail

FROM_APP=0
SKIP_PID=""
while [ "$#" -gt 0 ]; do
    case "$1" in
        --from-app)
            FROM_APP=1
            shift
            ;;
        --skip-pid)
            if [ "$#" -ge 2 ]; then
                SKIP_PID="$2"
                shift 2
            else
                echo "错误：--skip-pid 缺少参数" >&2
                exit 2
            fi
            ;;
        --skip-pid=*)
            SKIP_PID="${1#--skip-pid=}"
            shift
            ;;
        *)
            shift
            ;;
    esac
done

if [ "$FROM_APP" -eq 0 ]; then
    if command -v gdbus >/dev/null 2>&1; then
        gdbus call --session \
            --dest io.github.wynneceles.AntigravityBootAnimation \
            --object-path /io/github/wynneceles/AntigravityBootAnimation/Control \
            --method io.github.wynneceles.AntigravityBootAnimation.Quit >/dev/null 2>&1 || true
    fi
    if command -v systemctl >/dev/null 2>&1; then
        systemctl --user stop antigravity-boot-animation.service >/dev/null 2>&1 || true
    fi
    sleep 0.3
    pkill -f 'antigravity-boot-animation/src/main.py' 2>/dev/null || true
elif [ -n "$SKIP_PID" ] && command -v pgrep >/dev/null 2>&1; then
    for pid in $(pgrep -f 'antigravity-boot-animation/src/main.py' 2>/dev/null || true); do
        if [ "$pid" != "$SKIP_PID" ] && [ "$pid" != "$$" ]; then
            kill -TERM "$pid" 2>/dev/null || true
        fi
    done
fi

if command -v gdbus >/dev/null 2>&1; then
    gdbus call --session \
        --dest org.kde.KWin \
        --object-path /Scripting \
        --method org.kde.kwin.Scripting.unloadScript \
        "antigravity-boot-animation" >/dev/null 2>&1 || true
fi

XDG_DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
XDG_CONFIG_HOME="${XDG_CONFIG_HOME:-$HOME/.config}"
XDG_CACHE_HOME="${XDG_CACHE_HOME:-$HOME/.cache}"
XDG_STATE_HOME="${XDG_STATE_HOME:-$HOME/.local/state}"
EXT_UUID="antigravity-boot-animation@wynneceles.github.io"

find_python() {
    for candidate in "${AGBA_PYTHON:-}" "$(command -v python3 2>/dev/null || true)" /usr/bin/python3 /usr/local/bin/python3; do
        [ -n "$candidate" ] && [ -x "$candidate" ] || continue
        if "$candidate" -c "import ast, json, sys" >/dev/null 2>&1; then
            printf '%s\n' "$candidate"
            return 0
        fi
    done
    return 1
}

find_system_tool() {
    local name="$1"
    for cand in "/usr/bin/$name" "/usr/local/bin/$name" "/bin/$name" "$(command -v "$name" 2>/dev/null || true)"; do
        [ -n "$cand" ] && [ -x "$cand" ] && { printf '%s\n' "$cand"; return 0; }
    done
    return 1
}

has_gnome_shell_schema() {
    [ -n "${GSETTINGS_BIN:-}" ] || return 1
    env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND "$GSETTINGS_BIN" list-schemas 2>/dev/null | grep -Fx 'org.gnome.shell' >/dev/null
}

update_gsettings_ext_list() {
    local key="$1"
    local op="$2"
    local uuid="$3"
    local cur=""
    local rc=0
    cur=$(env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND "$GSETTINGS_BIN" get org.gnome.shell "$key" 2>&1) || rc=$?
    if [ "$rc" -ne 0 ]; then
        echo "错误：读取 org.gnome.shell $key 失败，跳过写入以防清空现有扩展：$cur" >&2
        return 1
    fi
    local py_out=""
    local py_rc=0
    py_out=$("$PY_BIN" -c '
import ast, sys
raw = sys.argv[1].strip()
op = sys.argv[2]
uuid = sys.argv[3]
if raw.startswith("@as "):
    raw = raw[4:].strip()
try:
    parsed = ast.literal_eval(raw)
except Exception as exc:
    print(f"解析失败 ({raw!r}): {exc}", file=sys.stderr)
    sys.exit(1)
if not isinstance(parsed, list) or not all(isinstance(x, str) for x in parsed):
    print(f"格式不是字符串列表 ({raw!r})", file=sys.stderr)
    sys.exit(1)
items = list(parsed)
changed = False
if op == "add":
    if uuid not in items:
        items.append(uuid)
        changed = True
elif op == "remove":
    filtered = [x for x in items if x != uuid]
    if len(filtered) != len(items):
        items = filtered
        changed = True
else:
    sys.exit(2)
if not changed:
    sys.exit(0)
print("@as []" if not items else "[" + ", ".join(repr(x) for x in items) + "]")
' "$cur" "$op" "$uuid") || py_rc=$?
    if [ "$py_rc" -ne 0 ]; then
        echo "错误：解析 org.gnome.shell $key 失败，跳过写入以防清空现有扩展。" >&2
        return 1
    fi
    if [ -n "$py_out" ]; then
        if ! env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND "$GSETTINGS_BIN" set org.gnome.shell "$key" "$py_out" >/dev/null 2>&1; then
            echo "错误：写入 org.gnome.shell $key 失败。" >&2
            return 1
        fi
    fi
    return 0
}

PY_BIN=$(find_python || true)
EXT_STATE_FILE="$XDG_STATE_HOME/antigravity-boot-animation/gnome-ext-state.json"
RESTORE_ENABLED=0
RESTORE_DISABLED=0
if [ -f "$EXT_STATE_FILE" ] && [ -n "$PY_BIN" ]; then
    read -r RESTORE_ENABLED RESTORE_DISABLED < <("$PY_BIN" -c '
import json, sys
try:
    with open(sys.argv[1], encoding="utf-8") as fh:
        data = json.load(fh)
    print(1 if bool(data.get("in_enabled")) else 0, 1 if bool(data.get("in_disabled")) else 0)
except Exception:
    print("0 0")
' "$EXT_STATE_FILE") || { RESTORE_ENABLED=0; RESTORE_DISABLED=0; }
fi

GNOME_EXT_BIN=$(find_system_tool gnome-extensions || true)
GSETTINGS_BIN=$(find_system_tool gsettings || true)
if [ -n "$GNOME_EXT_BIN" ]; then
    env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND "$GNOME_EXT_BIN" disable "$EXT_UUID" >/dev/null 2>&1 || true
fi
GNOME_RESTORE_FAILED=0
if has_gnome_shell_schema; then
    if [ -z "$PY_BIN" ]; then
        echo "错误：未找到 Python 3，跳过修改 org.gnome.shell 扩展配置以防清空现有扩展。" >&2
        GNOME_RESTORE_FAILED=1
    else
        if [ "$RESTORE_ENABLED" -eq 1 ] && [ -d "/usr/share/gnome-shell/extensions/$EXT_UUID" ]; then
            if ! update_gsettings_ext_list enabled-extensions add "$EXT_UUID"; then
                GNOME_RESTORE_FAILED=1
            fi
        else
            if ! update_gsettings_ext_list enabled-extensions remove "$EXT_UUID"; then
                GNOME_RESTORE_FAILED=1
            fi
        fi
        if [ "$RESTORE_DISABLED" -eq 1 ]; then
            if ! update_gsettings_ext_list disabled-extensions add "$EXT_UUID"; then
                GNOME_RESTORE_FAILED=1
            fi
        else
            if ! update_gsettings_ext_list disabled-extensions remove "$EXT_UUID"; then
                GNOME_RESTORE_FAILED=1
            fi
        fi
    fi
elif [ -f "$EXT_STATE_FILE" ]; then
    if [ -z "${GSETTINGS_BIN:-}" ]; then
        echo "错误：存在 GNOME 扩展状态记录，但未找到 gsettings，无法恢复扩展列表。" >&2
    else
        echo "错误：存在 GNOME 扩展状态记录，但无法访问 org.gnome.shell 配置架构，无法恢复扩展列表。" >&2
    fi
    GNOME_RESTORE_FAILED=1
fi

if [ "$GNOME_RESTORE_FAILED" -ne 0 ]; then
    echo "卸载未完成：恢复 GNOME 扩展状态失败，已保留扩展目录与状态记录以便重试。" >&2
    exit 1
fi

rm -f "$XDG_CONFIG_HOME/autostart/antigravity-boot-animation.desktop"
rm -f "$XDG_DATA_HOME/applications/antigravity-boot-animation.desktop"
rm -f "$HOME/.local/bin/antigravity-boot-animation"
rm -f "$XDG_DATA_HOME/icons/hicolor/128x128/apps/antigravity-boot-animation.png"
rm -rf "$XDG_DATA_HOME/gnome-shell/extensions/$EXT_UUID"
rm -rf "$XDG_DATA_HOME/antigravity-boot-animation"
rm -rf "$XDG_CONFIG_HOME/antigravity-boot-animation"
rm -rf "$XDG_CACHE_HOME/antigravity-boot-animation"
rm -rf "$XDG_STATE_HOME/antigravity-boot-animation"

if command -v gtk-update-icon-cache >/dev/null 2>&1; then
    gtk-update-icon-cache -f -t "$XDG_DATA_HOME/icons/hicolor" >/dev/null 2>&1 || true
fi

if [ "$FROM_APP" -eq 0 ]; then
    echo "已卸载干净。"
fi
