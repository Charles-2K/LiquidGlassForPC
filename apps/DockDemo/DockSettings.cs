using System;

namespace LiquidGlassForPC.DockDemo;

internal sealed class DockSettings
{
    private bool enabled = true;
    private int iconSize = 38;
    private int iconGap = 14;

    public event EventHandler? Changed;

    public bool Enabled
    {
        get => enabled;
        set
        {
            if (enabled == value)
            {
                return;
            }

            enabled = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public int IconSize
    {
        get => iconSize;
        set
        {
            int next = Math.Clamp(value, 28, 80);
            if (iconSize == next)
            {
                return;
            }

            iconSize = next;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public int IconGap
    {
        get => iconGap;
        set
        {
            int next = Math.Clamp(value, 0, 32);
            if (iconGap == next)
            {
                return;
            }

            iconGap = next;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
