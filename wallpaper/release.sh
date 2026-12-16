#!/bin/zsh
set -eu
setopt pipefail
cd "${0:A:h}"
repo=wynneceles/ai-boot-animations
remote="https://github.com/$repo.git"
version=$(<VERSION)
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "VERSION 应为 x.y.z" >&2; exit 1; }
tag="wallpaper-v$version"
publish=0
case "${1:-}" in
  '') ;;
  --publish|"$tag") publish=1 ;;
  *) echo "用法：./release.sh [--publish | $tag]" >&2; exit 1 ;;
esac
worktree=$(git status --porcelain --untracked-files=all)
[[ -z "$worktree" ]] || { echo "工作区有未提交改动" >&2; exit 1; }
sha=$(git rev-parse --verify 'HEAD^{commit}')
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
trap 'exit 1' HUP INT TERM
# 临时裸库只取目标仓库的提交历史，检查分支可达性，包含已推送的非分支顶端提交。
git init -q --bare "$tmp/remote"
git -C "$tmp/remote" fetch -q --filter=blob:none --no-tags "$remote" '+refs/heads/*:refs/heads/*'
heads=$(git -C "$tmp/remote" for-each-ref --contains "$sha" --format='%(refname)' refs/heads)
[[ -n "$heads" ]] || { echo "无法确认 $sha 已推送到 $repo" >&2; exit 1; }

mkdir "$tmp/src"
git -C .. archive "$sha" wallpaper LICENSE {claude,codex,antigravity,deepseek}/assets/{loop.mp4,LICENSE.md} codex/assets/loop_sword.mp4 |
  tar -x -C "$tmp/src"
base="$tmp/src/wallpaper"
[[ "$(<"$base/VERSION")" == "$version" && "$(sed -n 's/^TAG="\([^"]*\)"$/\1/p' "$base/web-install.sh")" == "$tag" ]] ||
  { echo "VERSION 与网页安装标签不一致" >&2; exit 1; }
"$base/build.sh"
out="$tmp/AIWallpaper"
mkdir -p "$out/assets" "$out/tools"
for bundle in "$base/build/"*; do ditto "$bundle" "$out/${bundle:t}"; done
cp "$base"/{install.sh,uninstall.sh,README.md,README.en.md,CREDITS.md} "$tmp/src/LICENSE" "$out/"
cp "$base/tools/services.sh" "$out/tools/"
cp "$base/assets/LICENSE.md" "$out/assets/"
for source name in claude Claude codex GPT antigravity Gemini deepseek DeepSeek; do
  cp "$tmp/src/$source/assets/LICENSE.md" "$out/assets/LICENSE-$name.md"
done
asset="AIWallpaper-mac-v$version.zip"
ditto -c -k --norsrc --noextattr --keepParent "$out" "$tmp/$asset"
mkdir -p build
cp "$tmp/$asset" "build/$asset"
echo "已打包 build/$asset"
(( publish )) || exit 0

tag_commit() {
  git ls-remote "$remote" "refs/tags/$tag" "refs/tags/$tag^{}" | awk 'END {print $1}'
}
existing=$(tag_commit)
[[ -z "$existing" || "$existing" == "$sha" ]] || { echo "已有同名标签指向 $existing" >&2; exit 1; }
gh release create "$tag" "$tmp/$asset" --draft --repo "$repo" --target "$sha" --latest=false \
  --title "AI Wallpaper $version" --notes "${NOTES:-AI Wallpaper · macOS 13+ / Apple 芯片与 Intel}"
uploaded=$(gh release view "$tag" --repo "$repo" --json assets --jq '.assets[].name')
[[ "$uploaded" == "$asset" ]] || { echo "草稿中的资产与预期不符" >&2; exit 1; }
existing=$(tag_commit)
[[ -z "$existing" || "$existing" == "$sha" ]] || { echo "标签已变化，保留草稿" >&2; exit 1; }
gh release edit "$tag" --repo "$repo" --draft=false --latest=false
[[ "$(tag_commit)" == "$sha" ]] || { echo "发布后的标签核对失败" >&2; exit 1; }
echo "已发布 $tag ($sha)"
