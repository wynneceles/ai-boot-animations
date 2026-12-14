#!/bin/zsh
# Deploy only these two local helpers, retaining the old bundles and preferences.
set -euo pipefail
cd "${0:A:h}"
base="$HOME/Library/Application Support"
agents="$HOME/Library/LaunchAgents"
apps="$HOME/Applications"
domain="gui/$(id -u)"
keys=(codex antigravity)
names=(GPTBootAnimation AntigravityBootAnimation)
ids=(io.github.celestewynne0506-pixel.gpt-boot-animation io.github.celestewynne0506-pixel.antigravity-boot-animation)
for i in 1 2; do
  bundle="../$keys[i]/build/$names[i].app"
  codesign --verify --strict --deep "$bundle"
  [[ "$(plutil -extract CFBundleIdentifier raw "$bundle/Contents/Info.plist")" == "$ids[i]" ]]
  for file in intro loop; do
    cmp "build/$keys[i]/$file.mp4" "$bundle/Contents/Resources/$file.mp4"
  done
done
mkdir -p "$apps" "$agents" "$base/AI Boot Remaster/Backups"
backup=$(mktemp -d "$base/AI Boot Remaster/Backups/$(date +%Y%m%d-%H%M%S)-XXXXXX")
print "Backup: $backup"
# Stage both bundles and validate login items before stopping either helper.
for i in 1 2; do
  name="$names[i]"
  label="$ids[i]"
  dst="$apps/$name.app"
  plist="$agents/$label.plist"
  config="$base/$name/config.json"
  [[ ! -L "$dst" && ! -L "$plist" && ! -L "$config" ]] || exit 1
  if [[ -e "$dst" ]]; then
    [[ "$(plutil -extract CFBundleIdentifier raw "$dst/Contents/Info.plist")" == "$label" ]]
    ditto -c -k --keepParent "$dst" "$backup/$name.zip"
    unzip -tq "$backup/$name.zip"
  fi
  if [[ -f "$plist" ]]; then cp -p "$plist" "$backup/$label.plist"; fi
  if [[ -f "$config" ]]; then cp -p "$config" "$backup/$name.json"; fi
  if launchctl print "$domain/$label" >/dev/null 2>&1; then touch "$backup/$name.running"; fi
  ditto "../$keys[i]/build/$name.app" "$backup/$name.new"
  cat > "$backup/$name.agent" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>Label</key><string>$label</string>
<key>ProgramArguments</key><array><string>$dst/Contents/MacOS/$name</string></array>
<key>RunAtLoad</key><true/>
<key>KeepAlive</key><dict><key>SuccessfulExit</key><false/></dict>
<key>ProcessType</key><string>Interactive</string>
</dict></plist>
PLIST
  plutil -lint "$backup/$name.agent"
done

# Store a reversible, self-contained restore command beside the archives.
cat > "$backup/restore.command" <<'RESTORE'
#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
base="$HOME/Library/Application Support"
domain="gui/$(id -u)"
saved=$(mktemp -d "$PWD/replaced-XXXXXX")
for name in AntigravityBootAnimation GPTBootAnimation; do
  [[ -f "$name.changed" ]] || continue
  label=io.github.celestewynne0506-pixel.antigravity-boot-animation
  if [[ "$name" == GPTBootAnimation ]]; then label=io.github.celestewynne0506-pixel.gpt-boot-animation; fi
  plist="$HOME/Library/LaunchAgents/$label.plist"
  dest="$HOME/Applications/$name.app"
  config="$base/$name/config.json"
  if launchctl print "$domain/$label" >/dev/null 2>&1; then launchctl bootout "$domain/$label"; fi
  if [[ -e "$dest" ]]; then mv "$dest" "$saved/$name.bundle"; fi
  if [[ -f "$plist" ]]; then mv "$plist" "$saved/"; fi
  if [[ -f "$config" ]]; then mv "$config" "$saved/$name.json"; fi
  if [[ -f "$name.zip" ]]; then ditto -x -k "$name.zip" "$HOME/Applications"; fi
  if [[ -f "$name.json" ]]; then mkdir -p "$base/$name"; cp "$name.json" "$config"; fi
  if [[ -f "$label.plist" ]]; then cp "$label.plist" "$plist"; fi
  if [[ -f "$name.running" && -f "$plist" ]]; then launchctl bootstrap "$domain" "$plist"; fi
  mv "$name.changed" "$saved/"
done
print "已恢复安装前的开屏程序和设置。"
RESTORE
chmod +x "$backup/restore.command"
trap 'print -u2 "安装中断，恢复原有程序"; "$backup/restore.command"' ZERR
for i in 1 2; do
  name="$names[i]"
  label="$ids[i]"
  dst="$apps/$name.app"
  plist="$agents/$label.plist"
  config="$base/$name/config.json"
  if [[ -f "$backup/$name.running" ]]; then launchctl bootout "$domain/$label"; fi
  touch "$backup/$name.changed"
  if [[ -d "$dst" ]]; then mv "$dst" "$backup/$name.previous"; fi
  mv "$backup/$name.new" "$dst"
  codesign --verify --strict --deep "$dst"
  mv "$backup/$name.agent" "$plist"
  # The old Antigravity film had burned-in text. Mirror it with the built-in caption layer.
  if [[ "$name" == AntigravityBootAnimation ]]; then
    mkdir -p "$base/$name"
    if [[ ! -e "$config" ]]; then print '{}' > "$config"; fi
    if [[ "$(plutil -extract showSubtitles raw "$config" 2>/dev/null || true)" != true ]]; then
      plutil -replace showSubtitles -bool true "$config"
      plutil -replace subtitleWidthRatio -float 0.48 "$config"
      plutil -convert json "$config"
    fi
  fi
  launchctl bootstrap "$domain" "$plist"
done
sleep 2
for label in $ids; do
  launchctl print "$domain/$label" | grep -E 'state = running|program =|pid ='
  launchctl print "$domain/$label" | grep 'state = running' >/dev/null
done
trap - ZERR
print "Restore: $backup/restore.command"
