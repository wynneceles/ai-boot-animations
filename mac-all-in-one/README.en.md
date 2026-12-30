# AI Boot Animations · macOS All-in-One

[中文](README.md) | English

Combines all animation menu bar controls under a single ✨ icon, covering Claude, ChatGPT (including Codex), Antigravity, Gemini, and DeepSeek Harness. During installation, it migrates settings from any standalone editions and asks whether to uninstall them. Just like the standalone editions, it never modifies any files inside those five apps.

- **Menu bar icon**: the ✨ icon from the Claude edition. Appears whenever any of the five apps is running.
- **Two-level menu**: the first level lets you choose an app (lists only the apps installed on this Mac, with ● next to running apps); the second level has the full standalone menu: Play intro animation (「播放开屏动画」), Keep loop background (「保留循环背景」), Freeze background on the last intro frame (「背景停在开屏最后一帧」), Background opacity (「背景不透明度」), Intro volume (「开屏音量」), Play intro once (「播放一次开屏动画」), Enable / Turn off loop background (「开启 / 关掉循环背景」), and Pause loop background (「暂停循环背景」). Each app's settings are independent.
- **Settings window**: select the app at the top, then adjust that app's settings below. You can also open it by searching for `AIBootAnimations` in Spotlight.

Antigravity and Gemini share built-in videos but save settings separately. Choose 双剑 (Twin Swords) or 月下舞剑 (Moonlit Sword Dance) independently for the intro and background. 月下舞剑 plays a captioned sword dance as the intro and a moon-gazing scene as the looping background.

## Custom imports

Choose ✨ → **自定义导入…** in the menu bar. Each import is available to every app. MP4 and MOV videos at least one second long work as both intros and looping backgrounds. PNG and JPEG images work as still backgrounds. Files stay on your Mac.

For other aspect ratios, drag and zoom to fit the part you want inside the white 16∶9 frame. Scrub through a video to check the framing, then choose **完成裁剪**. The same crop applies throughout the clip.

Importing leaves your current choices in place. In each app’s submenu, select a file under **播放开屏动画** for the intro or **保留循环背景** for the background. You can use the same video for both. Custom intros play without built-in subtitles starting with the next launch. Background videos are muted. Select a video to switch back from a still image.

To remove a copy from every app, select its name under **删除自定义素材**, verify the name and click **确定** at the bottom right. Files still in use stay until playback ends. Your originals are untouched.

## Installation

Requires macOS 13 or later (both Apple Silicon and Intel are supported). Open Terminal, paste this line, and press Return:

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/mac-all-in-one/web-install.sh | zsh
```

Downloads about 260 MB (including built-in videos); no Xcode required.

<details>
<summary>Want to build from source?</summary>

Requires Xcode Command Line Tools (if you don't have them, run `xcode-select --install` first):

```bash
git clone https://github.com/wynneceles/ai-boot-animations.git
cd ai-boot-animations/mac-all-in-one
./install.sh
```

</details>

If standalone editions are already installed, their settings will be migrated first and you will be asked whether to uninstall them (keeping both running will stack two overlays on the same window). Pass `--remove-old` / `--keep-old` to skip the prompt.

Uninstall: click Uninstall AI Boot Animations… (「卸载 AI 开机动画…」) in the menu, or run `./uninstall.sh`.

## Files

| Path | Contents |
|---|---|
| `Sources/main.swift` | Main application source. Playback logic follows the GPT edition (including power optimization from PR #10 and playback optimization from PR #12) |
| `release.sh` | Maintainer release packaging script |
| `web-install.sh` | One-line installer: downloads the prebuilt app from Releases |
| `build.sh` | Builds the universal binary and bundles the built-in videos from `assets/` in `../claude`, `../codex`, `../antigravity`, and `../deepseek` |
| Config | `~/Library/Application Support/AIBootAnimations/<app>.json` |
| Log | `~/Library/Logs/AIBootAnimations.log` |

## Credits and License

- The all-in-one idea came from the Windows combined edition (PR #11 by q438241zy).
- Window-tracking power optimization on macOS is from PR #10 (by yechu12138-sudo), and playback optimization is from PR #12 (by Zbcc0826).
- The application is released under GNU GPL v3. For animation asset licenses, see each subproject's `assets/LICENSE.md` (CC BY-NC-ND 4.0, unmodified sharing with attribution allowed, no commercial use, no redistribution of modified versions).
