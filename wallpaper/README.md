# AI Wallpaper · AI 动态壁纸与屏保

中文 | [English](README.en.md) · [macOS](#安装) | [Windows](#windows-用户)

> 属于 [ai-boot-animations](../README.md) 合集，将 [Claude](../claude/)、[GPT](../codex/)、[Gemini](../antigravity/)、[DeepSeek](../deepseek/) 四段开机动画的循环段做成 macOS 动态桌面壁纸，并附带系统屏保插件。

一个轻量级 **macOS 专用**菜单栏小程序，把四段开机动画的循环画面静音平铺在桌面层循环播放，并同时安装一个系统屏幕保护程序插件 `AI Wallpaper.saver`。

- 🖼️ **动态桌面壁纸**：在桌面层循环播放 Claude / GPT / Gemini / DeepSeek 任意一段循环动画，多显示器自动适配，息屏自动暂停
- 🌙 **独立屏保插件**：在 `~/Library/Screen Savers/` 安装 `AI Wallpaper.saver`，桌面和屏保可以分别选不同的动画，不影响系统原有屏保
- ✨ **菜单栏随时控制**：随时开关壁纸、暂停/继续、切换桌面或屏保动画、一键切换「屏保用动画」
- 💻 **仅支持 Mac**：需要 **macOS 13 或更新**，Apple 芯片和 Intel 均原生支持（通用二进制）

> 非官方同人项目，与 Anthropic、OpenAI、Google、DeepSeek 等公司无关。

## 安装

需要 **macOS 13 或更新**（Apple 芯片和 Intel 都行，仅提供 Mac 版）。

**一行命令安装（推荐）**：打开「终端」，粘贴这一行，回车：

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/wallpaper/web-install.sh | zsh
```

会从本仓库的 [Releases](https://github.com/wynneceles/ai-boot-animations/releases) 下载编好的通用版程序并安装，不需要装 Xcode。

**手动从源码编译安装**：需要 Xcode 命令行工具（没有的话先运行 `xcode-select --install`）：

```bash
git clone https://github.com/wynneceles/ai-boot-animations.git
cd ai-boot-animations/wallpaper
./install.sh
```

源码构建使用系统解码器提取四张首帧。若系统解码不可用，构建工具会尝试调用 PATH 中的 FFmpeg。

安装脚本会把程序装到 `~/Applications/AI Wallpaper.app`，把屏保插件装到 `~/Library/Screen Savers/AI Wallpaper.saver`，并配置登录自动启动（`~/Library/LaunchAgents/io.github.celestewynne0506-pixel.ai-wallpaper.plist`）。

## 菜单栏「✨ 壁纸」说明

装好后菜单栏右边会出现 **✨ 壁纸** 图标，点开就能操作：

- **启用壁纸**：开关动态桌面壁纸。取消勾选会拆掉壁纸窗口并换回原来的系统壁纸
- **暂停 / 继续播放**：停住或继续当前视频画面（仅在启用壁纸时显示）；暂停不会换回原壁纸
- **桌面动画**（`Claude` / `GPT` / `Gemini` / `DeepSeek`）：选择桌面播放哪一段循环动画。若当前未启用壁纸，选中后会自动启用
- **屏保用动画**：把系统屏保切换为 `AI Wallpaper.saver`，再点一次换回原来的屏保
- **屏保动画**（`Claude` / `GPT` / `Gemini` / `DeepSeek`）：单独选择屏保播放哪一段循环动画，不影响桌面
- **彻底退出（菜单栏图标也会消失）**（`⌘Q`）：换回原桌面壁纸并退出程序（不会改动屏保设置）

> 💡 如果菜单栏图标被刘海挡住或空间不够看不到：在「应用程序」或聚焦搜索（`⌘ 空格`）里再打开一次 `AI Wallpaper.app`，可以直接切换壁纸开关。

## 静态壁纸、屏保与恢复

动态桌面由一个静音视频窗口播放。在受支持的桌面设置下，程序还会把静态底图换成动画首帧，让菜单栏和切换空间时露出的背景与视频一致。首帧保存在 `~/Library/Application Support/AI Wallpaper/`。在 macOS 26 及以上版本，实际写入新的桌面配置或恢复原配置后，程序会重启当前用户的 Dock 以刷新菜单栏配色，Dock 可能短暂闪动。

- 程序读写 macOS 的私有设置文件 `~/Library/Application Support/com.apple.wallpaper/Store/Index.plist`。仅处理能识别的普通 `Desktop`、`Idle` 条目，覆盖全局、空间及显示器中实际存在的位置。启用和迁移时会跳过 `SystemDefault`。联动（`Linked`）或无法识别的位置会单独跳过，其余位置照常处理。没有可用位置、根或空间/显示器结构无法识别，或文件无法读取时，菜单会提示「当前桌面设置不支持换静态壁纸/屏保」。动态层仍可播放，macOS 13 缺少该文件时也只播放动态层。
- 第一次改某个位置前，程序会把该处的完整条目存进应用偏好。关闭壁纸或退出会恢复桌面，关闭「屏保用动画」会恢复屏保。程序会逐项回读核对 `Choices`。在系统设置里手动换过的位置保留手动选择。断开的显示器或暂时消失的空间会保留备份，可在位置重新出现后重试恢复。
- 旧版或 macOS 可能把首帧或屏保同步到默认模板 `SystemDefault`。应用没有这个模板的历史备份。恢复时，若模板只有本应用的一张首帧，程序会复制恢复后全局桌面的 `Choices`，包括用户手动选回的壁纸。全局桌面不可用时，会取可确认的空间默认桌面或本次已恢复的位置。若模板只有本应用的屏保，则取恢复后的全局屏保。模板的其他字段保留原值。混合轮播、无法识别的引用或缺少可用来源时，卸载会停止并报告位置。
- 写前发现文件已变就中止。写后核对失败或通知系统重载失败也会停下并保留备份。系统使用私有格式，最后一次读取与替换之间仍可能有其他写入。回读核对的是磁盘配置，最终画面由 macOS 加载。
- 升级原版「壁纸」时，安装器会在旧进程退出前保全备份。只有能按位置恢复的旧引用才会迁移。恢复屏保时，若某个位置只有本应用的单个屏保，程序优先使用该处的有效备份。旧版只备份了全局屏保或该处备份无效时，程序会把恢复后的全局屏保选择复制到该处，保留其他字段。若全局选择不可用，或该处的轮播混有本应用屏保，恢复会报告位置。旧版仅存图片路径、缺少逐位置配置，也可能需要手动处理。旧版联动备份会跳过。若某个联动或未知位置仍引用本应用资源，恢复时会报告该位置。若曾自行添加「打开时登录」，请在「系统设置 → 通用 → 登录项」关闭旧 App 的登录项。

## 卸载

一行安装和源码安装都会留下卸载脚本。在终端运行

```bash
zsh "$HOME/Library/Application Support/AI Wallpaper/uninstall.sh"
```

脚本先保全升级所需的备份，然后卸载新旧两个已知的登录代理，并确认两个壁纸进程都已停止。接着运行 `AIWallpaper --restore-and-quit`，一起恢复并核对壁纸和屏保。确认整份配置已无本应用引用后，脚本会清理已消失位置的孤儿备份，并在终端列出路径。全部成功才会删除公开版 App、屏保、首帧目录、登录代理文件和公开版偏好。

如果程序缺失、停服务失败或有任何位置无法确认，脚本会停止，保留安装文件和待恢复的备份。终端会给出原因或位置。请接回外接屏、切回对应空间，或在「系统设置 → 墙纸 / 屏幕保护程序」手动选回后重试。旧版没有足够恢复资料时，程序会继续报告无法确认的位置。原版「壁纸」的 App、素材、屏保和偏好保留供手动恢复使用。

## Windows 用户

暂时没有 Windows 版。原因主要有这几条：

- **底子是 macOS 专属的。** 把视频放到桌面图标下面、改系统壁纸配置、屏保、菜单栏图标和字色，用的全是 macOS 自己的功能。Windows 上这些都没有对应的东西，做 Windows 版等于整个重写。
- **Windows 的桌面层级没有官方稳定的做法。** 动态壁纸要把视频塞进「桌面图标下面、壁纸上面」那一层。macOS 上这层的规律已经在真机上一点点摸清了；Windows 没有正式接口，现有的动态壁纸软件靠的都是没写进文档的做法，系统一更新就可能失效。
- **每个人的 Windows 差别太大。** Win10 和 Win11、不同更新版本、多显示器、屏幕缩放、显卡驱动，还有各种桌面整理和美化软件，都会影响桌面这一层。在一台电脑上测好了，换一台可能就黑屏、盖住桌面图标，或者关掉之后原来的壁纸回不来。
- **改坏了伤的是你的电脑。** 本应用会直接改系统壁纸设置，Mac 版光「安装 → 卸载后完整恢复」就在真机上反复测了好几轮。Windows 版没法保证在每台电脑上都稳定、能干净卸载，宁可不发。

Windows 上已经有成熟的动态壁纸软件，把下面的循环视频导进去就能用。四段视频可以直接下载，在自己电脑上设为壁纸：

| 动画 | 下载 |
|---|---|
| Claude | [loop.mp4](https://github.com/wynneceles/ai-boot-animations/raw/main/claude/assets/loop.mp4) |
| GPT | [loop.mp4](https://github.com/wynneceles/ai-boot-animations/raw/main/codex/assets/loop.mp4) |
| Gemini | [loop.mp4](https://github.com/wynneceles/ai-boot-animations/raw/main/antigravity/assets/loop.mp4) |
| DeepSeek | [loop.mp4](https://github.com/wynneceles/ai-boot-animations/raw/main/deepseek/assets/loop.mp4) |

- **Wallpaper Engine**：打开「壁纸编辑器 → 创建壁纸」，选下载的 `loop.mp4`，在本地使用即可；如需发布到创意工坊，请按下方授权说明署名并保持原样
- **Lively Wallpaper**（免费，微软商店可装）：点「＋」添加壁纸，选下载的 `loop.mp4`

> ⚠️ **视频按 [CC BY-NC-ND 4.0](https://creativecommons.org/licenses/by-nc-nd/4.0/deed.zh-hans) 授权：可以原样转发，须注明作者 wynneceles 并附上[本仓库链接](https://github.com/wynneceles/ai-boot-animations)。不可商用，不可修改后再发布（包括补帧、调色、重剪、换音轨等），上传至创意工坊等平台同样适用。**

## 授权

- 代码：[GPL-3.0](../LICENSE)，可自由使用、学习和修改；发布修改版须同样以 GPL-3.0 开源并保留原作者署名
- 动画素材：本子项目不另行存放视频，编译时复用仓库内四个子项目的循环视频，各自授权见 [assets/LICENSE.md](assets/LICENSE.md)
- 署名与素材来源：见 [CREDITS.md](CREDITS.md)
