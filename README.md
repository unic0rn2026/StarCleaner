# 星辰清理 · StarCleaner 2.3

> 独立版双语 Windows 垃圾清理小工具：星空蓝配色，中英文一键切换；白名单驱动、先预览后确认、结果可核对。原创界面与品牌，与火绒官方无关。

📦 **下载**：[Releases · StarCleaner 2.3.0](https://github.com/unic0rn2026/StarCleaner/releases/latest) — 下载 `StarCleaner.exe` 即可使用（单文件、免安装）。

![星辰清理 · 中文扫描结果](screenshots/zh-01-scanned.png)

## 功能一览

- **垃圾清理**：系统临时文件、浏览器缓存、应用与图形缓存、错误报告与日志、回收站五类，一键扫描、逐类勾选、确认后清理。
- **常用软件**：微信 3.x / 4.x、QQ 经典版 / NTQQ、QQ音乐、网易云音乐、钉钉、WPS Office、Microsoft Teams、飞书、腾讯会议。只清理已校验的缓存、临时、日志、崩溃转储与更新包目录，不触碰聊天记录、图片、视频、接收文件、收藏、配置与账号信息。
- **默认不勾选，核对后才清理**：常用软件页首次进入只做扫描预览；展开软件、逐个勾选数据目录、勾选「我已核对清理路径」后清理按钮才启用；改变任一选择会自动重置核对状态。
- **高级工具**：大文件扫描与重复文件查找仅只读；残留检查可勾选失效的卸载/启动项注册表项、计划任务、快捷方式及卸载残留文件，确认后处置。
- **始终以管理员身份运行**：程序与启动器清单为 `requireAdministrator`，启动时 Windows 弹出 UAC 确认，同意后以管理员权限运行日常清理、常用软件清理和残留处置；取消 UAC 则不启动。权限提升不改变任何白名单和路径校验。
- **清理记录与设置**：最近 30 条清理记录（不记录文件路径）；语言偏好与自定义数据目录写入 `%LOCALAPPDATA%\StarCleaner\settings.json`。
- **版本更新**：每次启动时后台检查 GitHub / Gitee 最新 Release；发现比当前版本新的发布时，在标题栏爱心左侧显示「升级 / Update」按钮。点击后从 HTTPS 下载新版单文件 `StarCleaner.exe`（支持 Release 说明中的 `SHA256:` 校验），启动器等待旧进程退出后替换外层 exe 并启动新版。检查失败静默忽略；演练模式不检查更新。
- **其他**：中英文随时切换并记住选择；标题栏心形按钮打开「支持开发者」支付宝捐款二维码（完全自愿）；除启动时向 GitHub / Gitee 查询版本和下载更新外，无其他网络请求、无遥测、无广告。
- **安全设计**：目录白名单；不跟随符号链接 / 目录联接（含祖先）；最近 10 分钟文件保护；占用文件跳过，不结束进程、不夺取所有权。
- **系统要求**：Windows 10 x64（1607+）/ Windows 11 x64；单个 `StarCleaner.exe`（内置 .NET 7 运行时与 WPF 原生库），无需安装 .NET；启动时需要管理员权限（UAC 确认）。
- **单文件部署**：`StarCleaner.exe` 是单文件启动器，内嵌完整便携运行时。首次启动时自动解压到 exe 同级的隐藏目录 `StarCleaner.runtime`（若该位置不可写则回退到 `%LOCALAPPDATA%\StarCleaner\runtime`），之后直接复用；不写入 `%TEMP%\.net`，解决普通用户在包含中文的目录下启动失败的问题。只需分发/复制这一个 exe；隐藏目录是程序自身缓存，无需手动保留或备份。

## 快速开始

1. 双击 `StarCleaner.exe` 即可；首次运行会在同级创建隐藏的 `StarCleaner.runtime` 并自动启动界面（约 2–10 秒）。首次运行若触发 SmartScreen，核对来源后选「更多信息 → 仍要运行」。
2. 「垃圾清理」：等待自动扫描 → 展开分类查看位置和大小 → 勾选 → 「一键清理」→ 确认弹窗 → 完成后自动复扫。
3. 「常用软件」：展开软件 → 勾选要清理的数据目录（或勾选软件行全选）→ 勾选「我已核对清理路径」→ 「清理所选软件缓存」→ 再次确认。未勾选的目录不会被清理。
4. 「高级工具」：大文件 / 重复文件仅只读；残留检查勾选并确认后处置（程序已以管理员身份运行）。
5. 系统级残留（Windows 更新缓存、`Windows.old`、系统内存转储、组件存储等）请点主界面右下「Windows 官方深度清理」，通过 Windows 磁盘清理 / 存储感知处理（唯一入口）。
6. 启动后若 GitHub / Gitee 上有新版本，标题栏爱心左侧会出现「升级」按钮，点击即可下载并替换为新版。

快捷键：`F5` 重新扫描当前页，`Esc` 关闭弹窗。支持拖动、缩放、最大化和还原窗口。

## 清理范围摘要

| 分类 | 覆盖内容（均由代码内白名单限定） |
| --- | --- |
| 系统临时文件 | `%TEMP%`、`%LOCALAPPDATA%\Temp`、`%SystemRoot%\Temp`；10 分钟保护 |
| 浏览器缓存 | Edge / Chrome / Brave / Vivaldi / Opera（含 Beta/Dev 等）、Firefox 的 Cache、Code Cache、GPU/Shader 缓存、Service Worker、崩溃报告；不扫描奇安信浏览器 |
| 应用与图形缓存 | DX/NVIDIA/AMD/Intel 着色器缓存、远程桌面缓存、Explorer 缩略图/图标缓存、UWP 的 `AC\INetCache` / `AC\Temp` / `TempState` |
| 错误报告与日志 | CrashDumps、WER、`%SystemRoot%\Minidump`、LiveKernelReports、Windows 系统日志 |
| 回收站 | Windows Shell 查询与清空；清空前单独提示不可恢复 |

- 常用软件只匹配已知安全缓存名，并明确排除 `Local Storage` / `IndexedDB` / `databases` / `config` / `backup` 等用户数据。
- 有意不做：通用注册表清理、软件卸载、启动项修改、定时后台清理、强制解锁 / 夺取所有权、结束进程删文件。

## 安全设计

1. **白名单驱动**：系统清理目标来自代码内目录；常用软件来自版本规则与缓存名白名单，不接受任意删除路径。
2. **文件级模式白名单**：Explorer 只匹配 `thumbcache_*.db` / `iconcache_*.db`；Teams 仅根目录 `logs.txt`；模式禁止路径分隔符与 `..`。
3. **不跟随重解析点**：根、任意祖先、子目录或文件带 ReparsePoint 时跳过；残留目录/快捷方式同样检查祖先重解析点。
4. **最近文件保护**：Temp、UWP Temp、WER、Minidump、浏览器 Crash 等同时检查创建与修改时间，10 分钟内跳过。
5. **占用文件跳过**：不强制结束进程、不夺取所有权、不改 ACL。
6. **预览与复核门禁**：常用软件默认全不勾选；必须逐项勾选并核对路径；运行中的软件禁用；清理前再次检查进程。
7. **残留处置二次校验**：仅处置已勾选并确认的项目；注册表仅允许卸载子键或 `Run`/`RunOnce` 值；计划任务/快捷方式/残留目录均做路径边界与重解析点检查；执行前再次验证。
8. **管理员权限与清单**：启动器与主程序清单均为 `requireAdministrator`，由 UAC 在启动时明确确认；取消 UAC 不创建进程；管理员权限不改变任何白名单、路径与动作校验。
9. **网络与隐私**：仅启动时向 GitHub API / Gitee API 查询最新 Release，并在用户点击升级后从 Release 资产地址通过 HTTPS 下载新版；不发送设备信息或使用数据，无遥测、无广告、无其他网络请求；清理记录、语言、自定义目录只写本机。

## 沙盒演练模式

```powershell
& ".\StarCleaner.exe" --sandbox "D:\CleanerSandbox"
```

- 沙盒只在指定空目录（或含 `.starcleaner-sandbox` 标记的既有演练目录）内运行，不读真实注册表、计划任务与快捷方式，不调用真实回收站。
- 系统清理使用 `temp`、`browser`、`app-cache`、`logs`、`recycle-bin`；常用软件使用 `app-sandbox` 模拟目录。
- 已有内容的普通文件夹会被拒绝，避免误把已有 `temp` / `logs` 当演练目录。

## Windows 兼容性

| 系统 | 支持 |
| --- | --- |
| Windows 11 x64 | 支持（Win11 圆角、存储感知、磁盘清理） |
| Windows 10 x64 1703+ | 支持（存储感知入口可用） |
| Windows 10 x64 1607 | 支持基础清理（存储感知入口自动隐藏，保留磁盘清理） |
| Windows 7 / 8 / 8.1 / 32 位 | 不支持（需 .NET 7 / WPF，发布包 win-x64） |

## 项目结构

```text
StarCleaner.sln
├─ src/StarCleaner.Core/    # 无 UI 依赖的清理与探测核心
├─ src/StarCleaner.App/     # WPF 桌面界面
└─ tests/StarCleaner.Tests/ # 零第三方依赖的控制台测试（34 项）
```

## 截图

| 高级工具 | 常用软件预览 |
| --- | --- |
| ![高级工具](screenshots/advanced-zh.png) | ![常用软件](screenshots/apps-zh-01-preview.png) |

| 清理前确认 | Windows 官方深度清理 |
| --- | --- |
| ![确认清理](screenshots/apps-zh-03-confirm.png) | ![Windows 官方深度清理](screenshots/official-tools-zh.png) |

| 主界面 |
| --- |
| ![主界面](screenshots/zh-01-scanned.png) |

## 许可

本项目基于 [MIT License](LICENSE) 开源。
