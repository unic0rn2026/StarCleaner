# 星辰清理 StarCleaner 2.5.1

> 打开即用的 Windows 垃圾清理工具，支持中英文，只清理确认过的缓存和临时文件，不碰聊天记录、照片等重要资料。

![星辰清理主界面](screenshots/zh-01-scanned.png)

## 功能

- **垃圾清理**：系统临时文件、浏览器缓存、应用与显卡缓存、错误报告与日志、回收站；分类可自由勾选，清理前后自动扫描确认。
- **常用软件清理**：支持微信、企业微信、QQ、QQ音乐、网易云音乐、钉钉、WPS Office、Microsoft Teams、飞书、腾讯会议、百度网盘、腾讯视频、爱奇艺、优酷。默认不勾选，需先展开核对路径；只清理缓存、日志、崩溃记录和更新包，不碰聊天记录、图片、视频、配置和账号数据。
- **高级工具**：大文件扫描（≥ 50 MB）、重复文件查找（只读展示）、残留检查（失效的卸载项/启动项/计划任务/服务项/快捷方式/空文件夹/卸载残留，以及注册表垃圾和使用痕迹；可勾选并确认后处置。注册表垃圾含失效的 App Paths 与 RegisteredApplications，使用痕迹含最近文档、跳转列表、运行框和输入路径记录，只清理记录不删除文件本体）。
- **其他**：中英文切换、最近 30 条清理记录、自动检查更新（中文优先 Gitee、英文优先 GitHub，失败自动切换另一条线路）、离线可用、无广告、不收集数据。

## 使用

1. 双击 `StarCleaner.exe`，等待扫描完成；普通启动不需要管理员权限。
2. 「垃圾清理」页按需取消勾选分类，点「一键清理」并确认。
3. 「常用软件」页先展开软件、勾选要清理的目录，勾选「我已核对清理路径」，再点清理并确认。
4. 「高级工具」页可只读查看大文件和重复文件，或勾选确认后处置残留项。
5. 清理 `Windows.old`、系统更新缓存等系统保护区：点击右下角「Windows 官方深度清理」，使用 Windows 自带的磁盘清理 / 存储感知。

> 点击清理时如当前不是管理员，会询问是否以管理员身份重新启动；选择「是」并通过 UAC 后，程序会以正常窗口打开并回到对应页面。

## 安全与权限

- 只清理内置白名单目录，不跟随符号链接 / 目录联接；
- 最近 10 分钟内修改的临时文件、正在占用的文件会自动跳过；
- 常用软件默认不勾选，清理和残留处置前均需确认；
- 注册表清理仅限卸载项、启动项、App Paths、RegisteredApplications 等白名单区域，执行前再次核对目标仍失效；使用痕迹只清记录，不删除文档、图片等文件本体；
- 普通启动以普通权限运行，仅在需要清理受保护内容时按需提权。

## 系统要求

- Windows 11 / Windows 10（1607 及以上，32/64 位）/ Windows 8.1 / Windows 7 SP1 / Windows Server（需安装桌面体验）；
- .NET Framework 4.6.2 或更高版本（Windows 10 1607+ 和 Windows 11 已自带；Windows 7 还需安装 SHA-2 更新）；
- 单文件运行，无需安装。首次运行会在 exe 旁生成隐藏的 `StarCleaner.runtime` 运行目录，后续自动复用；复制 `StarCleaner.exe` 即可带到其他电脑使用。

## 常见问题

**提示「Windows 已保护你的电脑」？**
点「更多信息 → 仍要运行」。程序未购买代码签名证书，请从发布页下载。

**会清理聊天记录或照片吗？**
不会。常用软件只清理缓存、日志、临时文件和更新包。

**怎么更新？**
程序启动后在后台检查更新；有新版本时点击标题栏爱心左侧的更新图标，再点「升级到 vX」。

**怎么卸载？清理记录在哪里？**
没有安装过程，删除 `StarCleaner.exe` 即可；如需彻底清理，再删除同目录隐藏文件夹 `StarCleaner.runtime` 和 `%LOCALAPPDATA%\StarCleaner`。清理记录保存在 `%LOCALAPPDATA%\StarCleaner\`，最多 30 条，不记录具体文件路径。

## 界面截图

| 高级工具 | 常用软件预览 |
| --- | --- |
| ![高级工具](screenshots/advanced-zh.png) | ![常用软件](screenshots/apps-zh-01-preview.png) |

| 清理前确认 | Windows 官方深度清理 |
| --- | --- |
| ![确认清理](screenshots/apps-zh-03-confirm.png) | ![Windows 官方深度清理](screenshots/official-tools-zh.png) |

<details>
<summary>开发者：构建与发布</summary>

- 技术栈：.NET Framework 4.6.2（AnyCPU）、WPF；核心逻辑与界面分离，测试位于 `tests/StarCleaner.Tests`。
- 构建 / 测试：`dotnet build StarCleaner.sln -c Release`；`dotnet run --project tests/StarCleaner.Tests/StarCleaner.Tests.csproj -c Release`。
- 发布：内层 `dotnet publish src/StarCleaner.App/StarCleaner.App.csproj -c Release -o publish`，打包为 `payload.zip` 后由 `src/StarCleaner.Launcher/Launcher.cs` 编译单文件 `StarCleaner.exe`（详见 `.project/ARCHITECTURE.md`）。
- 新版本 Release 需上传 `StarCleaner.exe`，并在说明中写 `SHA256: <64位十六进制>`；详细安全约束见 `.project/SECURITY-AUDIT.md`。

</details>

## 许可证

Copyright (C) 2026 unic0rn2026

本项目基于 [GNU General Public License v3.0 (GPL-3.0)](LICENSE) 开源。
