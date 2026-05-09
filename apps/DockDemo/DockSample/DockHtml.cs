using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace LiquidGlassForPC.DockDemo;

internal static class DockHtml
{
    public static string Create(IReadOnlyList<DockAppItem> appItems, DockSettings dockSettings)
    {
        string itemsJson = CreateItemsJson(appItems);
        string safeItemsJson = JsonSerializer.Serialize(itemsJson);
        string settingsJson = JsonSerializer.Serialize(new
        {
            iconSize = dockSettings.IconSize,
            iconGap = dockSettings.IconGap
        });
        string safeSettingsJson = JsonSerializer.Serialize(settingsJson);

        return $$"""
<!doctype html>
<html>
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <style>
    :root {
      color-scheme: dark;
      font-family: "SF Pro Text", "Segoe UI", system-ui, sans-serif;
      background: transparent;
      --dock-icon-size: 38px;
      --dock-gap: 14px;
      --dock-glyph-size: 30px;
    }

    html,
    body {
      width: 100%;
      height: 100%;
      margin: 0;
      overflow: hidden;
      background: transparent;
    }

    body {
      color: white;
      user-select: none;
    }

    .surface {
      box-sizing: border-box;
      position: absolute;
      left: 0;
      top: 0;
      width: 100%;
      height: 100%;
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 0 12px;
      background: transparent;
      opacity: 0;
      transform: translate3d(0, 0, 0);
      transition: opacity 100ms ease;
      will-change: opacity;
    }

    .dock {
      height: var(--dock-icon-size);
      display: flex;
      align-items: center;
      justify-content: center;
      gap: var(--dock-gap);
      margin: 0 auto;
    }

    .dock-item {
      appearance: none;
      position: relative;
      flex: 0 0 var(--dock-icon-size);
      width: var(--dock-icon-size);
      height: var(--dock-icon-size);
      border: 0;
      border-radius: 0;
      padding: 0;
      display: grid;
      place-items: center;
      background: transparent;
      color: rgba(255, 255, 255, 0.90);
      box-shadow: none;
      transition: color 120ms ease, transform 120ms ease;
    }

    .dock-item.is-hovered {
      background: transparent;
      color: rgb(255, 255, 255);
      transform: translateY(-1px) scale(1.14);
    }

    .dock-item.is-recording {
      color: rgb(255, 69, 58);
    }

    .dock-item:focus-visible {
      outline: 2px solid rgba(255, 255, 255, 0.82);
      outline-offset: 2px;
    }

    .dock-label {
      position: absolute;
      left: 50%;
      top: -29px;
      transform: translate(-50%, 4px);
      border: 1px solid rgba(255, 255, 255, 0.13);
      border-radius: 6px;
      padding: 4px 7px;
      background: rgb(19, 21, 25);
      color: rgba(255, 255, 255, 0.94);
      box-shadow: 0 8px 18px rgba(0, 0, 0, 0.22);
      font: 600 11px "Segoe UI", system-ui, sans-serif;
      line-height: 1;
      letter-spacing: 0;
      white-space: nowrap;
      opacity: 0;
      pointer-events: none;
      transition: opacity 110ms ease, transform 110ms ease;
    }

    .dock-item.is-hovered .dock-label {
      opacity: 1;
      transform: translate(-50%, 0);
    }

    .app-icon {
      width: var(--dock-glyph-size);
      height: var(--dock-glyph-size);
      object-fit: contain;
      pointer-events: none;
    }

    .fallback-icon {
      width: var(--dock-glyph-size);
      height: var(--dock-glyph-size);
      border-radius: 7px;
      display: grid;
      place-items: center;
      background: rgba(47, 111, 237, 0.88);
      color: white;
      font: 700 14px "Segoe UI", system-ui, sans-serif;
      line-height: 1;
      pointer-events: none;
    }

    .running-dot {
      position: absolute;
      left: 50%;
      bottom: 2px;
      width: 5px;
      height: 5px;
      border-radius: 50%;
      transform: translate3d(-50%, 5px, 0);
      background: rgba(255, 255, 255, 0.82);
      opacity: 0;
      transition: opacity 120ms ease, background-color 140ms ease;
    }

    .dock-item.is-running .running-dot {
      opacity: 1;
    }

    .dock-item.is-topmost-pinned .running-dot {
      background: rgb(48, 209, 88);
      opacity: 1;
    }

    svg {
      width: 24px;
      height: 24px;
      stroke: currentColor;
      stroke-width: 2;
      stroke-linecap: round;
      stroke-linejoin: round;
      fill: none;
      pointer-events: none;
    }

    .context-menu {
      box-sizing: border-box;
      position: absolute;
      z-index: 20;
      width: 92px;
      height: 66px;
      padding: 5px;
      border: 1px solid rgba(255, 255, 255, 0.13);
      border-radius: 6px;
      background: rgb(19, 21, 25);
      box-shadow: 0 8px 18px rgba(0, 0, 0, 0.22);
      opacity: 0;
      transform: translate3d(0, -2px, 0) scale(0.98);
      pointer-events: none;
      transition: opacity 90ms ease, transform 90ms ease;
    }

    .context-menu.is-open {
      opacity: 1;
      transform: translate3d(0, 0, 0) scale(1);
      pointer-events: auto;
    }

    .context-menu button {
      appearance: none;
      width: 100%;
      min-height: 28px;
      border: 0;
      border-radius: 5px;
      padding: 0 10px;
      display: flex;
      align-items: center;
      justify-content: center;
      background: transparent;
      color: rgba(255, 255, 255, 0.94);
      font: 600 11px "Segoe UI", system-ui, sans-serif;
      line-height: 1;
      letter-spacing: 0;
      text-align: center;
    }

    .context-menu button:hover {
      background: rgba(255, 255, 255, 0.10);
    }

    .context-menu button:disabled {
      color: rgba(255, 255, 255, 0.34);
      background: transparent;
    }
  </style>
</head>
<body>
  <main class="surface" id="surface" aria-label="LiquidGlassForPC dock">
    <nav class="dock" id="dock" aria-label="LiquidGlassForPC controls"></nav>
    <div class="context-menu" id="dockContextMenu" role="menu" aria-hidden="true">
      <button type="button" data-context-action="close" role="menuitem">Close</button>
      <button type="button" data-context-action="pin" role="menuitem">Pin</button>
    </div>
  </main>
  <script>
    const surface = document.getElementById("surface");
    const dock = document.getElementById("dock");
    const contextMenu = document.getElementById("dockContextMenu");
    let dockData = JSON.parse({{safeItemsJson}});
    const initialDockSettings = JSON.parse({{safeSettingsJson}});
    let currentDockSettings = initialDockSettings;
    let dockItems = [];
    let hoverDockIndex = -1;
    let recordingActive = false;
    let contextDockIndex = -1;
    let contextPinned = false;

    function escapeHtml(value) {
      return String(value ?? "").replace(/[&<>"']/g, (char) => ({
        "&": "&amp;",
        "<": "&lt;",
        ">": "&gt;",
        "\"": "&quot;",
        "'": "&#39;"
      }[char]));
    }

    function initials(name) {
      const clean = String(name || "?").replace(/[^a-z0-9]+/ig, " ").trim();
      return clean ? clean[0].toUpperCase() : "?";
    }

    function applyDockSettings(settings) {
      currentDockSettings = { ...currentDockSettings, ...(settings || {}) };
      const iconSize = Math.max(28, Math.min(80, Number(currentDockSettings?.iconSize) || 38));
      const iconGap = Math.max(0, Math.min(32, Number(currentDockSettings?.iconGap) || 14));
      document.documentElement.style.setProperty("--dock-icon-size", `${iconSize}px`);
      document.documentElement.style.setProperty("--dock-gap", `${iconGap}px`);
      document.documentElement.style.setProperty("--dock-glyph-size", `${Math.max(18, Math.round(iconSize * 0.68))}px`);
      dock.style.width = `${dockData.length * iconSize + Math.max(0, dockData.length - 1) * iconGap}px`;
    }

    window.applyDockSettings = applyDockSettings;

    function postHostMessage(message) {
      window.chrome?.webview?.postMessage(message);
    }

    function hideContextMenu(notify = true) {
      if (contextDockIndex < 0 && !contextMenu.classList.contains("is-open")) return;
      contextDockIndex = -1;
      contextMenu.classList.remove("is-open");
      contextMenu.setAttribute("aria-hidden", "true");
      if (notify) postHostMessage("context:closed");
    }

    window.hideDockContextMenuFromHost = () => hideContextMenu(false);

    function showContextMenu(payload) {
      const index = Number(payload?.index);
      const item = dockData[index];
      if (!Number.isInteger(index) || !item || index <= 0 || index >= dockData.length - 1) {
        hideContextMenu();
        return;
      }

      contextDockIndex = index;
      contextPinned = !!payload?.isPinned;
      const closeButton = contextMenu.querySelector('[data-context-action="close"]');
      const pinButton = contextMenu.querySelector('[data-context-action="pin"]');
      if (closeButton) closeButton.disabled = !payload?.canClose;
      if (pinButton) {
        pinButton.disabled = !payload?.canPin;
        pinButton.textContent = contextPinned ? "Unpin" : "Pin Top";
      }

      contextMenu.classList.add("is-open");
      contextMenu.setAttribute("aria-hidden", "false");
      contextMenu.style.left = `${Number(payload?.x) || 0}px`;
      contextMenu.style.top = `${Number(payload?.y) || 0}px`;
    }

    window.showDockContextMenuFromHost = showContextMenu;

    function itemKey(item, index) {
      return String(item?.stableKey || item?.action || index);
    }

    function captureDockRects() {
      const rects = new Map();
      dockItems.forEach((item) => {
        const key = item.dataset.dockKey;
        if (key) rects.set(key, item.getBoundingClientRect());
      });
      return rects;
    }

    function findAddedIndex(previousItems, nextItems) {
      if (!Array.isArray(previousItems) || !Array.isArray(nextItems) || nextItems.length !== previousItems.length + 1) {
        return -1;
      }

      const previousKeys = new Set(previousItems.map(itemKey));
      for (let index = 0; index < nextItems.length; index += 1) {
        if (!previousKeys.has(itemKey(nextItems[index], index))) {
          return index;
        }
      }

      return -1;
    }

    function findRemovedIndex(previousItems, nextItems) {
      if (!Array.isArray(previousItems) || !Array.isArray(nextItems) || previousItems.length !== nextItems.length + 1) {
        return -1;
      }

      const nextKeys = new Set(nextItems.map(itemKey));
      for (let index = 0; index < previousItems.length; index += 1) {
        if (!nextKeys.has(itemKey(previousItems[index], index))) {
          return index;
        }
      }

      return -1;
    }

    function renderDockItem(item, index, addingIndex = -1) {
      const label = escapeHtml(item.displayName || item.windowTitle || "App");
      const key = escapeHtml(itemKey(item, index));
      const addingClass = index === addingIndex ? " is-adding" : "";
      const topMostPinnedClass = item.isTopMostPinned ? " is-topmost-pinned" : "";
      let icon = "";
      if (item.iconDataUri) {
        icon = `<img class="app-icon" src="${item.iconDataUri}" alt="">`;
      } else {
        icon = `<span class="fallback-icon">${escapeHtml(initials(item.displayName))}</span>`;
      }

      return `<button class="dock-item ${item.isRunning ? "is-running" : ""}${topMostPinnedClass}${addingClass}" type="button" data-dock-index="${index}" data-dock-key="${key}" data-action="${escapeHtml(item.action)}" title="${label}">
          <span class="dock-label">${label}</span>
          ${icon}
          <span class="running-dot"></span>
        </button>`;
    }

    function wireDockItem(item) {
      item.addEventListener("click", () => {
        const action = item.dataset.action || "";
        if (action) postHostMessage(action);
      });
      item.addEventListener("contextmenu", (event) => {
        event.preventDefault();
        const index = Number(item.dataset.dockIndex);
        const appIndex = index - 1;
        if (appIndex >= 0 && appIndex < dockData.length - 2) {
          postHostMessage(`context:toggle-pin:${appIndex}`);
        }
      });
    }

    function syncDockItemMetadata() {
      dockItems = Array.from(document.querySelectorAll(".dock-item"));
      dockItems.forEach((item, index) => {
        const data = dockData[index];
        if (!data) return;

        item.dataset.dockIndex = String(index);
        item.dataset.dockKey = itemKey(data, index);
        item.dataset.action = data.action || "";
        item.title = data.displayName || data.windowTitle || "App";
        item.classList.toggle("is-running", !!data.isRunning);
        item.classList.toggle("is-topmost-pinned", !!data.isTopMostPinned);
      });
    }

    function renderDock(addingIndex = -1) {
      applyDockSettings(currentDockSettings);
      dock.innerHTML = dockData.map((item, index) => renderDockItem(item, index, addingIndex)).join("");
      syncDockItemMetadata();
      dockItems.forEach(wireDockItem);
    }

    function insertDockItem(addingIndex) {
      if (addingIndex < 0 || addingIndex >= dockData.length) return false;

      applyDockSettings(currentDockSettings);
      const template = document.createElement("template");
      template.innerHTML = renderDockItem(dockData[addingIndex], addingIndex, addingIndex).trim();
      const item = template.content.firstElementChild;
      if (!item) return false;

      const before = dockItems[addingIndex] || null;
      dock.insertBefore(item, before);
      wireDockItem(item);
      syncDockItemMetadata();
      return true;
    }

    function removeDockItem(removingIndex) {
      if (removingIndex < 0 || removingIndex >= dockItems.length) return false;

      const item = dockItems[removingIndex];
      item.remove();
      syncDockItemMetadata();
      return true;
    }

    function animateDockAddition(previousRects, addingIndex) {
      if (addingIndex < 0 || previousRects.size === 0) return false;

      const movers = [];
      const addedItem = dockItems[addingIndex] || null;
      dockItems.forEach((item, index) => {
        if (index === addingIndex) return;

        const previousRect = previousRects.get(item.dataset.dockKey);
        if (!previousRect) return;

        const nextRect = item.getBoundingClientRect();
        const dx = previousRect.left - nextRect.left;
        if (Math.abs(dx) < 0.5) return;

        item.style.transition = "none";
        item.style.transform = `translate3d(${dx}px, 0, 0)`;
        movers.push(item);
      });

      if (addedItem) {
        addedItem.style.transition = "none";
        addedItem.style.opacity = "0";
        addedItem.style.transform = "translate3d(0, 14px, 0) scale(0.92)";
      }

      requestAnimationFrame(() => {
        requestAnimationFrame(() => {
          movers.forEach((item) => {
            item.style.transition = "transform 120ms ease, color 120ms ease";
            item.style.transform = "";
          });

          window.setTimeout(() => {
            if (addedItem) {
              addedItem.style.transition = "opacity 80ms ease, transform 80ms ease, color 120ms ease";
              addedItem.style.opacity = "";
              addedItem.style.transform = "";
              addedItem.classList.remove("is-adding");
            }
          }, 120);

          window.setTimeout(() => {
            movers.forEach((item) => {
              item.style.transition = "";
              item.style.transform = "";
            });

            if (addedItem) {
              addedItem.style.transition = "";
              addedItem.style.opacity = "";
              addedItem.style.transform = "";
            }
          }, 220);
        });
      });

      return true;
    }

    function animateDockRemoval(previousRects, removingIndex, nextItems, previousHoverIndex) {
      if (removingIndex < 0 || previousRects.size === 0 || removingIndex >= dockItems.length) return false;

      const removedItem = dockItems[removingIndex];
      removedItem.style.transition = "opacity 80ms ease, transform 80ms ease";
      removedItem.style.opacity = "0";
      removedItem.style.transform = "translate3d(0, 14px, 0) scale(0.92)";

      window.setTimeout(() => {
        dockData = nextItems;
        applyDockSettings(currentDockSettings);
        if (!removeDockItem(removingIndex)) {
          renderDock();
        }

        const movers = [];
        dockItems.forEach((item) => {
          const previousRect = previousRects.get(item.dataset.dockKey);
          if (!previousRect) return;

          const nextRect = item.getBoundingClientRect();
          const dx = previousRect.left - nextRect.left;
          if (Math.abs(dx) < 0.5) return;

          item.style.transition = "none";
          item.style.transform = `translate3d(${dx}px, 0, 0)`;
          movers.push(item);
        });

        setDockHover(previousHoverIndex >= 0 && previousHoverIndex < dockData.length ? previousHoverIndex : -1);
        setRecordingActive(recordingActive);

        requestAnimationFrame(() => {
          requestAnimationFrame(() => {
            movers.forEach((item) => {
              item.style.transition = "transform 120ms ease, color 120ms ease";
              item.style.transform = "";
            });

            window.setTimeout(() => {
              movers.forEach((item) => {
                item.style.transition = "";
                item.style.transform = "";
              });
            }, 150);
          });
        });
      }, 90);

      return true;
    }

    window.setDockDataFromHost = (items) => {
      if (!Array.isArray(items)) return;
      const previousHoverIndex = hoverDockIndex;
      const previousData = dockData;
      const previousRects = captureDockRects();
      const addingIndex = findAddedIndex(previousData, items);
      const removingIndex = findRemovedIndex(previousData, items);
      if (removingIndex >= 0 && animateDockRemoval(previousRects, removingIndex, items, previousHoverIndex)) {
        hideContextMenu(false);
        return;
      }

      dockData = items;
      hideContextMenu(false);
      if (!insertDockItem(addingIndex)) {
        renderDock(addingIndex);
      }
      const animatingAddition = animateDockAddition(previousRects, addingIndex);
      setDockHover(previousHoverIndex >= 0 && previousHoverIndex < dockData.length ? previousHoverIndex : -1);
      setRecordingActive(recordingActive);
      if (!animatingAddition) {
        dockItems.forEach((item) => item.classList.remove("is-adding"));
      }
    };

    function setOverlayRect(x, y, width, height) {
      surface.style.width = "100%";
      surface.style.height = "100%";
      surface.style.transform = "translate3d(0, 0, 0)";
      surface.style.opacity = "1";
    }

    window.setOverlayRect = setOverlayRect;

    window.chrome?.webview?.addEventListener("message", (event) => {
      const data = String(event.data || "");
      const parts = data.split(":");
      if (parts[0] !== "rect" || parts.length !== 5) return;

      const x = Number.parseInt(parts[1], 10);
      const y = Number.parseInt(parts[2], 10);
      const width = Number.parseInt(parts[3], 10);
      const height = Number.parseInt(parts[4], 10);
      if ([x, y, width, height].every(Number.isFinite)) {
        setOverlayRect(x, y, width, height);
      }
    });

    function setDockHover(index) {
      const nextIndex = Number.isFinite(index) ? index : -1;
      if (nextIndex === hoverDockIndex) return;
      hoverDockIndex = nextIndex;
      dockItems.forEach((item, itemIndex) => {
        item.classList.toggle("is-hovered", itemIndex === hoverDockIndex);
      });
    }

    window.setDockHoverFromHost = setDockHover;

    function setRecordingActive(active) {
      recordingActive = !!active;
      const recordItem = dockItems.find((item) => item.dataset.action === "record");
      if (recordItem) {
        recordItem.classList.toggle("is-recording", recordingActive);
        recordItem.title = recordingActive ? "Stop Recording" : "Record";
        const label = recordItem.querySelector(".dock-label");
        if (label) label.textContent = recordingActive ? "Stop" : "Record";
      }
    }

    window.setRecordingActiveFromHost = setRecordingActive;

    function setDockItemTopMostPinned(index, pinned) {
      const safeIndex = Number(index);
      if (!Number.isInteger(safeIndex) || safeIndex < 0 || safeIndex >= dockData.length) return;

      dockData[safeIndex].isTopMostPinned = !!pinned;
      const item = dockItems[safeIndex];
      if (item) {
        item.classList.toggle("is-topmost-pinned", !!pinned);
      }
    }

    window.setDockItemTopMostPinnedFromHost = setDockItemTopMostPinned;

    contextMenu.addEventListener("click", (event) => {
      const button = event.target.closest("button[data-context-action]");
      if (!button || button.disabled || contextDockIndex <= 0) return;

      const appIndex = contextDockIndex - 1;
      const action = button.dataset.contextAction;
      if (action === "close") {
        postHostMessage(`context:close:${appIndex}`);
      } else if (action === "pin") {
        postHostMessage(`context:${contextPinned ? "unpin" : "pin"}:${appIndex}`);
      }

      hideContextMenu();
    });

    document.addEventListener("pointerdown", (event) => {
      if (!contextMenu.classList.contains("is-open")) return;
      if (contextMenu.contains(event.target)) return;
      hideContextMenu();
    }, true);

    document.addEventListener("contextmenu", (event) => {
      event.preventDefault();
    });

    document.addEventListener("keydown", (event) => {
      if (event.key === "Escape") hideContextMenu();
    });

    window.addEventListener("blur", () => hideContextMenu());

    renderDock();
  </script>
</body>
</html>
""";
    }

