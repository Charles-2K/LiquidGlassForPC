using System;
using System.Drawing;
using System.Windows.Forms;

namespace LiquidGlassForPC;

public enum GlassInputKind
{
    PointerDown = 0,
    PointerMove = 1,
    PointerUp = 2,
    PointerWheel = 3,
    KeyDown = 4
}

public sealed class GlassInputEventArgs : EventArgs
{
    internal GlassInputEventArgs(
        GlassInputKind kind,
        Point localPosition,
        Point screenPosition,
        MouseButtons button,
        int clicks,
        int delta,
        Keys keyCode,
        Keys modifiers,
        bool isPanelHit,
        bool isResizeHit)
    {
        Kind = kind;
        LocalPosition = localPosition;
        ScreenPosition = screenPosition;
        Button = button;
        Clicks = clicks;
        Delta = delta;
        KeyCode = keyCode;
        Modifiers = modifiers;
        IsPanelHit = isPanelHit;
        IsResizeHit = isResizeHit;
    }

    public GlassInputKind Kind { get; }
    public Point LocalPosition { get; }
    public Point ScreenPosition { get; }
    public MouseButtons Button { get; }
    public int Clicks { get; }
    public int Delta { get; }
    public Keys KeyCode { get; }
    public Keys Modifiers { get; }
    public bool IsPanelHit { get; }
    public bool IsResizeHit { get; }
    public bool Handled { get; set; }
}
