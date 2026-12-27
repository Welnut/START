# START

START 是一款 Windows 11 开始菜单替代工具，使用 C# 和 WPF 开发。支持拖拽整理应用、自定义分组、图片磁贴、搜索和可调节的玻璃效果。

## 构建和测试

使用 Windows 11 x64 和 PowerShell。构建脚本调用 Windows 自带的 .NET Framework 4.x 编译器，默认系统目录为 `C:\Windows`。

```powershell
.\build.ps1
.\build.ps1 -Test
```

程序生成在 `build\START.exe`。加上 `-Test` 会使用临时数据运行测试，日志写入 `build\verify.log`。桌面集成测试会短暂显示窗口，需要已登录的交互式桌面和可见的任务栏。

## 使用

运行 `build\START.exe` 打开菜单。默认接管 Win 键和任务栏开始按钮。按 Shift + Win 可打开系统菜单。使用以下命令打开属性或后台启动。

```powershell
.\build\START.exe --properties
.\build\START.exe --background
```

在「START 属性」的「关于与维护」中可恢复系统开始菜单或退出程序。默认数据目录为 `%LOCALAPPDATA%\START`。备份布局时保存该目录及图片磁贴引用的原图。

START 自行渲染开始菜单和属性窗口。任务栏、通知中心及日历的玻璃效果依赖另行安装的 Windhawk 和对应的 Windows 11 Styler 模块。当前版本支持程序目录下的 `Windhawk` 或 `%LOCALAPPDATA%\Windhawk` 便携目录，启用动态任务栏时会更新相应样式配置。

## 源码

- [应用源码](outputs/Lumen/source) 沿用早期项目名 Lumen。
- [集成测试](work/sheen/source/VerifyIsolated.cs) 由根目录的构建脚本调用。