    public static string CreateItemsJson(IReadOnlyList<DockAppItem> appItems)
    {
        var dockItems = new List<DockVisualItem>
        {
            DockVisualItem.Control("record", "Record", AssetIconDataUri("DockRecord.png"))
        };

        dockItems.AddRange((appItems ?? Array.Empty<DockAppItem>()).Select((item, index) => new DockVisualItem(
            item.Id,
            "app:" + index.ToString(),
            item.DisplayName,
            item.IconDataUri,
            item.IsRunning,
            item.IsPinned,
            item.IsRunning && DockAppLauncher.IsTopMostPinned(item),
            item.WindowTitle)));

        dockItems.Add(DockVisualItem.Control("settings", "Settings", AssetIconDataUri("DockSettings.png")));
        return JsonSerializer.Serialize(dockItems, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
    }

    public static string CreateControlsJson()
    {
        var dockItems = new List<DockVisualItem>
        {
            DockVisualItem.Control("record", "Record", AssetIconDataUri("DockRecord.png")),
            DockVisualItem.Control("settings", "Settings", AssetIconDataUri("DockSettings.png"))
        };
        return JsonSerializer.Serialize(dockItems, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
    }

    private static string? AssetIconDataUri(string fileName)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
            if (!File.Exists(path))
            {
                return EmbeddedAssetIconDataUri(fileName);
            }

            return "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(path));
        }
        catch
        {
            return EmbeddedAssetIconDataUri(fileName);
        }
    }

    private static string? EmbeddedAssetIconDataUri(string fileName)
    {
        try
        {
            string resourceName = "LiquidGlassForPC.DockDemo.Assets." + fileName;
            using Stream? stream = typeof(DockHtml).Assembly.GetManifestResourceStream(resourceName);
            if (stream == null)
            {
                return null;
            }

            using MemoryStream memory = new();
            stream.CopyTo(memory);
            return "data:image/png;base64," + Convert.ToBase64String(memory.ToArray());
        }
        catch
        {
            return null;
        }
    }

    private sealed record DockVisualItem(
        string StableKey,
        string Action,
        string DisplayName,
        string? IconDataUri,
        bool IsRunning,
        bool IsPinned,
        bool IsTopMostPinned,
        string? WindowTitle)
    {
        public static DockVisualItem Control(string action, string displayName, string? iconDataUri)
            => new(action, action, displayName, iconDataUri, false, false, false, null);
    }
}
