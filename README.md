<h1 align="center">LiquidGlassForPC</h1>

<p align="center">English | <a href="README.zh-CN.md">简体中文</a></p>

LiquidGlassForPC is a Windows desktop liquid glass / Acrylic panel library with a DockDemo sample app.
It uses Win32, DirectComposition, and Windows Graphics Capture for desktop sampling, blur, refraction, rounded clipping, and recording composition.
Host apps own their UI, interactions, and overlays; the library only provides the glass panel capability.

<p align="center">
  <img src="assets/dock-demo.webp" alt="DockDemo preview" width="680">
</p>

## DockDemo

DockDemo is the main sample app for the library: it displays a dock at the bottom of the screen with app icons, a recording button on the left, and a settings button.
The demo presents two visual styles: liquid glass and Acrylic; compared with using WinUI Acrylic directly, this panel supports custom rounded corners through configuration.
Dock UI, settings UI, app discovery, pin state, and the recording entry point are demo-owned implementation details, not hard-bound library features.

To record in dock mode, use the recording button on the left side of the dock to start or stop capture.
In non-dock mode, Record and Settings stay centered on the glass; recording from that mode captures only the glass and excludes those two buttons.
The default config is `apps/DockDemo/liquid-glass-for-pc.config.xml`; for single-file publishing the config is embedded in the executable, and an external config next to the exe can override the defaults.

## Implementation Notes

This library was pure vibe coded, with part of the shader implementation referencing [Kyant0/AndroidLiquidGlass](https://github.com/Kyant0/AndroidLiquidGlass).

## Build On Windows

Open **x64 Native Tools Command Prompt for VS** or initialize `vcvars64.bat`, then run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This builds the native presenter and publishes one portable executable:

```text
release\LiquidGlassForPCDemo.exe
```

WebView2 remains a system runtime dependency.

## Source

Library source notes live in [`src/README.md`](src/README.md).
