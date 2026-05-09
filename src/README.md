# src

`src` contains the reusable LiquidGlassForPC library and the native DirectComposition presenter backend.

```text
src/
├─ LiquidGlassForPC/          managed Windows panel library
│  ├─ Core/                   public facade, panel host, input, geometry
│  ├─ Glass/                  material shader and recording compositor
│  ├─ Interop/                Win32, WinRT, and native presenter P/Invoke
│  ├─ Overlay/                overlay extension interfaces
│  └─ Recording/              ffmpeg recording controller
└─ LiquidGlassForPC.Native/   DirectComposition presenter backend
```

## Public API

Reference `src/LiquidGlassForPC/LiquidGlassForPC.csproj` from a Windows app and create the panel on your STA UI thread:

```csharp
using LiquidGlassForPC;

ApplicationConfiguration.Initialize();

LiquidGlassConfig config = new()
{
    PanelWidth = 300,
    PanelHeight = 60,
    PanelRadius = -1,
    BackgroundSource = BackgroundSource.LiveDesktop
};

using LiquidGlassPanel panel = new(config);
panel.InputReceived += (_, e) =>
{
    // Host decides drag, click, right-click, and overlay behavior.
};
panel.Show();
```

`LiquidGlassPanel` exposes the glass panel and input/overlay contracts. Dock UI, settings UI, app discovery, pinning, and recording controls live in the host demo, not in the library.
