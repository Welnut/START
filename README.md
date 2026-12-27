# START

START 是一款 Windows 11 开始菜单替代工具，使用 C# 和 WPF 开发。支持拖拽整理应用、自定义分组、图片磁贴、搜索和可调节的玻璃效果。

## 安装

前往 [GitHub Releases](https://github.com/Welnut/START/releases) 下载 `START-Setup-x64.exe`（Windows 11 x64）：

- **自动识别/复用 Windhawk**：安装程序会自动检测本机已有的 Windhawk（便携版或标准安装版）并直接复用，不会覆盖已有主题或配置。
- **按需在线安装 Windhawk**：若未检测到 Windhawk，可勾选「在线安装官方 Windhawk（便携版）」下载官方 Windhawk 1.7.3 离线包并验证 SHA-256 和数字签名，并在安装时自动编译配置任务栏、通知中心、日历与搜索框液态玻璃模块。
- **独立使用**：也可以取消勾选 Windhawk，仅使用 START 的开始菜单和自身玻璃效果。
- **数据保护**：默认安装到 `%LOCALAPPDATA%\Programs\START`，个人布局与配置保存在 `%LOCALAPPDATA%\START`。卸载时默认保留个人布局数据。

## 构建和测试

使用 Windows 11 x64 和 PowerShell。构建脚本调用 Windows 自带的 .NET Framework 4.x 编译器，并自动使用 `$env:WINDIR` 定位系统目录。

```powershell
.\build.ps1
.\build.ps1 -Test
```

程序生成在 `build\START.exe`。加上 `-Test` 会使用临时数据运行测试，日志写入 `build\verify.log`。桌面集成测试会短暂显示窗口，需要已登录的交互式桌面和可见的任务栏。

## 打包安装包

安装 NSIS 3.x 后运行：

```powershell
.\package.ps1
```

安装包生成在 `build\START-Setup-x64.exe`，并会输出 `START.exe` 与安装包的 SHA-256 校验值。

## 使用

运行 `START.exe` 打开菜单。默认接管 Win 键和任务栏开始按钮。按 Shift + Win 可打开系统菜单。常用命令行参数：

```powershell
.\START.exe --properties
.\START.exe --background
.\START.exe --exit
```

在「START 属性」的「关于与维护」中可恢复系统开始菜单或退出程序。默认数据目录为 `%LOCALAPPDATA%\START`。备份布局时保存该目录及图片磁贴引用的原图。

START 自行渲染开始菜单和属性窗口。任务栏、通知中心及日历的玻璃效果依赖另行安装或由安装程序可选配置的 Windhawk 和对应的 Windows 11 Styler 模块。当前版本支持安装目录下的 `windhawk-path.txt`、程序目录下的 `Windhawk`、`%LOCALAPPDATA%\Windhawk` 以及标准安装的 Windhawk 目录。

## 源码与致谢

- [应用源码](outputs/Lumen/source) 沿用早期项目名 Lumen。
- [集成测试](work/sheen/source/VerifyIsolated.cs) 由根目录的构建脚本调用。
- [安装程序与模块源码](installer) 包含 NSIS 安装脚本、Windhawk 配置助手及 `windows-11-taskbar-styler`（含多屏 `isPrimaryMonitor` 支持）、`windows-11-notification-center-styler` 源码。

感谢 [Windhawk](https://windhawk.net/) 及 [m417z](https://github.com/m417z) 的 Windows 11 Taskbar Styler / Notification Center Styler 模块。

## 许可证

本项目采用 [GNU General Public License v3.0](LICENSE)（GPL-3.0）开源。
