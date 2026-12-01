using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SiteWidget;

public enum StripAnchor
{
    /// <summary>Левый край панели задач (слева от кнопки Пуск, когда значки по центру).</summary>
    Left,
    /// <summary>Сразу левее области уведомлений (трея).</summary>
    BeforeTray,
}

/// <summary>
/// Компактная полоса статуса, встроенная прямо в панель задач Windows.
/// Окно создаётся как дочернее окно Shell_TrayWnd (SetParent) и ставится поверх XAML-слоя панели задач.
/// Цели раскладываются в 2–3 строки мелким шрифтом, чтобы не перекрывать кнопку Пуск и значки.
/// </summary>
public sealed class TaskbarStrip : IDisposable
{
    private readonly StripView _view = new();
    private readonly DispatcherTimer _timer;
    private HwndSource? _src;
    private IntPtr _parent;
    private (int X, int Y, int W, int H) _last;

    public StripAnchor Anchor { get; set; } = StripAnchor.Left;

    /// <summary>0 — подобрать автоматически (2, при нехватке места 3), иначе 1–3.</summary>
    public int Rows { get; set; }

    public event Action? Clicked;
    public event Action? RightClicked;

    public TaskbarStrip(IEnumerable items)
    {
        _view.ItemsSource = items;
        if (items is INotifyCollectionChanged n)
            n.CollectionChanged += (_, _) => _view.Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Loaded);

        _view.MouseLeftButtonUp += (_, e) => { Clicked?.Invoke(); e.Handled = true; };
        _view.MouseRightButtonUp += (_, e) => { RightClicked?.Invoke(); e.Handled = true; };

        // Следим за панелью: перезапуск проводника, смена ширины трея/значков, смена DPI, меняющиеся значения
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => Tick();
    }

    public bool IsEmbedded => _src != null && _parent != IntPtr.Zero && Native.IsWindow(_parent);

    /// <summary>Экранные координаты полосы в пикселях (для позиционирования всплывающего окна).</summary>
    public bool TryGetScreenRect(out Native.RECT rect)
    {
        rect = default;
        return _src != null && Native.GetWindowRect(_src.Handle, out rect);
    }

    public bool TryEmbed()
    {
        var taskbar = Native.FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero) return false;

        try
        {
            var p = new HwndSourceParameters("SiteWidgetStrip")
            {
                ParentWindow = taskbar,
                WindowStyle = (int)(Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPSIBLINGS),
                ExtendedWindowStyle = Native.WS_EX_NOACTIVATE,
                UsesPerPixelTransparency = true,   // прозрачный фон: видно акрил/mica панели задач
                PositionX = 0,
                PositionY = 0,
                Width = 10,
                Height = 10,
            };
            _src = new HwndSource(p) { RootVisual = _view };
            _src.CompositionTarget.BackgroundColor = Colors.Transparent;
            _parent = taskbar;
            _last = default;
            Reposition();
            _timer.Start();
            return true;
        }
        catch
        {
            DestroyWindow();
            return false;
        }
    }

    /// <summary>Пересчитать размер и позицию (после смены числа строк, списка целей и т.п.).</summary>
    public void Relayout()
    {
        _last = default;
        Reposition();
    }

    private void Tick()
    {
        if (!IsEmbedded)
        {
            // проводник перезапустился: старое родительское окно умерло — встраиваемся заново
            DestroyWindow();
            TryEmbed();
            return;
        }
        Reposition();
    }

    private void Reposition()
    {
        if (_src == null || !Native.IsWindow(_parent)) return;
        if (!Native.GetWindowRect(_parent, out var tb)) return;

        var dpi = VisualTreeHelper.GetDpi(_view);
        double sx = dpi.DpiScaleX, sy = dpi.DpiScaleY;
        int tbW = tb.Right - tb.Left;
        int tbH = tb.Bottom - tb.Top;
        int margin = (int)(12 * sx);

        // В Windows 11 значки могут быть слева (TaskbarAl=0) — тогда левый край занят кнопкой Пуск
        bool iconsLeft = ReadTaskbarAlignmentLeft();
        bool leftMode = Anchor == StripAnchor.Left && !iconsLeft;

        int availPx;
        if (leftMode)
        {
            // слева свободно до кнопки Пуск: дальше полоса не должна заходить
            var start = Native.FindWindowEx(_parent, IntPtr.Zero, "Start", null);
            int startLeft = start != IntPtr.Zero && Native.GetWindowRect(start, out var sr) && sr.Left > tb.Left
                ? sr.Left - tb.Left
                : (int)(tbW * 0.3);
            availPx = startLeft - margin - (int)(16 * sx);
        }
        else
        {
            availPx = (int)(380 * sx);   // правее значков приложений точное место неизвестно — держим компактно
        }
        availPx = Math.Max(availPx, (int)(120 * sx));

        Size desired;
        if (Rows > 0)
        {
            desired = _view.Apply(Rows);
        }
        else
        {
            desired = _view.Apply(2);
            if (desired.Width * sx > availPx) desired = _view.Apply(3);
        }

        int w = Math.Min((int)Math.Ceiling(desired.Width * sx), availPx);
        int h = Math.Min((int)Math.Ceiling(desired.Height * sy), Math.Max(1, tbH - 2));
        if (w < 1 || h < 1) return;

        int y = Math.Max(0, (tbH - h) / 2);
        int x;
        if (leftMode)
        {
            x = margin;
        }
        else
        {
            var notify = Native.FindWindowEx(_parent, IntPtr.Zero, "TrayNotifyWnd", null);
            int rightEdge = notify != IntPtr.Zero && Native.GetWindowRect(notify, out var nr)
                ? nr.Left - tb.Left
                : tbW;
            x = rightEdge - w - (int)(8 * sx);
        }
        x = Math.Max(0, x);

        if (_last == (x, y, w, h)) return;
        _last = (x, y, w, h);
        Native.SetWindowPos(_src.Handle, Native.HWND_TOP, x, y, w, h, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    private static bool ReadTaskbarAlignmentLeft()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return k?.GetValue("TaskbarAl") is int v && v == 0;
        }
        catch { return false; }
    }

    private void DestroyWindow()
    {
        _src?.Dispose();
        _src = null;
        _parent = IntPtr.Zero;
    }

    public void Dispose()
    {
        _timer.Stop();
        DestroyWindow();
    }
}
