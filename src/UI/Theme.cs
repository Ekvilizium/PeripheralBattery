using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

sealed class Palette
{
    public Color Background, Surface, Border, Text, Muted, Accent, Warning, Selection, Charging;

    internal Color[] Colors()
    {
        return new[] { Background, Surface, Border, Text, Muted, Accent, Warning, Selection, Charging };
    }
}

// Кольори вікон повторюють тему застосунків Windows. Панель завдань має власну тему, її читає TaskbarWidget.
static class Theme
{
    internal static readonly Palette Dark = new Palette
    {
        Background = Color.FromArgb(20, 17, 27), Surface = Color.FromArgb(29, 24, 40), Border = Color.FromArgb(59, 47, 77),
        Text = Color.FromArgb(246, 241, 251), Muted = Color.FromArgb(185, 173, 202), Accent = Color.FromArgb(185, 155, 255),
        Warning = Color.FromArgb(255, 133, 149), Selection = Color.FromArgb(50, 37, 72), Charging = Color.FromArgb(92, 214, 160)
    };

    internal static readonly Palette Light = new Palette
    {
        Background = Color.FromArgb(246, 244, 250), Surface = Color.FromArgb(255, 255, 255), Border = Color.FromArgb(219, 212, 230),
        Text = Color.FromArgb(28, 23, 38), Muted = Color.FromArgb(98, 88, 115), Accent = Color.FromArgb(104, 70, 190),
        Warning = Color.FromArgb(190, 38, 66), Selection = Color.FromArgb(234, 226, 249), Charging = Color.FromArgb(14, 122, 82)
    };

    private const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static Palette current;
    private static Palette forced = FromEnvironment();

    public static Palette Current { get { return current ?? (current = forced ?? Detect()); } }

    // PERIPHERALBATTERY_THEME=dark|light закріплює тему: зручно для знімків екрана й перевірки обох палітр.
    private static Palette FromEnvironment()
    {
        var value = Environment.GetEnvironmentVariable("PERIPHERALBATTERY_THEME");
        if (string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase)) return Dark;
        return string.Equals(value, "light", StringComparison.OrdinalIgnoreCase) ? Light : null;
    }

    private static Palette Detect()
    {
        try
        {
            // Без цього значення (Windows 10 до версії 1809) застосунки світлі.
            return Equals(Registry.GetValue(Personalize, "AppsUseLightTheme", 1), 0) ? Dark : Light;
        }
        catch (System.Security.SecurityException) { return Light; }
        catch (System.IO.IOException) { return Light; }
        catch (UnauthorizedAccessException) { return Light; }
    }

    // Цифри заряду набрано екранним накресленням Segoe UI Variable; у Windows 10 його немає, тоді лишається Segoe UI.
    public static Font DisplayFont(float size)
    {
        var display = new Font("Segoe UI Variable Display Semibold", size);
        if (display.Name.StartsWith("Segoe UI Variable", StringComparison.OrdinalIgnoreCase)) return display;
        display.Dispose();
        return new Font("Segoe UI", size, FontStyle.Bold);
    }

    // Повертає попередню палітру, якщо тема змінилася, інакше null.
    public static Palette Refresh()
    {
        var previous = Current;
        var next = forced ?? Detect();
        if (next == previous) return null;
        current = next;
        return previous;
    }

    public static Palette Toggle()
    {
        var previous = Current;
        forced = current = previous == Dark ? Light : Dark;
        return previous;
    }

    // Елементи зберігають BackColor і ForeColor, тож після зміни теми кожен колір старої палітри міняємо на відповідний новий.
    public static void Remap(Control root, Palette from, Palette to)
    {
        var before = from.Colors();
        var after = to.Colors();
        Remap(root, before, after);
        root.Invalidate(true);
    }

    private static void Remap(Control control, Color[] before, Color[] after)
    {
        int back = Array.IndexOf(before, control.BackColor);
        int fore = Array.IndexOf(before, control.ForeColor);
        if (back >= 0) control.BackColor = after[back];
        if (fore >= 0) control.ForeColor = after[fore];
        foreach (Control child in control.Controls) Remap(child, before, after);
    }
}
