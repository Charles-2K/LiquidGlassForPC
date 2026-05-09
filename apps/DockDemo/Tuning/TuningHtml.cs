using LiquidGlassForPC;

namespace LiquidGlassForPC.DockDemo;

// HTML / CSS / JS for the live tuning panel. Replace if you want to
// customise the appearance — the JS contract is the same set of input
// names + the host PostWebMessage protocol.
internal static class TuningHtml
{
    public static string Create()
    {
        return Default;
    }

    public const string Default = """
<!doctype html>
<html>
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <style>
    :root {
      color-scheme: light;
      font-family: "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif;
      --text: rgba(0, 0, 0, 0.90);
      --muted: rgba(0, 0, 0, 0.58);
      --subtle: rgba(0, 0, 0, 0.38);
      --card: rgba(255, 255, 255, 0.78);
      --card-hover: rgba(255, 255, 255, 0.95);
      --stroke: rgba(0, 0, 0, 0.075);
      --accent: rgb(0, 95, 184);
      --control: rgba(255, 255, 255, 0.72);
      --control-hover: rgba(255, 255, 255, 0.96);
    }

    * { box-sizing: border-box; }

    html,
    body {
      width: 100%;
      height: 100%;
      margin: 0;
      overflow: hidden;
      background: transparent;
      color: var(--text);
      user-select: none;
    }

    body {
      padding: 18px;
    }

    .shell {
      width: 100%;
      height: 100%;
      display: grid;
      grid-template-columns: 198px minmax(0, 1fr);
      gap: 22px;
      isolation: isolate;
    }

    .sidebar {
      min-width: 0;
      padding-top: 4px;
      position: relative;
      z-index: 1;
    }

    .title {
      margin: 0 0 18px;
      font-size: 28px;
      font-weight: 600;
      line-height: 1.15;
      letter-spacing: 0;
    }

    .language-toggle {
      height: 34px;
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 3px;
      margin-bottom: 16px;
      padding: 3px;
      border: 1px solid var(--stroke);
      border-radius: 6px;
      background: rgba(255, 255, 255, 0.64);
    }

    .language-toggle button {
      appearance: none;
      border: 0;
      border-radius: 4px;
      background: transparent;
      color: var(--muted);
      font-size: 12px;
      font-weight: 600;
    }

    .language-toggle button:hover {
      background: rgba(255, 255, 255, 0.62);
      color: var(--text);
    }

    .language-toggle button.active {
      background: rgba(0, 95, 184, 0.13);
      color: rgb(0, 73, 140);
    }

    .nav {
      display: grid;
      gap: 4px;
    }

    .nav button {
      appearance: none;
      height: 38px;
      display: flex;
      align-items: center;
      gap: 10px;
      border: 0;
      border-radius: 6px;
      padding: 0 11px;
      background: transparent;
      color: var(--text);
      font: 500 13px "Segoe UI Variable Text", "Segoe UI", sans-serif;
      text-align: left;
    }

    .nav button:hover {
      background: rgba(0, 0, 0, 0.035);
    }

    .nav button.active {
      background: rgba(255, 255, 255, 0.76);
      box-shadow: 0 1px 2px rgba(0, 0, 0, 0.045);
    }

    .nav button.active::before {
      content: "";
      width: 3px;
      height: 16px;
      border-radius: 999px;
      background: var(--accent);
      margin-left: -6px;
    }

    .nav button:not(.active)::before {
      content: "";
      width: 3px;
      height: 16px;
      margin-left: -6px;
    }

    .content {
      min-width: 0;
      min-height: 0;
      display: grid;
      grid-template-rows: auto auto minmax(0, 1fr);
      overflow: hidden;
      padding: 3px 3px 0 0;
      position: relative;
      z-index: 2;
    }

    .page-title {
      margin: 0 0 6px;
      font-size: 24px;
      font-weight: 600;
      letter-spacing: 0;
    }

    .page-subtitle {
      margin: 0 0 18px;
      color: var(--muted);
      font-size: 13px;
      line-height: 1.45;
    }

    .group {
      min-height: 0;
      display: grid;
      gap: 8px;
      align-content: start;
      max-width: 720px;
      overflow: hidden auto;
      padding: 0 3px 24px 0;
    }

    .group::-webkit-scrollbar,
    .material-scroll::-webkit-scrollbar {
      width: 10px;
    }

    .group::-webkit-scrollbar-thumb,
    .material-scroll::-webkit-scrollbar-thumb {
      border: 3px solid transparent;
      border-radius: 999px;
      background: rgba(0, 0, 0, 0.22);
      background-clip: padding-box;
    }

    .group.materials-group {
      max-width: 940px;
      overflow: hidden;
      padding-bottom: 0;
    }

    .materials-layout {
      min-height: 0;
      height: 100%;
      display: grid;
      grid-template-rows: auto minmax(0, 1fr);
      gap: 14px;
    }

    .material-scroll {
      min-height: 0;
      display: grid;
      gap: 8px;
      align-content: start;
      overflow: hidden auto;
      padding-right: 3px;
    }

    .material-tabs {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      gap: 8px;
    }

    .material-tabs button {
      appearance: none;
      min-height: 42px;
      border: 1px solid var(--stroke);
      border-radius: 8px;
      background: var(--control);
      color: var(--text);
      font: 700 12px "Segoe UI Variable Text", "Segoe UI", sans-serif;
    }

    .material-tabs button:hover {
      background: var(--control-hover);
    }

    .material-tabs button.active {
      border-color: rgba(0, 95, 184, 0.42);
      background: rgba(0, 95, 184, 0.13);
      color: rgb(0, 73, 140);
    }

    .group.about-group {
      max-width: 100%;
      justify-items: center;
    }

    .about-panel {
      width: 100%;
      display: grid;
      gap: 12px;
      align-content: start;
    }

    .usage-list {
      width: 100%;
      display: grid;
      gap: 10px;
    }

    .usage-item {
      min-height: 0;
      grid-template-columns: 1fr;
      gap: 6px;
    }

    .usage-title {
      margin: 0;
      font-size: 14px;
      font-weight: 650;
      line-height: 1.15;
      letter-spacing: 0;
    }

    .row {
      min-height: 76px;
      display: grid;
      grid-template-columns: minmax(180px, 1fr) 28px minmax(220px, 300px);
      gap: 14px;
      align-items: center;
      position: relative;
      z-index: 0;
      border: 1px solid var(--stroke);
      border-radius: 8px;
      padding: 14px 16px;
      background: var(--card);
      box-shadow: 0 1px 2px rgba(0, 0, 0, 0.045), inset 0 1px 0 rgba(255, 255, 255, 0.72);
    }

    .row:hover {
      background: var(--card-hover);
    }

    .row:has(.help-wrap:hover),
    .row:has(.help-wrap:focus-within) {
      z-index: 30;
    }

    .row.status-row {
      grid-template-columns: 1fr;
    }

    .field-copy {
      min-width: 0;
    }

    .label {
      font-size: 14px;
      font-weight: 600;
      line-height: 1.25;
    }

    .help-wrap {
      position: relative;
      justify-self: end;
      z-index: 1;
    }

    .help-button {
      appearance: none;
      width: 22px;
      height: 22px;
      display: grid;
      place-items: center;
      border: 0;
      border-radius: 50%;
      padding: 0;
      background: transparent;
      color: var(--muted);
      outline: none;
    }

    .help-button svg {
      width: 18px;
      height: 18px;
      display: block;
      fill: none;
      stroke: currentColor;
      stroke-width: 2;
      stroke-linecap: round;
      stroke-linejoin: round;
    }

    .help-wrap:hover .help-button,
    .help-wrap:focus-within .help-button {
      color: rgb(0, 73, 140);
    }

    .help-button:focus-visible {
      outline: 2px solid rgba(0, 95, 184, 0.35);
      outline-offset: 2px;
    }

    .floating-help-tooltip {
      position: fixed;
      z-index: 2147483647;
      width: 260px;
      max-width: calc(100vw - 24px);
      padding: 10px 12px;
      border: 1px solid var(--stroke);
      border-radius: 8px;
      background: rgba(255, 255, 255, 0.98);
      box-shadow: 0 12px 32px rgba(0, 0, 0, 0.16), inset 0 1px 0 rgba(255, 255, 255, 0.78);
      color: var(--text);
      font-size: 12px;
      line-height: 1.35;
      opacity: 0;
      visibility: hidden;
      pointer-events: none;
      transform: translateY(-4px);
      transition: opacity 120ms ease, transform 120ms ease, visibility 120ms ease;
    }

    .floating-help-tooltip.visible {
      opacity: 1;
      visibility: visible;
      transform: translateY(0);
    }


    .desc {
      margin-top: 3px;
      color: var(--muted);
      font-size: 12px;
      line-height: 1.35;
    }

    .control {
      display: grid;
      grid-template-columns: minmax(110px, 1fr) 78px;
      gap: 12px;
      align-items: center;
    }

    input[type="range"] {
      appearance: none;
      width: 100%;
      height: 22px;
      background: transparent;
    }

    input[type="range"]::-webkit-slider-runnable-track {
      height: 4px;
      border-radius: 999px;
      background: linear-gradient(90deg, var(--accent), rgba(0, 0, 0, 0.16));
    }

    input[type="range"]::-webkit-slider-thumb {
      appearance: none;
      width: 18px;
      height: 18px;
      margin-top: -7px;
      border: 3px solid rgb(250, 250, 250);
      border-radius: 50%;
      background: var(--accent);
      box-shadow: 0 1px 5px rgba(0, 0, 0, 0.20);
    }

    input[type="number"] {
      height: 32px;
      width: 78px;
      border: 1px solid var(--stroke);
      border-radius: 6px;
      padding: 0 8px;
      outline: none;
      background: var(--control);
      color: var(--text);
      font: 500 13px "Segoe UI Variable Text", "Segoe UI", sans-serif;
    }

    input[type="number"]:hover {
      background: var(--control-hover);
    }

    input[type="number"]:focus {
      border-color: var(--accent);
      box-shadow: 0 0 0 1px rgba(0, 95, 184, 0.35);
    }

    .segmented {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 6px;
    }

    .segmented button {
      appearance: none;
      min-height: 34px;
      border: 1px solid var(--stroke);
      border-radius: 6px;
      background: var(--control);
      color: var(--text);
      font: 600 12px "Segoe UI Variable Text", "Segoe UI", sans-serif;
    }

    .segmented button.active {
      border-color: rgba(0, 95, 184, 0.42);
      background: rgba(0, 95, 184, 0.13);
      color: rgb(0, 73, 140);
    }

    @media (max-width: 680px) {
      body { padding: 12px; }
      .shell { grid-template-columns: 1fr; gap: 12px; }
      .nav { grid-template-columns: repeat(5, minmax(0, 1fr)); }
      .nav button { justify-content: center; padding: 0 6px; }
      .nav button::before { display: none; }
      .row { grid-template-columns: 1fr 28px; }
      .row .control,
      .row .segmented { grid-column: 1 / -1; }
      .materials-layout { grid-template-columns: 1fr; }
      .material-tabs { grid-template-columns: repeat(4, minmax(0, 1fr)); }
    }
  </style>
</head>
<body>
  <main class="shell">
    <aside class="sidebar">
      <h1 class="title">Settings</h1>
      <div class="language-toggle" aria-label="Language">
        <button type="button" class="active" data-lang="en">EN</button>
        <button type="button" data-lang="zh">中</button>
      </div>
      <nav class="nav" id="nav"></nav>
    </aside>
    <section class="content">
      <h2 class="page-title" id="pageTitle">Display</h2>
      <p class="page-subtitle" id="pageSubtitle"></p>
      <div class="group" id="group"></div>
    </section>
  </main>
  <script>
    const title = document.querySelector(".title");
    const materialOrder = ["lens", "blur", "surface", "acrylic"];
    let language = "en";

    const i18n = {
      en: {
        appTitle: "Settings",
        helpLabel: "More information",
        pages: {
          about: ["About", "Basic gestures and dock behavior."],
          display: ["Display", "Background sampling and performance controls."],
          geometry: ["Geometry", "Card size, corner radius, and local background sampling padding."],
          dock: ["Dock", "Icon sizing and spacing for the demo dock."],
          materials: ["Materials", "Lens, blur, surface, and acrylic stage tuning."]
        },
        materials: {
          lens: ["Lens", "Low blur liquid lens settings."],
          blur: ["Blur", "Soft blur stage settings."],
          surface: ["Surface", "Surface material stage settings."],
          acrylic: ["Acrylic", "Acrylic material stage settings."]
        },
        fields: {
          blur: ["Blur", "Blur radius for this stage."],
          saturation: ["Saturation", "Color intensity multiplier."],
          exposure: ["Exposure", "Brightness offset."],
          tintAlpha: ["Tint alpha", "Overlay opacity from 0 to 255."],
          contrast: ["Contrast", "Contrast multiplier."],
          refractionHeight: ["Refraction height", "Height of the refractive edge band."],
          refractionAmount: ["Refraction amount", "Edge displacement amount."],
          depth: ["Depth", "Depth shading strength."],
          blurBackend: ["Blur backend", "Fixed blur algorithm used by every stage. ThreeBox is the default 3-pass box approximation."],
          backgroundSource: ["Base background", "Live desktop tracks windows behind the panel. Desktop wallpaper uses the current wallpaper only."],
          stillIntervalMs: ["Still render interval (ms)", "Min ms between blur renders while panel is still. 16 = 60fps, 33 = 30fps, 50 = 20fps."],
          captureMinIntervalMs: ["Capture min interval (ms)", "OS-level WGC throttle. 0 = unlimited (default). Win11 24H2+ only; ignored elsewhere."],
          width: ["Width", "Card width in pixels."],
          height: ["Height", "Card height in pixels."],
          radius: ["Corner radius", "-1 keeps radius at half the height."],
          padX: ["Source pad X", "Extra sampled pixels to the left and right."],
          padY: ["Source pad Y", "Extra sampled pixels above and below."],
          enabled: ["Dock", "Turn off the app dock; Record and Settings stay available on the glass."],
          iconSize: ["Icon size", "Dock icon hit box size in pixels."],
          iconGap: ["Icon gap", "Default spacing between dock icons."]
        },
        options: {
          LiveDesktop: "Live desktop",
          DesktopWallpaper: "Desktop wallpaper",
          true: "On",
          false: "Off"
        },
        status: {
          effectiveBackground: "Effective background",
          captureMinStatus: "Capture min interval status",
          apiUnavailable: "API unavailable on this OS; slider is a no-op.",
          apiError: "API present but assignment threw. Check log.txt.",
          osReadback: (readback, value) => `OS readback: ${readback} ms (you set ${value} ms). If readback < your value, the OS is clamping it.`,
          currentSource: (source) => `Current source: ${source}.`
        },
        aboutItems: [
          ["Double click", "Double-click the glass to cycle the active material stage."],
          ["Long press", "Hold Ctrl and press/drag the glass to select it, then move or resize it."],
          ["Right click", "Right-click a dock icon to pin or unpin it on the main row."],
          ["Non-dock mode", "Turn Dock off to use the panel as plain glass. App dock actions and app listening are disabled; Record and Settings remain centered on the glass."]
        ]
      },
      zh: {
        appTitle: "设置",
        helpLabel: "更多信息",
        pages: {
          about: ["关于", "基础手势和 Dock 行为。"],
          display: ["显示", "背景采样和性能控制。"],
          geometry: ["几何", "卡片尺寸、圆角和本地背景采样留边。"],
          dock: ["Dock", "演示 Dock 的图标尺寸和间距。"],
          materials: ["材质", "Lens、Blur、Surface、Acrylic 的阶段调参。"]
        },
        materials: {
          lens: ["Lens", "低模糊液态镜片设置。"],
          blur: ["Blur", "柔和模糊阶段设置。"],
          surface: ["Surface", "Surface 材质阶段设置。"],
          acrylic: ["Acrylic", "Acrylic 材质阶段设置。"]
        },
        fields: {
          blur: ["模糊", "当前阶段的模糊半径。"],
          saturation: ["饱和度", "颜色强度倍率。"],
          exposure: ["曝光", "亮度偏移。"],
          tintAlpha: ["染色透明度", "覆盖色透明度，范围 0 到 255。"],
          contrast: ["对比度", "对比度倍率。"],
          refractionHeight: ["折射高度", "折射边缘带的高度。"],
          refractionAmount: ["折射强度", "边缘位移量。"],
          depth: ["深度", "深度阴影强度。"],
          blurBackend: ["模糊后端", "所有阶段固定使用的模糊算法。ThreeBox 是默认的三次盒式近似。"],
          backgroundSource: ["基础背景", "Live desktop 会跟踪面板后方窗口。Desktop wallpaper 只使用当前壁纸。"],
          stillIntervalMs: ["静止渲染间隔 (ms)", "面板静止时两次模糊渲染之间的最小毫秒数。16 = 60fps，33 = 30fps，50 = 20fps。"],
          captureMinIntervalMs: ["采集最小间隔 (ms)", "系统级 WGC 节流。0 = 不限制（默认）。仅 Win11 24H2+ 有效，其他系统会忽略。"],
          width: ["宽度", "卡片宽度，单位像素。"],
          height: ["高度", "卡片高度，单位像素。"],
          radius: ["圆角", "-1 表示圆角保持为高度的一半。"],
          padX: ["采样横向留边", "左右额外采样的像素数。"],
          padY: ["采样纵向留边", "上下额外采样的像素数。"],
          enabled: ["Dock", "关闭应用 Dock；Record 和设置仍保留在玻璃上。"],
          iconSize: ["图标尺寸", "Dock 图标点击区域尺寸，单位像素。"],
          iconGap: ["图标间距", "Dock 图标之间的默认间距。"]
        },
        options: {
          LiveDesktop: "实时桌面",
          DesktopWallpaper: "桌面壁纸",
          true: "开",
          false: "关"
        },
        status: {
          effectiveBackground: "实际背景",
          captureMinStatus: "采集最小间隔状态",
          apiUnavailable: "当前系统没有这个 API；滑块不会生效。",
          apiError: "API 存在，但赋值时抛错。查看 log.txt。",
          osReadback: (readback, value) => `系统读回：${readback} ms（你设置了 ${value} ms）。如果读回值小于设置值，说明系统做了钳制。`,
          currentSource: (source) => `当前来源：${source}。`
        },
        aboutItems: [
          ["双击", "双击玻璃可切换当前材质阶段。"],
          ["长按", "按住 Ctrl 后按住/拖动玻璃可选中它，然后移动或缩放。"],
          ["右键", "右键 Dock 图标可将它 pin 到主行，或取消 pin。"],
          ["非 Dock 模式", "关闭 Dock 后，面板就是一块纯玻璃。应用 Dock 动作和 app 监听会关闭；Record 和设置会保留在玻璃中央。"]
        ]
      }
    };

    function text() {
      return i18n[language] || i18n.en;
    }

    function pageText(key) {
      return text().pages[key] || i18n.en.pages[key] || [key, ""];
    }

    function materialText(key) {
      return text().materials[key] || i18n.en.materials[key] || [key, ""];
    }

    function fieldText(key, fallbackLabel, fallbackDesc) {
      return text().fields[key] || i18n.en.fields[key] || [fallbackLabel, fallbackDesc];
    }

    function optionText(value, fallback) {
      return text().options[value] || i18n.en.options[value] || fallback;
    }

    function stageFields() {
      return [
        ["blur", "Blur", "Blur radius for this stage.", 0, 100, 1, 1],
        ["saturation", "Saturation", "Color intensity multiplier.", 0, 4, 0.05, 2],
        ["exposure", "Exposure", "Brightness offset.", -2, 2, 0.01, 2],
        ["tintAlpha", "Tint alpha", "Overlay opacity from 0 to 255.", 0, 255, 1, 0],
        ["contrast", "Contrast", "Contrast multiplier.", 0, 4, 0.05, 2],
        ["refractionHeight", "Refraction height", "Height of the refractive edge band.", 0, 200, 1, 1],
        ["refractionAmount", "Refraction amount", "Edge displacement amount.", -200, 200, 1, 1],
        ["depth", "Depth", "Depth shading strength.", -4, 4, 0.05, 2]
      ];
    }

    function acrylicFields() {
      return [
        ...stageFields(),
        ["blurBackend", "Blur backend", "Fixed blur algorithm used by every stage. ThreeBox is the default 3-pass box approximation.", [["ThreeBox", "ThreeBox"], ["Gaussian", "Gaussian"], ["Dual", "Dual"], ["Box", "Box"]]]
      ];
    }

    const materialPages = {
      lens: { fields: stageFields() },
      blur: { fields: stageFields() },
      surface: { fields: stageFields() },
      acrylic: { fields: acrylicFields() }
    };

    const pages = {
      about: {
        fields: []
      },
      display: {
        fields: [
          ["backgroundSource", "Base background", "Live desktop tracks windows behind the panel. Desktop wallpaper uses the current wallpaper only.", [["LiveDesktop", "Live desktop"], ["DesktopWallpaper", "Desktop wallpaper"]]]
        ],
        performanceFields: [
          ["stillIntervalMs", "Still render interval (ms)", "Min ms between blur renders while panel is still. 16 = 60fps, 33 = 30fps, 50 = 20fps.", 0, 200, 1, 0],
          ["captureMinIntervalMs", "Capture min interval (ms)", "OS-level WGC throttle. 0 = unlimited (default). Win11 24H2+ only; ignored elsewhere.", 0, 200, 1, 0]
        ]
      },
      geometry: {
        fields: [
          ["width", "Width", "Card width in pixels.", 120, 4000, 1, 0],
          ["height", "Height", "Card height in pixels.", 32, 2000, 1, 0],
          ["radius", "Corner radius", "-1 keeps radius at half the height.", -1, 1000, 1, 0],
          ["padX", "Source pad X", "Extra sampled pixels to the left and right.", 0, 2000, 1, 0],
          ["padY", "Source pad Y", "Extra sampled pixels above and below.", 0, 2000, 1, 0]
        ]
      },
      dock: {
        fields: [
          ["enabled", "Dock", "Turn off the dock overlay and all dock actions.", [["true", "On"], ["false", "Off"]]],
          ["iconSize", "Icon size", "Dock icon hit box size in pixels.", 28, 80, 1, 0],
          ["iconGap", "Icon gap", "Default spacing between dock icons.", 0, 32, 1, 0]
        ]
      },
      materials: {
        fields: []
      }
    };

    const defaults = {
      display: { backgroundSource: "LiveDesktop", effectiveBackgroundSource: "LiveDesktop" },
      geometry: { width: 300, height: 60, radius: -1, padX: 4, padY: 4 },
      performance: { stillIntervalMs: 16, captureMinIntervalMs: 0 },
      dock: { enabled: "true", iconSize: 38, iconGap: 14 },
      currentStage: "Lens",
      stages: {
        lens: {}, blur: {}, surface: {}, acrylic: { blurBackend: "ThreeBox" }
      }
    };

    const nav = document.getElementById("nav");
    const group = document.getElementById("group");
    const pageTitle = document.getElementById("pageTitle");
    const pageSubtitle = document.getElementById("pageSubtitle");
    let state = structuredClone(defaults);
    let activePage = "display";
    let activeMaterialPage = "lens";
    let suppress = false;
    const floatingHelp = document.createElement("div");
    floatingHelp.className = "floating-help-tooltip";
    document.body.append(floatingHelp);

    function showHelpTooltip(target) {
      const text = target.dataset.tooltip || "";
      if (!text) return;

      const margin = 12;
      const width = Math.min(260, Math.max(180, window.innerWidth - margin * 2));
      floatingHelp.textContent = text;
      floatingHelp.style.width = `${width}px`;

      const rect = target.getBoundingClientRect();
      const tooltipRect = floatingHelp.getBoundingClientRect();
      let left = rect.right - width;
      left = Math.max(margin, Math.min(left, window.innerWidth - width - margin));

      let top = rect.bottom + 8;
      if (top + tooltipRect.height > window.innerHeight - margin) {
        top = Math.max(margin, rect.top - tooltipRect.height - 8);
      }

      floatingHelp.style.left = `${left}px`;
      floatingHelp.style.top = `${top}px`;
      floatingHelp.classList.add("visible");
    }

    function hideHelpTooltip() {
      floatingHelp.classList.remove("visible");
    }

    document.addEventListener("scroll", hideHelpTooltip, true);
    window.addEventListener("resize", hideHelpTooltip);

    document.querySelectorAll(".language-toggle button").forEach((button) => {
      button.addEventListener("click", () => {
        language = button.dataset.lang || "en";
        document.querySelectorAll(".language-toggle button").forEach((item) => {
          item.classList.toggle("active", item.dataset.lang === language);
        });
        renderNav();
        renderPage(activePage);
      });
    });

    function renderNav() {
      title.textContent = text().appTitle;
      nav.replaceChildren();
      for (const key of Object.keys(pages)) {
        const button = document.createElement("button");
        button.type = "button";
        button.textContent = pageText(key)[0];
        button.dataset.page = key;
        button.classList.toggle("active", key === activePage);
        button.addEventListener("click", () => renderPage(key));
        nav.appendChild(button);
      }
    }

    function valuesFor(page) {
      if (page === "display") return (state.display ||= structuredClone(defaults.display));
      if (page === "geometry") return state.geometry;
      if (page === "performance") return (state.performance ||= structuredClone(defaults.performance));
      if (page === "dock") return (state.dock ||= structuredClone(defaults.dock));
      if (materialPages[page]) return (state.stages[page] ||= {});
      return (state.stages[page] ||= {});
    }

    function normalize(value, decimals) {
      const number = Number(value);
      if (!Number.isFinite(number)) return decimals > 0 ? "0.00" : "0";
      return decimals > 0 ? number.toFixed(decimals) : String(Math.round(number));
    }

    function materialKeyFromStage(stage) {
      const key = String(stage || "").toLowerCase();
      return materialPages[key] ? key : "lens";
    }

    function selectMaterialStage(key) {
      activeMaterialPage = key;
      state.currentStage = key;
      window.chrome?.webview?.postMessage(JSON.stringify({ type: "stage-select", stage: key, values: {} }));
    }

    function renderPage(pageKey) {
      activePage = pageKey;
      const page = pages[pageKey];
      const [heading, subtitle] = pageText(pageKey);
      pageTitle.textContent = heading;
      pageSubtitle.textContent = subtitle || "";
      pageSubtitle.style.display = subtitle ? "" : "none";
      group.className = "group";
      if (pageKey === "materials") group.classList.add("materials-group");
      if (pageKey === "about") group.classList.add("about-group");
      group.replaceChildren();

      document.querySelectorAll(".nav button").forEach((button) => {
        button.classList.toggle("active", button.dataset.page === pageKey);
      });

      if (pageKey === "display") {
        renderDisplayPage();
        return;
      }

      if (pageKey === "materials") {
        renderMaterialsPage();
        return;
      }

      if (pageKey === "about") {
        renderAboutPage();
        return;
      }

      renderFields(group, page.fields, valuesFor(pageKey), pageKey);
    }

    function renderDisplayPage() {
      const page = pages.display;
      renderFields(group, page.fields, valuesFor("display"), "display");
      addStatusRow(group, text().status.effectiveBackground, displayStatusText(state.display || {}), "display");
      renderFields(group, page.performanceFields, valuesFor("performance"), "performance");
      addStatusRow(group, text().status.captureMinStatus, performanceStatusText(state.performance || {}), "performance");
    }

    function renderMaterialsPage() {
      const layout = document.createElement("div");
      layout.className = "materials-layout";

      const scroll = document.createElement("div");
      scroll.className = "material-scroll";
      const activeMaterial = materialPages[activeMaterialPage];
      renderFields(scroll, activeMaterial.fields, valuesFor(activeMaterialPage), activeMaterialPage);

      const tabs = document.createElement("div");
      tabs.className = "material-tabs";
      for (const key of materialOrder) {
        const button = document.createElement("button");
        button.type = "button";
        button.textContent = materialText(key)[0];
        button.dataset.material = key;
        button.classList.toggle("active", key === activeMaterialPage);
        button.addEventListener("click", () => {
          selectMaterialStage(key);
          renderPage("materials");
        });
        tabs.append(button);
      }

      layout.append(tabs, scroll);
      group.append(layout);
    }

    function renderAboutPage() {
      const about = document.createElement("div");
      about.className = "about-panel";

      const list = document.createElement("div");
      list.className = "usage-list";
      for (const [itemTitle, itemText] of text().aboutItems) {
        const item = document.createElement("article");
        item.className = "row status-row usage-item";
        const heading = document.createElement("h3");
        heading.className = "usage-title";
        heading.textContent = itemTitle;
        const body = document.createElement("div");
        body.className = "desc";
        body.textContent = itemText;
        item.append(heading, body);
        list.append(item);
      }

      about.append(list);
      group.append(about);
    }

    function createFieldCopy(label, desc) {
      const copy = document.createElement("div");
      copy.className = "field-copy";
      const title = document.createElement("div");
      title.className = "label";
      title.textContent = label;
      copy.append(title);

      const help = document.createElement("div");
      help.className = "help-wrap";
      const mark = document.createElement("button");
      mark.className = "help-button";
      mark.type = "button";
      mark.setAttribute("aria-label", text().helpLabel);
      mark.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="10"></circle><path d="M9.09 9a3 3 0 0 1 5.83 1c0 2-3 3-3 3"></path><path d="M12 17h.01"></path></svg>';
      mark.dataset.tooltip = desc;
      mark.addEventListener("mouseenter", () => showHelpTooltip(mark));
      mark.addEventListener("mouseleave", hideHelpTooltip);
      mark.addEventListener("focus", () => showHelpTooltip(mark));
      mark.addEventListener("blur", hideHelpTooltip);
      help.append(mark);

      return { copy, help };
    }

    function renderFields(container, fields, values, pageKey) {
      for (const field of fields) {
        if (Array.isArray(field[3])) {
          const [key, label, desc, options] = field;
          const [displayLabel, displayDesc] = fieldText(key, label, desc);
          const row = document.createElement("article");
          row.className = "row";

          const { copy, help } = createFieldCopy(displayLabel, displayDesc);

          const control = document.createElement("div");
          control.className = "segmented";
          for (const [value, text] of options) {
            const button = document.createElement("button");
            button.type = "button";
            button.textContent = optionText(value, text);
            button.dataset.key = key;
            button.dataset.value = value;
            button.classList.toggle("active", values[key] === value);
            button.addEventListener("click", () => {
              valuesFor(pageKey)[key] = value;
              commit(pageKey);
              renderPage(activePage);
            });
            control.append(button);
          }

          row.append(copy, help, control);
          container.append(row);
          continue;
        }

        const [key, label, desc, min, max, step, decimals] = field;
        const [displayLabel, displayDesc] = fieldText(key, label, desc);
        const value = values[key] ?? min;

        const row = document.createElement("article");
        row.className = "row";

        const { copy, help } = createFieldCopy(displayLabel, displayDesc);

        const control = document.createElement("div");
        control.className = "control";
        const range = document.createElement("input");
        range.type = "range";
        range.dataset.key = key;
        range.min = min;
        range.max = max;
        range.step = step;
        range.value = value;
        const number = document.createElement("input");
        number.type = "number";
        number.dataset.key = key;
        number.min = min;
        number.max = max;
        number.step = step;
        number.value = normalize(value, decimals);

        const apply = (next, source) => {
          const numeric = Math.min(max, Math.max(min, Number(next)));
          const liveValues = valuesFor(pageKey);
          liveValues[key] = decimals > 0 ? numeric : Math.round(numeric);
          if (source !== range) {
            range.value = liveValues[key];
          }

          if (source !== number) {
            number.value = normalize(liveValues[key], decimals);
          }

          commit(pageKey);
        };

        range.addEventListener("input", () => apply(range.value, range));
        number.addEventListener("change", () => apply(number.value, number));
        number.addEventListener("keydown", (event) => {
          if (event.key === "Enter") apply(number.value, number);
        });

        control.append(range, number);
        row.append(copy, help, control);
        container.append(row);
      }
    }

    function addStatusRow(container, titleText, descriptionText, statusKey) {
      const status = document.createElement("article");
      status.className = "row status-row";
      const copy = document.createElement("div");
      const title = document.createElement("div");
      title.className = "label";
      title.textContent = titleText;
      const description = document.createElement("div");
      description.className = "desc";
      description.dataset.status = statusKey;
      description.textContent = descriptionText;
      copy.append(title, description);
      status.append(copy);
      container.append(status);
    }

    function commit(pageKey) {
      if (suppress) return;
      const values = valuesFor(pageKey);
      let message;
      if (pageKey === "display") {
        message = { type: "display", values };
      } else if (pageKey === "geometry") {
        message = { type: "geometry", values };
      } else if (pageKey === "performance") {
        message = { type: "performance", values };
      } else if (pageKey === "dock") {
        message = { type: "dock", values };
      } else if (materialPages[pageKey]) {
        message = { type: "stage", stage: pageKey, values };
      } else {
        return;
      }
      window.chrome?.webview?.postMessage(JSON.stringify(message));
    }

    function performanceStatusText(perf) {
      if (!perf.captureMinSupported) {
        return text().status.apiUnavailable;
      }

      if (perf.captureMinReadbackMs === -2) {
        return text().status.apiError;
      }

      return text().status.osReadback(perf.captureMinReadbackMs, perf.captureMinIntervalMs);
    }

    function displayStatusText(display) {
      const source = optionText(display.effectiveBackgroundSource || display.backgroundSource, display.effectiveBackgroundSource || display.backgroundSource);
      return text().status.currentSource(source);
    }

    function syncRenderedPage(pageKey) {
      const page = pages[pageKey];
      if (!page) return;

      if (pageKey === "display") {
        syncFields(pages.display.fields, valuesFor("display"), group);
        syncFields(pages.display.performanceFields, valuesFor("performance"), group);

        const status = group.querySelector('[data-status="display"]');
        if (status) status.textContent = displayStatusText(state.display || {});
        const perfStatus = group.querySelector('[data-status="performance"]');
        if (perfStatus) perfStatus.textContent = performanceStatusText(state.performance || {});
        return;
      }

      if (pageKey === "materials") {
        document.querySelectorAll(".material-tabs button").forEach((button) => {
          button.classList.toggle("active", button.dataset.material === activeMaterialPage);
        });
        syncFields(materialPages[activeMaterialPage].fields, valuesFor(activeMaterialPage), group);
        return;
      }

      if (pageKey === "about") {
        return;
      }

      syncFields(page.fields, valuesFor(pageKey), group);
    }

    function syncFields(fields, values, root) {
      for (const field of fields) {
        if (Array.isArray(field[3])) {
          const [key] = field;
          root.querySelectorAll(`button[data-key="${key}"]`).forEach((button) => {
            button.classList.toggle("active", values[key] === button.dataset.value);
          });
          continue;
        }

        const [key, , , min, , , decimals] = field;
        const value = values[key] ?? min;
        const range = root.querySelector(`input[type="range"][data-key="${key}"]`);
        const number = root.querySelector(`input[type="number"][data-key="${key}"]`);

        if (range && document.activeElement !== range) {
          range.value = value;
        }

        if (number && document.activeElement !== number) {
          number.value = normalize(value, decimals);
        }
      }
    }

    window.applyHostState = (next) => {
      suppress = true;
      state = next || structuredClone(defaults);
      activeMaterialPage = materialKeyFromStage(state.currentStage);
      syncRenderedPage(activePage);
      suppress = false;
    };

    renderNav();
    renderPage(activePage);
  </script>
</body>
</html>
""";
}
