# AI Boot Animations · macOS All-in-One

[中文](README.md) | English

Combines all animation menu bar controls under a single ✨ icon, covering Claude, ChatGPT (including Codex), Antigravity (Gemini), and DeepSeek Harness. During installation, it migrates settings from any standalone editions and asks whether to uninstall them. Just like the standalone editions, it never modifies any files inside those four apps.

- **Menu bar icon**: the ✨ icon from the Claude edition. Appears whenever any of the four apps is running.
- **Two-level menu**: the first level lets you choose an app (lists only the apps installed on this Mac, with ● next to running apps); the second level has the full standalone menu: Play intro animation (「播放开屏动画」), Keep loop background (「保留循环背景」), Freeze background on the last intro frame (「背景停在开屏最后一帧」), Background opacity (「背景不透明度」), Intro volume (「开屏音量」), Play intro once (「播放一次开屏动画」), Enable / Turn off loop background (「开启 / 关掉循环背景」), and Pause loop background (「暂停循环背景」). Each app's settings are independent.
- **Settings window**: select the app at the top, then adjust that app's settings below. You can also open it by searching for `AIBootAnimations` in Spotlight.

## Installation

Requires macOS 13 or later (both Apple Silicon and Intel are supported). Open Terminal, paste this line, and press Return:

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/mac-all-in-one/web-install.sh | zsh
```

Downloads about 200 MB (all four animations included); no Xcode required.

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
| `build.sh` | Builds the universal binary and bundles all four animations from `assets/` in `../claude`, `../codex`, `../antigravity`, and `../deepseek` |
| Config | `~/Library/Application Support/AIBootAnimations/<app>.json` |
| Log | `~/Library/Logs/AIBootAnimations.log` |

## Credits and License

- The all-in-one idea came from the Windows combined edition (PR #11 by q438241zy).
- Window-tracking power optimization on macOS is from PR #10 (by yechu12138-sudo), and playback optimization is from PR #12 (by Zbcc0826).
- The application is released under GNU GPL v3. For animation asset licenses, see each subproject's `assets/LICENSE.md` (CC BY-NC-ND 4.0, unmodified sharing with attribution allowed, no commercial use, no redistribution of modified versions).
