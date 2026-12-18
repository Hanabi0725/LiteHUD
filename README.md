# LiteHUD

极简、零注入、原生轻量化的 Windows 实时性能监控悬浮层（替代微星小飞机 / RTSS）。

## 特性

- **极简透明外观**：全透明无底色 + `Bahnschrift SemiBold` + Apple 黑白灰 + 1px 细腻暗边，支持 PerMonitorV2 原生高分渲染。
- **反作弊友好（零注入）**：通过 Windows 内核级 ETW（DXGI / D3D9 / DxgKrnl）实时追踪前台进程帧率，计算 **FPS、1% Low 帧、帧时间 (ms)**，不向游戏注入任何 DLL。
- **低开销 GPU 监控**：直连 NVIDIA `nvml.dll` 读取占用率、核心温度、功耗、核心频率、显存与风扇转速，零命令行轮询卡顿。
- **极致轻量**：纯原生 C# / Win32 分层窗口，无需额外运行时，单文件编译体积约 130 KB（含多分辨率图标），无后台服务残留。

## 快捷键与托盘控制

右键右下角系统托盘图标可进行全部功能设置（自动保存至 `LiteHUD.ini`）：

- `Ctrl + Shift + O`：显示 / 隐藏悬浮窗
- `Ctrl + Shift + L`：切换排列方式（左上角竖排 ↔ 顶部单行横排）
- `Ctrl + Shift + M`：锁定鼠标穿透 / 解锁拖动定位（双击可快速锁定）
- 托盘菜单支持开关 **GPU 功耗/频率/风扇**、**CPU/内存占用**、**帧时间曲线**、**进程名**，以及调节刷新频率（250 / 500 / 1000 ms）与开机自启。

## 编译

无需安装 Visual Studio，Windows 自带 64 位 `.NET Framework` 编译器即可一键构建：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

构建产物为根目录下的 `LiteHUD.exe`。

> 提示：ETW 帧率采集需要管理员权限，或将当前用户一次性加入 Windows 内置的 `Performance Log Users`（性能日志用户）组后注销重登，即可普通权限直接运行。
