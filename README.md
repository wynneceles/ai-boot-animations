<div align="center">

# AI Boot Animations · AI 应用开机动画

中文 | [English](README.en.md)

[![代码授权：GPL-3.0](https://img.shields.io/badge/%E4%BB%A3%E7%A0%81-GPL--3.0-blue)](LICENSE) [![动画素材授权：CC BY-NC-ND 4.0，禁止改后再发布](https://img.shields.io/badge/%E5%8A%A8%E7%94%BB%E7%B4%A0%E6%9D%90-CC%20BY--NC--ND%204.0-red)](#rules)

[![Release](https://raw.githubusercontent.com/wynneceles/ai-boot-animations/badges/release.svg)](https://github.com/wynneceles/ai-boot-animations/releases/latest) ![macOS 13+](https://img.shields.io/badge/macOS-13%2B-black?logo=apple) ![Windows 10/11](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4) ![Linux X11 / Wayland (beta)](https://img.shields.io/badge/Linux-X11%20%2F%20Wayland%20%C2%B7%20beta-FCC624?logo=linux&logoColor=white) [![Stars](https://img.shields.io/github/stars/wynneceles/ai-boot-animations?style=flat&color=yellow&logo=data:image/svg%2Bxml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCI+PHBhdGggZD0iTTEyIDIuOGwyLjcgNS42IDYuMS45LTQuNCA0LjMgMSA2LjFMMTIgMTYuOGwtNS40IDIuOSAxLTYuMS00LjQtNC4zIDYuMS0uOXoiIGZpbGw9Im5vbmUiIHN0cm9rZT0id2hpdGUiIHN0cm9rZS13aWR0aD0iMiIgc3Ryb2tlLWxpbmVqb2luPSJyb3VuZCIvPjwvc3ZnPg==)](https://github.com/wynneceles/ai-boot-animations/stargazers) [![Downloads](https://raw.githubusercontent.com/wynneceles/ai-boot-animations/badges/downloads.svg)](https://github.com/wynneceles/ai-boot-animations/releases)

</div>

<p align="center">
  <a href="#install-mac"><img src="docs/buttons/mac.svg" alt="macOS 一行安装" height="40"></a>
  &nbsp;&nbsp;
  <a href="#install-windows"><img src="docs/buttons/windows.svg" alt="Windows 一行安装" height="40"></a>
  &nbsp;&nbsp;
  <a href="#install-linux"><img src="docs/buttons/linux.svg" alt="Linux 一行安装" height="40"></a>
</p>

给 Mac、Windows 和 Linux 上的 AI 桌面应用加开机动画（Linux 目前只有 Gemini 版）：打开应用时先放一段开屏，再透出真正的界面，留下一层半透明的动态背景。每个动画都是独立的小程序，**不修改应用本体**，随时一键卸载。

<a id="rules"></a>
## 使用须知

> [!NOTE]
> 代码与动画素材采用不同授权：**代码可自由修改，动画视频和音轨仅限原样分享，不可修改后再发布。**

- **动画素材**（视频、音轨、预览图）：[CC BY-NC-ND 4.0](https://creativecommons.org/licenses/by-nc-nd/4.0/deed.zh-hans)
  - ✅ 个人下载、安装使用，以及注明出处的原样分享
  - ❌ 不可商用（售卖、付费分发、商业宣传等）
  - ❌ 不可修改后再发布（包括补帧、调色、重剪、换音轨等）；如需公开发布改版，请先联系作者授权
- **代码**：[GPL-3.0](LICENSE)，可自由使用和修改；发布改版时须同样开源并保留署名
- **角色与服饰**：另有权利说明，见各文件夹的 `assets/LICENSE.md`

## 动画一览

| 应用 | 动画 | 安装 |
|---|---|---|
| **Claude** 桌面端 | 月下持剑少女：线稿 → 上色 → 剑光、火凤、烟花，带音效和英文字幕；菜单栏 ✨ 可调背景浓度、开屏音量，可只留动态背景 | [claude/](claude/) |
| **ChatGPT** 桌面端（含 Codex） | 星空塔罗龙娘：发光线稿 → 展翅、七张牌亮起 → 光带环绕 → 光汇入手心 → 甩牌挡嘴，带音效、英文配音和字幕；菜单栏 🌙 可调，和 Claude 版可以同时装；Mac 和 Windows 都有 | [codex/](codex/) |
| **Antigravity**（Google 的 AI 编程工具） | Gemini 双剑少女：发光线稿 → 剑尖星芒 → 双剑相击，带音效、英文配音和字幕；菜单栏 ✦ 可调，和 Claude、GPT 版可以同时装；Mac、Windows 和 Linux 都有 | [antigravity/](antigravity/) |
| **DeepSeek Harness**（DeepSeek 的 AI 编程工具） | 大肥鱼深海弓手：发光线稿 → 跃出海面对月张弓 → 箭拖着光尾消失 → 月下睁眼，带音效、英文配音和字幕；菜单栏 🐟 可调，和 Claude、GPT、Gemini 版可以同时装；Mac 和 Windows 都有 | [deepseek/](deepseek/) |
| **Mac 四合一** | 所有动画菜单栏合并为一个 ✨ 进行管理，装的时候会搬走原版的设置，再问要不要卸掉原版 | [mac-all-in-one/](mac-all-in-one/) |
| **Windows 四合一** | 一个托盘图标同时管 Claude、ChatGPT、Antigravity、DeepSeek Harness 四段动画，装的时候会搬走原版的设置，再问要不要卸掉原版；一行安装见下方[安装](#install-windows) | [windows-all-in-one/](windows-all-in-one/) |
| **AI Wallpaper**（仅 Mac） | 把四段开机动画的循环段放成动态桌面壁纸，另带系统屏保插件，桌面和屏保可分开选；一行安装见下方[安装](#install-mac) | [wallpaper/](wallpaper/) |

更多动画陆续加入。

<p align="center">
  <a href="claude/"><img src="claude/docs/preview.jpg" width="32%" alt="Claude · 月下持剑" title="Claude · 月下持剑"></a>
  <a href="codex/"><img src="codex/docs/preview.jpg" width="32%" alt="GPT · 星空塔罗" title="GPT · 星空塔罗"></a>
  <a href="antigravity/"><img src="antigravity/docs/preview.jpg" width="32%" alt="Gemini · 双剑" title="Gemini · 双剑"></a>
  <br>
  <a href="deepseek/"><img src="deepseek/docs/preview.jpg" width="32%" alt="DeepSeek · 深海弓手" title="DeepSeek · 深海弓手"></a>
  <a href="codex/"><img src="codex/docs/preview-sword.jpg" width="32%" alt="GPT · 龙娘拔剑" title="GPT · 龙娘拔剑"></a>
  <a href="antigravity/"><img src="antigravity/docs/preview-moon.jpg" width="32%" alt="Gemini · 月下舞剑" title="Gemini · 月下舞剑"></a>
</p>

## 安装

<a id="install-mac"></a>
### macOS

需要 macOS 13 或更新（Apple 芯片和 Intel 都行）。打开「终端」，粘贴这一行，回车：

<details open>
<summary>Claude</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/claude/web-install.sh | zsh
```

几秒钟就装好，菜单栏右边（电池左边）出现 ✨，并弹出设置窗口。不需要装 Xcode。

</details>

<details>
<summary>ChatGPT/Codex</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/codex/web-install.sh | zsh
```

</details>

<details>
<summary>Antigravity（Gemini）</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/antigravity/web-install.sh | zsh
```

</details>

<details>
<summary>DeepSeek Harness</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/deepseek/web-install.sh | zsh
```

</details>

<details>
<summary>Mac 四合一</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/mac-all-in-one/web-install.sh | zsh
```

</details>

<details>
<summary>AI Wallpaper</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/wallpaper/web-install.sh | zsh
```

</details>

<details>
<summary>想自己从源码编译？</summary>

需要 Xcode 命令行工具（没有的话先运行 `xcode-select --install`）：

```bash
git clone https://github.com/wynneceles/ai-boot-animations.git
cd ai-boot-animations/claude
./install.sh
```

</details>

<a id="install-windows"></a>
### Windows 10 / 11

打开「PowerShell」（开始菜单搜索 PowerShell），粘贴这一行，回车：

<details open>
<summary>Claude</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/claude/windows/web-install.ps1 | iex
```

</details>

<details>
<summary>ChatGPT/Codex</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/codex/windows/web-install.ps1 | iex
```

</details>

<details>
<summary>Antigravity（Gemini）</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/antigravity/windows/web-install.ps1 | iex
```

</details>

<details>
<summary>DeepSeek Harness</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/deepseek/windows/web-install.ps1 | iex
```

</details>

<details>
<summary>Windows 四合一</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/windows-all-in-one/web-install.ps1 | iex
```

</details>

打不开 raw.githubusercontent.com 的话（以 Claude 为例），把网址换成 `https://cdn.jsdelivr.net/gh/wynneceles/ai-boot-animations@main/claude/windows/web-install.ps1`。

以 Claude 为例：会下载约 48MB，用 Windows 自带的编译器现场编译（不用装任何 SDK），装到**剩余空间最大的非系统盘**（例如 `D:\AIBootAnimations\ClaudeBootAnimation`，只有 C 盘时才装 C 盘；想自己指定位置，先运行 `$env:CBA_DIR='E:\某个文件夹'` 再粘贴安装命令），右下角托盘出现 ✨ 并弹出设置窗口。

<a id="install-linux"></a>
### Linux

目前提供 Antigravity（Gemini）版，打开终端，粘贴这一行，回车：

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/antigravity/linux/web-install.sh | bash
```

## 菜单栏 ✨ 能干什么

装好后菜单栏（Windows 是右下角托盘）常驻一个小星星 ✨，点开就能调，**拖动时立刻生效**：

- **打开 Claude 时**：要不要播开屏动画、要不要留循环背景（两个都关 = 原装 Claude）
- **背景不透明度**：循环背景盖得多浓，0% 到 60%
- **背景停在开屏最后一帧**：开屏放完后背景定格成静态画面，不放循环视频、省电（默认关）
- **开屏音量**：跟随系统音量再按比例调，系统静音时自动没声
- **现在，在 Claude 窗口上**：马上播一次开屏 / 开启循环背景 / 关掉
- **渲染显卡**（仅 Windows 双显卡电脑）：让 Windows 决定（默认）/ 省电（核显）/ 高性能（独显）。哪个更省电、更流畅因机器而异，选完自动重启小程序生效
- **设置窗口、设置文件、卸载**

<p align="center">
  <img src="claude/docs/menu.png" width="300" alt="菜单栏 ✨ 菜单">
  &nbsp;&nbsp;
  <img src="claude/docs/settings.png" width="330" alt="设置窗口">
</p>

详细说明、设置文件参数和卸载见 [claude/README.md](claude/README.md)。

> 非官方同人项目，与各 AI 应用的开发公司无关。Claude 是 Anthropic 的商标，ChatGPT、Codex 是 OpenAI 的商标，Gemini、Antigravity 是 Google 的商标，DeepSeek 是其所有者的商标。
