#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
export CLANG_MODULE_CACHE_PATH="$PWD/build/cache"
export SWIFT_MODULECACHE_PATH="$PWD/build/cache"
for app in codex antigravity; do
  sourceDir="$PWD/../$app"
  media="$PWD/build/$app"
  [[ -s "$media/intro.mp4" && -s "$media/loop.mp4" ]] || { print -u2 "请先运行 render.zsh"; exit 1; }
  "$sourceDir/build.sh" "$media/intro.mp4" "$media/loop.mp4"
  for bundle in "$sourceDir"/build/*BootAnimation.app; do
    /usr/bin/codesign --verify --deep --strict "$bundle"
    for asset in intro loop; do
      /usr/bin/cmp "$media/$asset.mp4" "$bundle/Contents/Resources/$asset.mp4"
    done
  done
done
