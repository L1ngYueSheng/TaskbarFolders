# TaskbarFolders（任务栏文件夹）

[中文说明](#中文说明) | [English](#english)

> Windows desktop lightweight taskbar folder & global-hotkey app grid launcher. Built natively on `.NET Framework 4.8` (C# 5 / WPF / WinForms / Win32 P/Invoke, `x64`) with **zero `explorer.exe` injection** and **no administrator privileges required**.

## 下载与校验 / Download & Checksums

- **便携压缩包 / Portable ZIP**: [TaskbarFolders-Portable-x64.zip](https://github.com/L1ngYueSheng/TaskbarFolders/releases/latest/download/TaskbarFolders-Portable-x64.zip)
- **SHA-256 校验 / Checksums**: [SHA256SUMS.txt](https://github.com/L1ngYueSheng/TaskbarFolders/releases/latest/download/SHA256SUMS.txt)
- **全部发行版 / All Releases**: https://github.com/L1ngYueSheng/TaskbarFolders/releases

---

## 中文说明

### 项目简介

**TaskbarFolders（任务栏文件夹）** 是一款专为 Windows 10（22H2）/ Windows 11 打造的轻量级任务栏文件夹与快捷启动工具：

- **原生固定 + 全局快捷键双入口**：支持将文件夹直接固定为原生任务栏图标（像手机桌面文件夹一样点开应用网格），也支持按下自定义全局快捷键（默认 `Alt + Q`）在鼠标位置旁瞬间呼出「总文件夹」总览。
- **零侵入、低占用、纯离线**：不注入 `explorer.exe`、不篡改系统任务栏或工作区布局、无需管理员权限即可运行；纯本地文件与 `.json` 配置，无任何联网请求。

---

### 快速安装与首次配置（5 分钟上手）

#### 方式一：便携版直接运行（单目录免安装）

1. 下载并解压 `TaskbarFolders-Portable-x64.zip` 至任意本地目录（或打开交付目录 `dist\TaskbarFolders-Portable\`）。
2. 双击运行 `TaskbarFolders.exe`。
3. 首次启动会在后台常驻运行并在系统托盘显示图标，同时自动创建默认文件夹根目录 `%USERPROFILE%\TaskbarFolders` 与配置文件 `%APPDATA%\TaskbarFolders\folders.json`（默认不额外遮挡任务栏）。
4. 右键系统托盘图标选择 **新建文件夹**（或按下 `Alt + Q` 打开总览后创建/管理文件夹）。
5. 将桌面或开始菜单中的 `.lnk`、`.url` 或 `.exe` 直接拖入弹出面板（或点击面板底部 `+ 添加应用`），即可开始使用。

#### 方式二：安装到当前用户目录（带开始菜单快捷方式与可选自启）

在便携版目录中以普通用户权限执行：

```powershell
# 安装至 %LOCALAPPDATA%\Programs\TaskbarFolders，创建开始菜单快捷方式并开启当前用户开机自启
powershell -ExecutionPolicy Bypass -File .\Install.ps1 -EnableAutoStart -LaunchAfterInstall
```

#### 卸载（完整保留用户文件夹与配置）

在安装目录执行 `Uninstall.ps1`（不会删除 `%USERPROFILE%\TaskbarFolders` 或自定义根目录，也不会删除 `%APPDATA%\TaskbarFolders\folders.json`）：

```powershell
powershell -ExecutionPolicy Bypass -File .\Uninstall.ps1
```

---

### 核心功能

1. **全局快捷键在鼠标旁呼出「总文件夹」与智能贴边翻转**
   - 支持在设置中自定义全局快捷键（默认 `Alt + Q`，基于 Win32 `RegisterHotKey` 实现）。
   - 按下后在鼠标指针右方弹出全部一级文件夹总览；若鼠标靠近屏幕右缘或下缘空间不足，自动向鼠标左侧或上方翻转并夹紧在当前显示器工作区内。
   - 点击总览中的任意文件夹即可直接进入该文件夹的应用网格，左上角提供 `← 返回` 按钮（也支持 `Backspace` 键）随时退回总文件夹总览。

2. **自定义文件夹图标与原生「固定到任务栏」两步指引**
   - 每个文件夹自动在 `%APPDATA%\TaskbarFolders\PinnedShortcuts\` 生成带有独立 `System.AppUserModel.ID`（`TaskbarFolders.Folder.<id>`）的 `.lnk` 快捷方式，通过 `WM_COPYDATA` 单例通信，点击任务栏图标即在对应位置上方弹出应用网格。
   - 支持在总览文件夹右键菜单或托盘 `文件夹管理（改图标/重命名）` 中为任意文件夹更换自定义图标（`.png` / `.ico` / `.jpg` / `.bmp`，自动转为高清晰多尺寸 ICO）或恢复默认图标。
   - 点击 **固定到任务栏...** 后，程序会自动生成并更新专属 `.lnk` 快捷方式，在资源管理器中选中该快捷方式并弹出清晰的「两步固定指引」（右键选中文件 -> Win11 点「显示更多选项」->「固定到任务栏」），可自由混排到原生任务栏任意位置。
   - 设置中也可按需切换开启「贴靠任务栏上方悬浮栏」。

3. **单例应用网格弹出面板**
   - 全局单窗口复用，按按钮或光标物理像素精准锚定并夹紧到显示器工作区；支持 `4–6` 列自适应、48×48 高清图标、超长名称省略与超出高度自动滚动。
   - 支持面板内拖拽调整应用顺序（写入 `itemsOrder`）、外部拖入 `.lnk` / `.url` / `.exe` 自动复制收纳（不移动原文件）、`+ 添加应用`、应用重命名与安全移除。

4. **完整快捷方式解析与启动**
   - 通过原生 COM `IShellLinkW` 只读解析 `.lnk`（目标、参数、工作目录、图标位置、Shell PIDL）、INI 解析 `.url`、直接校验 `.exe`。
   - 失效快捷方式显示红色 `!` 标记与明确错误提示；应用右键菜单支持 `打开所在位置`、`以管理员身份运行`、`重命名`、`从文件夹移除`。

5. **外观主题与真圆角动效**
   - 支持跟随系统深浅色或手动切换（`Auto` / `Light` / `Dark`）。
   - Windows 11（Build ≥ 22000）采用原生 DWM `DWMWA_WINDOW_CORNER_PREFERENCE` 真圆角与亚克力背景；Windows 10 采用纯正 WPF 抗锯齿圆角与无裁切柔光阴影，彻底杜绝「伪圆框」矩形黑边伪影。支持 ≤ 150ms 开关动画（可关闭）。

6. **多屏高 DPI、全屏防遮挡与多级子文件夹实时同步**
   - 基于 `GetDpiForMonitor` 物理像素精准计算（支持异缩放双屏与负坐标副屏），响应 `WM_DPICHANGED`、分辨率与工作区变更；全屏游戏/视频、演示模式或自动隐藏任务栏贴边收起时自动隐藏并阻止误弹窗。
   - **支持多级嵌套子文件夹**：一级文件夹内的子目录（最多 8 层）自动显示为可点击进入的文件夹图标，标题栏展示层级面包屑并支持 `← 返回` / `Backspace` 逐级退回上一级。`FileSystemWatcher` 150ms 防抖实时同步多级子目录与其中的快捷方式变动；支持更换根目录与当前用户级开机自启（`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`）。

---

### 快捷键与鼠标操作

#### 键盘导航

| 按键 | 功能 |
|---|---|
| `Alt + Q`（可在设置中自定义） | 在鼠标指针旁呼出 / 关闭「总文件夹」总览 |
| `Backspace` | 从单文件夹应用网格返回「总文件夹」总览 |
| `↑` / `↓` / `←` / `→` | 在网格中移动当前选中项（自动滚动入视野） |
| `Home` / `End` | 跳转至当前列表第一个 / 最后一个项目 |
| `Enter` | 进入选中的文件夹或启动选中的应用并收起面板 |
| `Esc` | 立即关闭弹出面板 |

#### 鼠标操作

- **点击任务栏固定文件夹图标 / 悬浮按钮**：打开或切换对应文件夹应用网格；点击面板外或启动应用后自动收起。
- **拖拽 `.lnk` / `.url` / `.exe` 到面板或悬浮按钮**：复制到对应文件夹（`.exe` 自动创建 `.lnk`），绝不移动原文件。
- **面板内拖拽应用图标**：自定义应用排列顺序并持久保存。
- **右键总览文件夹 / 托盘「文件夹管理」**：更换自定义图标、恢复默认图标、重命名、固定到任务栏、打开所在文件夹、删除文件夹。

---

### 目录结构

#### 1. 交付版目录（`dist\TaskbarFolders-Portable\`）

```text
TaskbarFolders-Portable/
├─ TaskbarFolders.exe           # 主程序（.NET Framework 4.8, x64）
├─ TaskbarFolders.exe.config    # 运行时配置（Per-Monitor DPI 缩放）
├─ TaskbarFolders.Data.dll      # 数据模型、folders.json 原子存储、自启与目录监听
├─ TaskbarFolders.Shell.dll     # Win32 宿主、热键、固定快捷方式、主题与设置窗口
├─ TaskbarFolders.Launcher.dll  # COM IShellLinkW 解析与 ShellExecuteEx 启动器
├─ TaskbarFolders.Panel.dll     # 单例弹出网格面板与多屏物理像素锚定计算
├─ Install.ps1                  # 当前用户安装脚本（无需管理员）
├─ Uninstall.ps1                # 当前用户卸载脚本（保留用户文件夹与配置）
├─ 使用说明.txt                 # 中英文快速使用说明
├─ LICENSE                      # MIT 开源许可证
└─ README.md                    # 双语说明文档
```

#### 2. 运行时用户数据路径

| 用途 | 默认路径 |
|---|---|
| 任务栏文件夹根目录 | `%USERPROFILE%\TaskbarFolders`（可在设置中修改，仅映射一级子目录） |
| 配置文件与顺序/外观设置 | `%APPDATA%\TaskbarFolders\folders.json`（含 `.bak` 备份与损坏恢复） |
| 原生固定快捷方式与定制图标 | `%APPDATA%\TaskbarFolders\PinnedShortcuts\` |
| 滚动日志目录 | `%LOCALAPPDATA%\TaskbarFolders\logs\taskbarfolders-yyyyMMdd.log`（保留 14 天） |
| 当前用户开机自启项 | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` -> `TaskbarFolders` |

#### 3. 源码与测试工程目录

```text
TaskbarFolders/
├─ TaskbarFolders.sln
├─ build.ps1                          # 命令行一键构建（build\）
├─ package.ps1                        # 一键打包便携目录、ZIP 与 SHA256 校验（dist\）
├─ assets/app.ico                     # 多分辨率应用图标
├─ tools/
│  ├─ generate_icon.ps1               # 图标生成脚本
│  ├─ Install.ps1                     # 当前用户安装脚本源码
│  ├─ Uninstall.ps1                   # 当前用户卸载脚本源码
│  └─ backup_release.py               # 双盘版本归档脚本
├─ src/
│  ├─ TaskbarFolders.App/             # 入口、单实例互斥、托盘菜单与生命周期协调
│  ├─ TaskbarFolders.Data/            # 路径、日志、模型、folders.json 原子读写与监听
│  ├─ TaskbarFolders.Shell/           # Win32 宿主、全局热键、固定快捷方式、主题与设置窗
│  ├─ TaskbarFolders.Panel/           # 弹出网格面板、总览/子目录导航与跨屏夹紧计算
│  └─ TaskbarFolders.Launcher/        # COM IShellLinkW 解析与 ShellExecuteEx 启动
└─ tests/
   ├─ SmokeTest.TF01.ps1 .. TF11.ps1  # 工单自动化冒烟与验收测试
   ├─ SmokeTest.HotkeyOverview.ps1    # 全局热键总览与边缘翻转测试
   ├─ SmokeTest.PinnedAndEmbedded.ps1 # 原生任务栏固定快捷方式测试
   └─ TaskbarFolders.*.Tests.cs       # C# 自动化测试套件
```

---

### 已知限制

1. **零侵入设计**：不注入 `explorer.exe`，不通过 `SHAppBarMessage(ABM_NEW)` 挤压桌面工作区，也不直接改写系统任务栏锁定数据库；固定到原生任务栏需用户在资源管理器中完成一次右键「固定到任务栏」系统确认。
2. **目录层级支持**：根目录下的一级子目录支持独立固定到任务栏或排序定制；内部嵌套的多级子文件夹（最多 8 层）支持逐级点击进入与返回，每个目录内均识别 `.lnk`、`.url`、`.exe`。
3. **纯本地离线工具**：不包含联网请求、云同步或自动更新。
4. **权限边界**：全程运行在普通用户权限下；仅当用户主动右键应用选择 `以管理员身份运行` 时由 Windows `runas` 触发 UAC 提权提示。

---

### 从源码构建、打包与测试

- **技术栈**：C# 5 / **.NET Framework 4.8 + WPF + WinForms（`NotifyIcon`）+ Win32 P/Invoke**（`x64`）。无需额外安装 `.NET SDK`，Windows 10/11 原生 `csc.exe` 或 VS BuildTools `MSBuild` 即可直接构建。

```powershell
# 1. 编译 Release x64（输出到 build\）
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 2. 打包便携版与 ZIP 压缩包（输出到 dist\）
powershell -ExecutionPolicy Bypass -File .\package.ps1

# 3. 运行核心冒烟与验收测试
powershell -ExecutionPolicy Bypass -File .\tests\SmokeTest.HotkeyOverview.ps1
powershell -ExecutionPolicy Bypass -File .\tests\SmokeTest.PinnedAndEmbedded.ps1
powershell -ExecutionPolicy Bypass -File .\tests\SmokeTest.TF11.ps1
```

---

## English

### Overview

**TaskbarFolders** is a lightweight, native Windows 10 (22H2) / Windows 11 taskbar folder and quick-launch grid utility:

- **Dual Quick-Launch Workflow**: Pin individual folders natively to the Windows taskbar (each with an isolated `AppUserModelID` shortcut that pops up a mobile-style app grid above the taskbar) **or** press a customizable global hotkey (default `Alt + Q`) to open a unified **Root Folder Overview** right next to your mouse cursor.
- **Zero Injection & Offline-First**: Runs strictly under standard user privileges with zero `explorer.exe` injection, no telemetry, no network calls, and atomic local JSON configuration.

---

### Quick Start (5 Minutes)

#### Option 1: Portable Edition (No Installation Required)

1. Download and extract `TaskbarFolders-Portable-x64.zip` to any local directory.
2. Double-click `TaskbarFolders.exe` to start it in the system tray.
3. On first launch, `%USERPROFILE%\TaskbarFolders` and `%APPDATA%\TaskbarFolders\folders.json` are created automatically without cluttering your taskbar.
4. Right-click the tray icon -> **新建文件夹** (New Folder), or press `Alt + Q` to manage folders.
5. Drag `.lnk`, `.url`, or `.exe` shortcuts from Desktop / Start Menu into the popup panel (or click `+ 添加应用` / Add App) to populate your folder.

#### Option 2: Per-User Install (Start Menu Shortcut & Optional Auto-Start)

From the portable directory (standard user privileges, no UAC needed):

```powershell
# Installs to %LOCALAPPDATA%\Programs\TaskbarFolders, adds Start Menu shortcut and HKCU Run entry
powershell -ExecutionPolicy Bypass -File .\Install.ps1 -EnableAutoStart -LaunchAfterInstall
```

#### Clean Uninstall (Preserves All User Folders & Config)

```powershell
powershell -ExecutionPolicy Bypass -File .\Uninstall.ps1
```

---

### Key Features

1. **Customizable Global Hotkey Root Overview & Smart Edge Flipping**
   - Configurable global hotkey (default `Alt + Q`, powered by Win32 `RegisterHotKey`).
   - Opens the **Root Folder Overview** to the right of your cursor; automatically flips left and/or up when near screen edges so the panel never clips off-screen.
   - Click any folder tile to drill straight into its app grid, and use the top-left `← 返回` (Back) button or `Backspace` key to return to the overview.

2. **Custom Folder Icons & Native "Pin to Taskbar" Workflow**
   - Supports assigning custom icons (`.png`, `.ico`, `.jpg`, `.bmp` — automatically converted into multi-resolution ICOs) or restoring the default folder icon via the overview context menu or tray `文件夹管理` submenu.
   - Generates a dedicated `.lnk` per folder under `%APPDATA%\TaskbarFolders\PinnedShortcuts\` with a unique `System.AppUserModel.ID` (`TaskbarFolders.Folder.<id>`) and `WM_COPYDATA` IPC routing so clicking a pinned taskbar icon opens its grid cleanly right above the clicked icon.
   - Clicking **固定到任务栏...** updates the `.lnk`, highlights it in File Explorer, and displays a concise 2-step guide to pin it anywhere on your native taskbar. An optional floating taskbar dock bar is also available in Settings.

3. **Singleton High-DPI App Grid Popup**
   - Reuses a single WPF popup window across all folders, anchored accurately in physical pixels via `GetDpiForMonitor` and clamped within the active monitor work area.
   - Adaptive `4–6` column layout, sharp 48×48 icons, automatic scrolling when exceeding max panel height, drag-and-drop reordering (`itemsOrder`), and safe shortcut copying for dropped `.lnk` / `.url` / `.exe` files without moving originals.

4. **Native Shortcut Resolution & Launching**
   - Read-only COM `IShellLinkW` resolution for `.lnk` (target, arguments, working directory, icon location, Shell PIDL), INI parsing for `.url`, and direct `.exe` validation.
   - Missing targets are flagged with a red `!` badge; item context menu supports *Open file location*, *Run as administrator*, *Rename*, and *Remove from folder*.

5. **Themes, Crisp Rounded Corners & Animations**
   - Follows Windows theme automatically or overrides with `Light` / `Dark`.
   - Uses native DWM acrylic + `DWMWA_WINDOW_CORNER_PREFERENCE` on Windows 11 (Build ≥ 22000), and crisp anti-aliased WPF `CornerRadius` with unclipped soft drop shadow on Windows 10 (no blurred rectangular corner artifacts). Optional ≤ 150ms open/close animations.

6. **Multi-Monitor, Mixed-DPI, Nested Subfolders & Real-Time Sync**
   - Supports mixed-DPI monitors and negative-coordinate secondary displays; responds to `WM_DPICHANGED`, display settings, and work-area changes.
   - Automatically suppresses/hides when fullscreen apps/games, presentation mode, or auto-hide taskbars are active.
   - **Multi-Level Nested Subfolders**: Supports nested child folders (up to 8 levels deep) with breadcrumb headers, step-by-step `← 返回` / `Backspace` navigation, and real-time 150ms debounced `FileSystemWatcher` synchronization.

---

### Keyboard Shortcuts & Mouse Controls

| Shortcut / Action | Behavior |
|---|---|
| `Alt + Q` *(customizable)* | Toggle Root Folder Overview next to cursor |
| `Backspace` | Navigate back from a folder grid to Root Folder Overview |
| `↑` / `↓` / `←` / `→` | Move grid selection (auto-scrolls into view) |
| `Home` / `End` | Jump to first / last item |
| `Enter` | Open selected folder or launch selected app and dismiss panel |
| `Esc` | Dismiss popup immediately |
| Drag `.lnk` / `.url` / `.exe` into panel | Copies shortcut into folder (generates `.lnk` for `.exe`) without moving source |
| Drag icons inside panel | Reorders items and persists `itemsOrder` to `folders.json` |
| Right-click overview folder / tray submenu | Change custom icon, restore default, rename, pin to taskbar, open folder, or delete |

---

### Build, Package & Test from Source

- **Tech Stack**: C# 5 / **.NET Framework 4.8 + WPF + WinForms (`NotifyIcon`) + Win32 P/Invoke** (`x64`). Built directly with native `csc.exe` (`build.ps1`) or VS BuildTools `MSBuild` (`TaskbarFolders.sln`) — no extra `.NET SDK` required.

```powershell
# 1. Build Release x64 binaries (to build\)
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 2. Package portable folder, ZIP archive & SHA256SUMS.txt (to dist\)
powershell -ExecutionPolicy Bypass -File .\package.ps1

# 3. Run automated verification suites
powershell -ExecutionPolicy Bypass -File .\tests\SmokeTest.HotkeyOverview.ps1
powershell -ExecutionPolicy Bypass -File .\tests\SmokeTest.PinnedAndEmbedded.ps1
powershell -ExecutionPolicy Bypass -File .\tests\SmokeTest.TF11.ps1
```

---

## License

[MIT License](./LICENSE) © 2026 L1ngYueSheng
