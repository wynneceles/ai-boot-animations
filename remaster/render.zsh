#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
mkdir -p build/cache
for name in Render Verify; do
  swiftc -O -module-cache-path build/cache "${name}.swift" -o "build/${name:l}"
done
for key in codex antigravity; do
  ./build/render "$key" intro
  ./build/render "$key" loop
  ./build/render "$key" still 14 22
  cmp "build/$key/14.00.png" "build/$key/22.00.png"
done
./build/verify build/codex build/antigravity
