using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SiteWidget;

/// <summary>Цвета виджета: следуют системной светлой/тёмной теме и акцентному цвету Windows.</summary>
public static class Theme
{
    public static bool IsLight { get; private set; }

    /// <summary>Тема самой панели задач (отдельная настройка Windows: SystemUsesLightTheme).</summary>
    public static bool IsTaskbarLight { get; private set; }

    // Цвета статусов (читаются на светлой и на тёмной теме)
    public static readonly Brush Up = Frozen("#4CC26B");
    public static readonly Brush Slow = Frozen("#F2A33A");
    public static readonly Brush Down = Frozen("#F0524F");
    public static readonly Brush Pending = Frozen("#8A8A8A");

    public static Brush For(Status s) => s switch
    {
        Status.Up => Up,
        Status.Slow => Slow,
        Status.Down => Down,
        _ => Pending,
    };

    public static void Apply()
    {
        IsLight = ReadIsLight("AppsUseLightTheme");
        IsTaskbarLight = ReadIsLight("SystemUsesLightTheme");
        var r = Application.Current.Resources;

        if (IsLight)
        {
            // карточки виджета
            r["Fg"] = Frozen("#E6000000");
            r["FgDim"] = Frozen("#99000000");
            r["FgDisabled"] = Frozen("#5C000000");
            r["CardBg"] = Frozen("#B3FFFFFF");
            r["CardStroke"] = Frozen("#14000000");
            r["HoverBg"] = Frozen("#0F000000");
            r["PressBg"] = Frozen("#1A000000");
            r["WindowFallback"] = Frozen("#F3F3F3");

            // окно настроек: все элементы рисуются своими шаблонами (Controls.xaml)
            r["Ctl"] = Frozen("#FFFFFF");
            r["CtlHover"] = Frozen("#F3F3F3");
            r["CtlPress"] = Frozen("#E6E6E6");
            r["CtlStroke"] = Frozen("#C8C8C8");
            r["CtlStrokeStrong"] = Frozen("#6E6E6E");
            r["Input"] = Frozen("#FFFFFF");
            r["Panel"] = Frozen("#FBFBFB");
            r["HeadBg"] = Frozen("#EFEFEF");
            r["GridLine"] = Frozen("#E2E2E2");
            r["Thumb"] = Frozen("#B4B4B4");
            r["ThumbHover"] = Frozen("#666666");
        }
        else
        {
            r["Fg"] = Frozen("#FFFFFFFF");
            r["FgDim"] = Frozen("#CCFFFFFF");
            r["FgDisabled"] = Frozen("#66FFFFFF");
            r["CardBg"] = Frozen("#0DFFFFFF");
            r["CardStroke"] = Frozen("#19FFFFFF");
            r["HoverBg"] = Frozen("#14FFFFFF");
            r["PressBg"] = Frozen("#0AFFFFFF");
            r["WindowFallback"] = Frozen("#202020");

            r["Ctl"] = Frozen("#323232");
            r["CtlHover"] = Frozen("#3E3E3E");
            r["CtlPress"] = Frozen("#2A2A2A");
            r["CtlStroke"] = Frozen("#555555");
            r["CtlStrokeStrong"] = Frozen("#B4B4B4");
            r["Input"] = Frozen("#2B2B2B");
            r["Panel"] = Frozen("#282828");
            r["HeadBg"] = Frozen("#303030");
            r["GridLine"] = Frozen("#4A4A4A");
            r["Thumb"] = Frozen("#5A5A5A");
            r["ThumbHover"] = Frozen("#8E8E8E");
        }

        // Цвета полосы на панели задач зависят от темы самой панели, а не приложений
        if (IsTaskbarLight)
        {
            r["TbFg"] = Frozen("#E6000000");
            r["TbFgDim"] = Frozen("#99000000");
            r["TbHover"] = Frozen("#14000000");
        }
        else
        {
            r["TbFg"] = Frozen("#FFFFFFFF");
            r["TbFgDim"] = Frozen("#B3FFFFFF");
            r["TbHover"] = Frozen("#1AFFFFFF");
        }

        // Акцент Windows: слишком тёмный на тёмной теме и слишком светлый на светлой делает кнопки нечитаемыми
        var accent = ReadAccent();
        double lum = Luminance(accent);
        if (!IsLight && lum < 0.28) accent = Mix(accent, Colors.White, 0.40);
        else if (IsLight && lum > 0.70) accent = Mix(accent, Colors.Black, 0.35);

        // Заливка кнопок и флажков: темнее чистого акцента, чтобы белая галочка и текст имели контраст не ниже ~5:1
        var fill = IsLight ? accent : Mix(accent, Colors.Black, 0.28);
        r["Accent"] = Frozen(fill);
        r["AccentFg"] = Frozen(Luminance(fill) > 0.58 ? Colors.Black : Colors.White);
        r["SelSoft"] = Frozen(Color.FromArgb(IsLight ? (byte)0x44 : (byte)0x5A, fill.R, fill.G, fill.B));
    }

    private static bool ReadIsLight(string valueName)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue(valueName) is int v && v == 1;
        }
        catch { return false; }
    }

    private static Color ReadAccent()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int abgr)
                return Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
        }
        catch { /* значение по умолчанию ниже */ }
        return Color.FromRgb(0x00, 0x78, 0xD4);
    }

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private static SolidColorBrush Frozen(string hex) => Frozen((Color)ColorConverter.ConvertFromString(hex));

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
