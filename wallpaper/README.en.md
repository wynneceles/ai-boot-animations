# AI Wallpaper · Live Desktop Wallpaper & Screen Saver for macOS

[中文](README.md) | English · [macOS](#installation) | [Windows](#windows-users)

> Part of the [ai-boot-animations](../README.en.md) collection. Turns the looping segments of the [Claude](../claude/README.en.md), [GPT](../codex/README.en.md), [Gemini](../antigravity/README.en.md), and [DeepSeek](../deepseek/README.en.md) boot animations into a macOS live desktop wallpaper with an accompanying screen saver plugin.

A lightweight **macOS-only** menu bar app that plays any of the four boot-animation loops silently on the desktop layer, bundled with a native macOS screen saver plugin (`AI Wallpaper.saver`).

- 🖼️ **Live desktop wallpaper**: loops any of the four animations (Claude / GPT / Gemini / DeepSeek) across all displays, automatically pausing when displays sleep
- 🌙 **Independent screen saver plugin**: installs `AI Wallpaper.saver` into `~/Library/Screen Savers/`; pick desktop and screen saver animations separately without removing any built-in screen savers
- ✨ **Menu bar controls**: enable/disable wallpaper, pause/resume playback, switch desktop or screen saver animations independently, and toggle the screen saver on or off
- 💻 **macOS only**: requires **macOS 13 or later** (universal binary supporting both Apple Silicon and Intel)

> Unofficial fan project, not affiliated with Anthropic, OpenAI, Google, or DeepSeek.

## Installation

Requires **macOS 13 or later** (Apple Silicon and Intel are both supported; macOS only).

**One-line install (recommended)**: open Terminal, paste this line, and press Return:

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/wallpaper/web-install.sh | zsh
```

This downloads the prebuilt universal binary from this repository's [Releases](https://github.com/wynneceles/ai-boot-animations/releases) and installs it—no Xcode required.

**Build and install from source**: requires Xcode Command Line Tools (if you don't have them, run `xcode-select --install` first):

```bash
git clone https://github.com/wynneceles/ai-boot-animations.git
cd ai-boot-animations/wallpaper
./install.sh
```

Source builds use the system decoder to extract four first frames. If decoding fails, the build tool tries FFmpeg on PATH.

The installer places the app at `~/Applications/AI Wallpaper.app`, installs the screen saver plugin at `~/Library/Screen Savers/AI Wallpaper.saver`, and registers a LaunchAgent (`~/Library/LaunchAgents/io.github.celestewynne0506-pixel.ai-wallpaper.plist`) for login auto-start.

## Menu Bar Controls (✨ 壁纸)

Once installed, **✨ 壁纸** appears on the right side of the menu bar (menu labels are currently in Chinese):

- **Enable wallpaper (「启用壁纸」)**: turns the live desktop wallpaper on or off. Unchecking closes the desktop windows and restores your original static wallpaper
- **Pause / Resume (「暂停」 / 「继续播放」)**: freezes or resumes the video playback (only shown while wallpaper is enabled); pausing does **not** restore your original wallpaper
- **Desktop animation (「桌面动画」)** (`Claude` / `GPT` / `Gemini` / `DeepSeek`): selects which loop plays on the desktop (also enables wallpaper if it was off)
- **Use animation as screen saver (「屏保用动画」)**: switches the macOS screen saver to `AI Wallpaper.saver`, or switches back to your previous screen saver when unchecked
- **Screen saver animation (「屏保动画」)** (`Claude` / `GPT` / `Gemini` / `DeepSeek`): selects which loop plays in the screen saver independently of the desktop
- **Quit completely (「彻底退出（菜单栏图标也会消失）」)** (`⌘Q`): restores your original desktop wallpaper and exits the app (leaves screen saver settings untouched)

> 💡 If the menu bar icon is hidden by the notch or crowded menu bar items, reopening `AI Wallpaper.app` (from `~/Applications` or Spotlight `⌘ Space`) toggles the desktop wallpaper on/off.

## Static wallpaper, screen saver and restoration

The live desktop plays in a muted desktop-level window. With supported settings, the app also uses the animation’s first frame behind the menu bar and between Spaces. These frames are stored in `~/Library/Application Support/AI Wallpaper/`.

- The app reads and updates the private macOS file `~/Library/Application Support/com.apple.wallpaper/Store/Index.plist`. It handles ordinary `Desktop` and `Idle` entries in global, Space and display locations. Activation and migration skip `SystemDefault`. The app also skips linked settings and unrecognized locations. The menu displays “当前桌面设置不支持换静态壁纸/屏保” when no usable location exists, the root or Space/display structure is unrecognized, or the file cannot be read. Video playback still works, including on macOS 13 without this file.
- Before the first change at each location, the app saves its full entry in app preferences. Turning off the wallpaper or quitting restores the desktop. Turning off the screen saver option restores the saver. The app verifies the saved `Choices` at each location on disk. A manual selection made in System Settings takes precedence. Backups for a disconnected display or missing Space stay available for another restore attempt.
- Older releases or macOS may copy the app’s first frame or saver into `SystemDefault`. The app has no historical backup of this template. During restore, if the template contains a single app-owned frame, the app copies the global desktop’s resulting `Choices`, including a wallpaper you selected manually. If unavailable, it uses an identifiable Space default or a desktop resolved during this restore. A single app-owned saver uses the resulting global saver choices. Other template fields are preserved. A mixed rotation, an unrecognized app reference or a missing source blocks uninstall and reports the affected location.
- On macOS 26 and later, after writing a changed desktop entry, the app restarts the current user's Dock to refresh the menu bar colors. The Dock may briefly disappear.
- If the file changes before the write, the operation stops. A failed read-back or system reload also stops the operation and preserves the backups. Another writer can still change the private file between the final read and replacement. Verification checks the file on disk. macOS controls when it displays the result.
- When upgrading from the original 壁纸 app, the installer preserves backups before stopping the old process. It migrates only references with a usable backup for that location. During restore, a location with a single app-owned saver uses its own valid backup first. If the old app backed up only the global saver or the local backup is invalid, the app copies the resulting global saver choices to that location and preserves its other fields. Restore reports the location if those global choices are unavailable or a local rotation includes the app’s saver. Image-path-only desktop backups may still require manual recovery. The app skips legacy linked backups. Restoration reports any linked or unrecognized location that still references the app’s resources. If you added the old app to Open at Login yourself, disable that item in System Settings → General → Login Items.

## Uninstall

Both the one-line and source installers leave an uninstall script on your Mac. Run this in Terminal.

```bash
zsh "$HOME/Library/Application Support/AI Wallpaper/uninstall.sh"
```

The script preserves any backups needed for the upgrade, unloads the two known login agents and confirms that both wallpaper processes have stopped. It then runs `AIWallpaper --restore-and-quit` to restore and verify the desktop and screen saver together. Once the entire configuration is free of app references, it deletes orphan backups for missing locations and prints their paths. Full success allows it to remove the public app, saver, first frames, login agent files and public app preferences.

If the app is missing, shutdown fails or a location cannot be verified, the script stops and keeps the installed files and pending backups. Check the reason or location printed in Terminal. Reconnect the display, return to the relevant Space or select your preferred wallpaper and saver in System Settings, then try again. Incomplete legacy backups can leave locations that the app still cannot verify. The original 壁纸 app, assets, screen savers and preferences remain available for manual recovery.

## Windows users

There is no Windows version yet, mainly because:

- **It is built on macOS-only features.** Placing the video under the desktop icons, editing the system wallpaper configuration, the screen saver, the menu bar icon and its text color all rely on macOS itself. Windows has no equivalents, so a Windows version would mean a full rewrite.
- **Windows has no official, stable way to draw behind the desktop icons.** A live wallpaper has to sit in the layer between the wallpaper and the icons. On macOS that layer's behavior has been worked out on real machines; on Windows there is no supported API, existing live wallpaper apps rely on undocumented tricks, and a system update can break them.
- **Every Windows setup is different.** Windows 10 vs 11, different updates, multiple displays, display scaling, graphics drivers and desktop organizer or customization tools all affect that layer. Something that works on one PC can show a black screen, cover the desktop icons, or fail to bring back the original wallpaper on another.
- **If it goes wrong, it is your computer that suffers.** This app edits system wallpaper settings directly, and the Mac version went through several rounds of real-machine testing just for "install → uninstall and fully restore". We cannot guarantee a Windows version would be stable and uninstall cleanly on every PC, so we would rather not ship one.

Windows already has mature live wallpaper apps that can play the loop videos below. You can download the four videos directly, to use as a wallpaper on your own computer:

| Animation | Download |
|---|---|
| Claude | [loop.mp4](https://github.com/wynneceles/ai-boot-animations/raw/main/claude/assets/loop.mp4) |
| GPT | [loop.mp4](https://github.com/wynneceles/ai-boot-animations/raw/main/codex/assets/loop.mp4) |
| Gemini | [loop.mp4](https://github.com/wynneceles/ai-boot-animations/raw/main/antigravity/assets/loop.mp4) |
| DeepSeek | [loop.mp4](https://github.com/wynneceles/ai-boot-animations/raw/main/deepseek/assets/loop.mp4) |

- **Wallpaper Engine**: open "Wallpaper Editor → Create Wallpaper", pick the downloaded `loop.mp4` and use it locally. If you publish it to the Workshop, please follow the license terms below.
- **Lively Wallpaper** (free, available in the Microsoft Store): click "+" to add a wallpaper and pick the downloaded `loop.mp4`.

> ⚠️ **The videos are licensed under [CC BY-NC-ND 4.0](https://creativecommons.org/licenses/by-nc-nd/4.0/): you may share them unmodified, crediting wynneceles and linking to [this repository](https://github.com/wynneceles/ai-boot-animations). No commercial use, and no redistribution of modified versions (including frame-interpolated, recolored, re-edited, or re-scored ones). The same terms apply to uploads to the Workshop or any other platform.**

## License

- Code: [GPL-3.0](../LICENSE) — free to use, study, and modify; any modified version you distribute must also be open-sourced under GPL-3.0 with original author attribution
- Animation assets: this subproject does not store its own video files and reuses the loop videos from the four subprojects at build time; see [assets/LICENSE.md](assets/LICENSE.md) for license terms
- Credits & asset sources: see [CREDITS.md](CREDITS.md)
