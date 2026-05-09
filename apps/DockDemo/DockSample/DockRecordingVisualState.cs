using System.Drawing;

namespace LiquidGlassForPC.DockDemo;

internal readonly record struct DockRecordingVisualState(
    Rectangle WindowBounds,
    int HoverDockIndex,
    int PreviousHoverDockIndex,
    double HoverTransition,
    bool RecordingActive,
    Rectangle ContextMenuBounds,
    bool ContextMenuCanClose,
    bool ContextMenuCanPin,
    bool ContextMenuPinned);
