using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class DashboardMotion
{
    private static readonly List<DashboardMotion> Active = new List<DashboardMotion>();
    private static readonly Timer Clock = new Timer { Interval = 16 };
    private readonly Control owner;
    private float from, target;
    private long startedAt, duration;

    static DashboardMotion()
    {
        Clock.Tick += delegate
        {
            long now = Stopwatch.GetTimestamp();
            for (int i = Active.Count - 1; i >= 0; i--)
                if (!Active[i].Advance(now)) Active.RemoveAt(i);
            if (Active.Count == 0) Clock.Stop();
        };
    }

    public DashboardMotion(Control owner, float initial = 0)
    {
        this.owner = owner;
        Value = target = initial;
    }

    public float Value { get; private set; }

    public void MoveTo(float value, int milliseconds, bool animate = true)
    {
        if (value == target && (animate || Value == value)) return;
        target = value;
        if (!animate || owner.IsDisposed || !owner.IsHandleCreated || !owner.Visible || !AllowsMotion())
        {
            Value = value;
            Active.Remove(this);
            if (Active.Count == 0) Clock.Stop();
            owner.Invalidate();
            return;
        }

        from = Value;
        startedAt = Stopwatch.GetTimestamp();
        duration = Math.Max(1, milliseconds * Stopwatch.Frequency / 1000);
        if (!Active.Contains(this)) Active.Add(this);
        Clock.Start();
    }

    private bool Advance(long now)
    {
        if (owner.IsDisposed || !owner.Visible)
        {
            Value = target;
            return false;
        }

        float t = Math.Min(1, (float)(now - startedAt) / duration);
        float rest = 1 - t;
        Value = from + (target - from) * (1 - rest * rest * rest);
        owner.Invalidate();
        return t < 1;
    }

    private static bool AllowsMotion()
    {
        int enabled;
        return !SystemInformation.HighContrast && SystemParametersInfoW(0x1042, 0, out enabled, 0) && enabled != 0;
    }

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, out int value, uint flags);
}
