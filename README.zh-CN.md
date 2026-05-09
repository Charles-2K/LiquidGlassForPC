<h1 align="center">LiquidGlassForPC</h1>

<p align="center"><a href="README.md">English</a> | 简体中文</p>

LiquidGlassForPC 是一个 Windows 桌面液态玻璃 / Acrylic 面板库，并带有一个 DockDemo 演示程序。
它用 Win32、DirectComposition 和 Windows Graphics Capture 做桌面采样、模糊、折射、圆角裁剪和录制合成。
宿主应用负责自己的 UI、交互和 overlay，库只提供玻璃面板能力。

<p align="center">
  <img src="assets/dock-demo.webp" alt="DockDemo 预览" width="680">
</p>

## DockDemo

DockDemo 是这个库的主要演示应用：它在屏幕底部显示一个 dock，包含应用图标、左侧录像按钮和设置按钮。
Demo 展示两种显示效果：液态玻璃和 Acrylic；相比直接使用 WinUI Acrylic，这里的面板圆角可以在配置里自定义。
Dock UI、设置面板、应用发现、固定状态和录制入口都属于 demo 自己的实现，不是库的强绑定功能。

Dock 模式下，录像需要点击 dock 左侧的录像按钮开始或停止。
非 Dock 模式下，Record 和设置按钮会保留在玻璃中央；从这个模式开始录像时只录玻璃，不录这两个按钮。
默认配置在 `apps/DockDemo/liquid-glass-for-pc.config.xml`；单文件发布时配置会内嵌进 exe，同目录外部配置可以覆盖默认值。

## Implementation Notes

这个库是纯 vibe 出来的，shader 的部分实现参考了 [Kyant0/AndroidLiquidGlass](https://github.com/Kyant0/AndroidLiquidGlass)。

## Build On Windows

打开 **x64 Native Tools Command Prompt for VS**，或先初始化 `vcvars64.bat`，然后运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

这会构建 native presenter，并发布一个便携 exe：

```text
release\LiquidGlassForPCDemo.exe
```

WebView2 仍然是系统运行时依赖。

## Source

库源码说明在 [`src/README.md`](src/README.md)。
