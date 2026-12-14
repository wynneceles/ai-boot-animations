#!/bin/zsh
# Replace only the installed Antigravity helper. Keep preferences and login item in place.
set -euo pipefail
cd "${0:A:h}"
name=AntigravityBootAnimation
label=io.github.celestewynne0506-pixel.antigravity-boot-animation
domain="gui/$(id -u)"
src="../antigravity/build/$name.app"
dest="$HOME/Applications/$name.app"
plist="$HOME/Library/LaunchAgents/$label.plist"
support="$HOME/Library/Application Support"
root="$support/AI Boot Remaster/Backups"
[[ -d "$dest" && ! -L "$dest" && -f "$plist" && ! -L "$plist" ]]
[[ "$(plutil -extract Label raw "$plist")" == "$label" ]]
[[ "$(plutil -extract ProgramArguments.0 raw "$plist")" == "$dest/Contents/MacOS/$name" ]]
for bundle in "$dest" "$src"; do
  [[ "$(plutil -extract CFBundleIdentifier raw "$bundle/Contents/Info.plist")" == "$label" ]]
  codesign --verify --strict --deep "$bundle"
done
launchctl print "$domain/$label" >/dev/null
mkdir -p "$root"
backup=$(mktemp -d "$root/Gemini-$(date +%Y%m%d-%H%M%S)-XXXXXX")
print "Backup $backup"
ditto "$src" "$backup/$name.new"
codesign --verify --strict --deep "$backup/$name.new"
for file in intro loop; do
  cmp "build/antigravity/$file.mp4" "$backup/$name.new/Contents/Resources/$file.mp4"
done
cp -p "$plist" "$backup/agent.plist"
if [[ -f "$support/$name/config.json" ]]; then
  cp -p "$support/$name/config.json" "$backup/config.json"
fi

cat > "$backup/restore.command" <<'RESTORE'
#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
name=AntigravityBootAnimation
label=io.github.celestewynne0506-pixel.antigravity-boot-animation
domain="gui/$(id -u)"
dest="$HOME/Applications/$name.app"
plist="$HOME/Library/LaunchAgents/$label.plist"
[[ -f "$plist" && ! -L "$plist" && ! -L "$dest" ]]
if [[ -d "$name.previous" ]]; then
  codesign --verify --strict --deep "$name.previous"
  [[ ! -e "$name.replaced" ]]
  if [[ -d "$dest" ]]; then
    [[ "$(plutil -extract CFBundleIdentifier raw "$dest/Contents/Info.plist")" == "$label" ]]
  fi
  if launchctl print "$domain/$label" >/dev/null 2>&1; then
    launchctl bootout "$domain/$label"
  fi
  if [[ -d "$dest" ]]; then mv "$dest" "$name.replaced"; fi
  mv "$name.previous" "$dest"
fi
if ! launchctl print "$domain/$label" >/dev/null 2>&1; then
  launchctl bootstrap "$domain" "$plist"
fi
print "已恢复上一版 Antigravity 开屏动画，沿用当前设置。"
RESTORE
chmod +x "$backup/restore.command"
zsh -n "$backup/restore.command"
trap 'trap - ZERR INT TERM; "$backup/restore.command"; exit 1' ZERR INT TERM
launchctl bootout "$domain/$label"
mv "$dest" "$backup/$name.previous"
mv "$backup/$name.new" "$dest"
codesign --verify --strict --deep "$dest"
launchctl bootstrap "$domain" "$plist"
sleep 2
launchctl print "$domain/$label" > "$backup/launch-status.txt"
grep -q 'state = running' "$backup/launch-status.txt"
grep -E 'state = running|program =|pid =' "$backup/launch-status.txt"
trap - ZERR INT TERM
print "已更新 Antigravity 开屏动画。"
