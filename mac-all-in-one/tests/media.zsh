#!/bin/zsh
# 临时入口和临时设置目录，测试不启动正式应用。
set -eu
cd "${0:A:h}/.."
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
sed -e '/^let app = NSApplication.shared$/,$d' \
    -e 's/FileManager.default.homeDirectoryForCurrentUser/URL(fileURLWithPath: CommandLine.arguments[1])/g' \
    Sources/main.swift > "$tmp/main.swift"
cat tests/MediaChecks.swift >> "$tmp/main.swift"
swiftc -suppress-warnings "$tmp/main.swift" Sources/Media*.swift -o "$tmp/check"
if command -v ffmpeg >/dev/null; then
    ffmpeg -nostdin -v error -f lavfi -i 'color=c=red:size=320x480:rate=24:duration=1.5,drawbox=x=0:y=240:w=320:h=240:color=blue:t=fill' \
        -f lavfi -i 'sine=duration=1.5' -c:v libx264 -pix_fmt yuv420p -c:a aac "$tmp/portrait.mp4"
    ffmpeg -nostdin -v error -display_rotation:v:0 90 -i "$tmp/portrait.mp4" -c copy "$tmp/rotated.mp4"
fi
mkdir -p "$tmp/antigravity"
cp ../antigravity/assets/{intro_moon.mov,loop_moon.mp4,intro.mp4,loop.mp4} "$tmp/antigravity/"
"$tmp/check" "$tmp" "$PWD/../codex/assets/intro_sword.mp4" "$PWD/../claude/assets/loop.mp4"
