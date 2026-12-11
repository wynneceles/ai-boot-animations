#!/bin/zsh
# 编译并打包成 build/AI Wallpaper.app 和 build/AI Wallpaper.saver（只编译，不安装）
# 全程在暂存目录完成双架构编译、首帧提取、签名与校验，全部通过后再替换 build/ 中的旧产物
set -e
setopt pipefail
cd "${0:A:h}"

[[ -f VERSION ]] || { echo "错误：找不到 VERSION 文件" >&2; exit 1; }
VERSION=$(<VERSION)
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || {
  echo "错误：VERSION 必须符合 数字.数字.数字 格式（当前：${VERSION:-空}）" >&2
  exit 1
}

typeset -A VIDEOS=(
  claude   "../claude/assets/loop.mp4"
  gpt      "../codex/assets/loop.mp4"
  gptsword "../codex/assets/loop_sword.mp4"
  gemini   "../antigravity/assets/loop.mp4"
  deepseek "../deepseek/assets/loop.mp4"
)

for NAME in claude gpt gptsword gemini deepseek; do
  [[ -s "${VIDEOS[$NAME]}" ]] || { echo "错误：找不到或为空的视频：${VIDEOS[$NAME]}" >&2; exit 1; }
done

MODCACHE="${SWIFT_MODULE_CACHE_PATH:-/tmp/swift-module-cache}"
mkdir -p "$MODCACHE"

# 同卷暂存。只在全部验证通过后交换整个 build 目录。
TMPB=$(mktemp -d .build.XXXXXXXX)
cleanup() {
  if [[ -e "$TMPB/previous" && ! -e build ]]; then
    mv "$TMPB/previous" build || { echo "上次构建保留在 $TMPB/previous" >&2; return 1; }
  fi
  if [[ -f .build.lock && "$(<.build.lock)" -eq $$ ]]; then rm -f .build.lock; fi
  rm -rf "$TMPB"
}
trap cleanup EXIT
trap 'exit 1' HUP INT TERM

TMP_APP="$TMPB/output/AI Wallpaper.app"
TMP_SAVER="$TMPB/output/AI Wallpaper.saver"
mkdir -p "$TMP_APP/Contents/MacOS" "$TMP_APP/Contents/Resources"
mkdir -p "$TMP_SAVER/Contents/MacOS" "$TMP_SAVER/Contents/Resources"

# 独立测试入口使用临时 plist，备份写入和服务重载由测试接管。
swiftc -module-cache-path "$MODCACHE" -D WALLPAPER_OFFLINE_TESTS -o "$TMPB/restore-tests" \
  Sources/main.swift tools/restore_tests.swift -framework AppKit -framework AVFoundation
"$TMPB/restore-tests"

# 同时编出 Apple 芯片和 Intel 两份，再合成通用程序（保留完整错误输出）
for ARCH in arm64 x86_64; do
  swiftc -O -module-cache-path "$MODCACHE" -target "$ARCH-apple-macos13" \
    -o "$TMPB/app-$ARCH" Sources/main.swift \
    -framework AppKit -framework AVFoundation
  swiftc -O -module-cache-path "$MODCACHE" -module-name AIWallpaperSaver -emit-library -Xlinker -bundle \
    -target "$ARCH-apple-macos13" -o "$TMPB/saver-$ARCH" Sources/saver.swift \
    -framework ScreenSaver -framework AVFoundation
done

lipo -create "$TMPB/app-arm64" "$TMPB/app-x86_64" -output "$TMP_APP/Contents/MacOS/AIWallpaper"
lipo -create "$TMPB/saver-arm64" "$TMPB/saver-x86_64" -output "$TMP_SAVER/Contents/MacOS/AIWallpaperSaver"

for BIN in "$TMP_APP/Contents/MacOS/AIWallpaper" "$TMP_SAVER/Contents/MacOS/AIWallpaperSaver"; do
  ARCHS=$(lipo -archs "$BIN")
  if [[ "$ARCHS" != *arm64* || "$ARCHS" != *x86_64* ]]; then
    echo "错误：$BIN 架构异常（实际：$ARCHS，期望同时包含 x86_64 与 arm64）" >&2
    exit 1
  fi
done

# 编译首帧提取工具（仅本机当前架构，运行一次提取四张首帧 PNG）
swiftc -O -module-cache-path "$MODCACHE" -o "$TMPB/first_frame" tools/first_frame.swift \
  -framework AVFoundation -framework ImageIO -framework UniformTypeIdentifiers

for NAME in claude gpt gptsword gemini deepseek; do
  SRC="${VIDEOS[$NAME]}"
  cp "$SRC" "$TMP_APP/Contents/Resources/$NAME.mp4"
  "$TMPB/first_frame" "$SRC" "$TMP_APP/Contents/Resources/$NAME.png"
  [[ -s "$TMP_APP/Contents/Resources/$NAME.mp4" ]] || { echo "错误：复制 $NAME.mp4 失败" >&2; exit 1; }
  [[ -s "$TMP_APP/Contents/Resources/$NAME.png" ]] || { echo "错误：提取 $NAME.png 失败" >&2; exit 1; }
done

# 屏保默认放 Claude 循环段（App 启动或切换屏保动画时会自动同步）
cp "${VIDEOS[claude]}" "$TMP_SAVER/Contents/Resources/loop.mp4"
print -r -- claude > "$TMP_SAVER/Contents/Resources/animation.txt"
[[ -s "$TMP_SAVER/Contents/Resources/loop.mp4" ]] || { echo "错误：复制屏保 loop.mp4 失败" >&2; exit 1; }

domain=io.github.celestewynne0506-pixel.ai-wallpaper
for bundle in "$TMP_APP" "$TMP_SAVER"; do
  info="$bundle/Contents/Info.plist"
  plutil -create xml1 "$info"
  id=$domain; exe=AIWallpaper; kind=APPL
  if [[ "$bundle" == "$TMP_SAVER" ]]; then
    id="$domain.saver"; exe=AIWallpaperSaver; kind=BNDL
    plutil -insert NSPrincipalClass -string AIWallpaperSaverView "$info"
  else
    plutil -insert LSUIElement -bool YES "$info"
    plutil -insert AIWallpaperBackupVersion -integer 1 "$info"
  fi
  plutil -insert CFBundleName -string "AI Wallpaper" "$info"
  plutil -insert CFBundleDisplayName -string "AI Wallpaper" "$info"
  plutil -insert CFBundleIdentifier -string "$id" "$info"
  plutil -insert CFBundleExecutable -string "$exe" "$info"
  plutil -insert CFBundlePackageType -string "$kind" "$info"
  plutil -insert CFBundleShortVersionString -string "$VERSION" "$info"
  plutil -insert CFBundleVersion -string "$VERSION" "$info"
  plutil -insert LSMinimumSystemVersion -string 13.0 "$info"
  codesign --force --sign - "$bundle"
  codesign --verify --deep --strict "$bundle"
done

# 直接执行本次签名的包内入口。空备份来自参数域，dry-run 在第一次写偏好前返回。
"$TMP_APP/Contents/MacOS/AIWallpaper" --prepare-upgrade --dry-run -savedEntries '{}'

shlock -p $$ -f .build.lock || { echo "另一次构建正在替换 build" >&2; exit 1; }
if [[ -e build ]]; then mv build "$TMPB/previous"; fi
mv "$TMPB/output" build
echo "已构建并验证 AI Wallpaper.app 和 AI Wallpaper.saver"
