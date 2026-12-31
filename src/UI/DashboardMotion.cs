using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Плавна зміна одного числа. Усі анімації мають спільний таймер і вимикаються, якщо у Windows вимкнено ефекти анімації.
sealed class DashboardMotion
{
    private static readonly List<DashboardMotion> Active = new List<DashboardMotion>();
    private static readonly Timer Clock = new Timer { Interval = 16 };
    private readonly Control owner;
    private readonly Action changed;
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

    // changed замінює звичайне перемальовування власника: для анімацій, що рухають вікно або зачіпають дочірні елементи.
    public DashboardMotion(Control owner, float initial = 0, Action changed = null)
    {
        this.owner = owner;
        this.changed = changed;
        Value = target = initial;
    }

    public float Value { get; private set; }

    public void MoveTo(float value, int milliseconds, bool animate = true)
    {
        if (value == target && (animate || Value == value)) return;
        Play(Value, value, milliseconds, 0, animate);
    }

    // Програє рух від start до end після затримки: з неї складається послідовність під час відкриття вікна.
    public void Play(float start, float end, int milliseconds, int delayMilliseconds, bool animate = true)
    {
        target = end;
        if (!animate || owner.IsDisposed || !owner.IsHandleCreated || !owner.Visible || !AllowsMotion())
        {
            Value = end;
            Active.Remove(this);
            if (Active.Count == 0) Clock.Stop();
            Notify();
            return;
        }

        Value = from = start;
        startedAt = Stopwatch.GetTimestamp() + delayMilliseconds * Stopwatch.Frequency / 1000;
        duration = Math.Max(1, milliseconds * Stopwatch.Frequency / 1000);
        if (!Active.Contains(this)) Active.Add(this);
        Clock.Start();
        Notify();
    }

    private bool Advance(long now)
    {
        if (owner.IsDisposed || !owner.Visible)
        {
            Value = target;
            return false;
        }
        if (now < startedAt) return true;

        float t = Math.Min(1, (float)(now - startedAt) / duration);
        float rest = 1 - t;
        Value = t >= 1 ? target : from + (target - from) * (1 - rest * rest * rest);
        Notify();
        return t < 1;
    }

    private void Notify()
    {
        if (changed != null) changed();
        else owner.Invalidate();
    }

    internal static bool AllowsMotion()
    {
        int enabled;
        return !SystemInformation.HighContrast && SystemParametersInfoW(0x1042, 0, out enabled, 0) && enabled != 0;
    }

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, out int value, uint flags);
}
