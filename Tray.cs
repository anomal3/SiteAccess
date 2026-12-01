using System.Drawing;
using System.Windows.Forms;

namespace SiteWidget;

/// <summary>
/// Значок в области уведомлений: цвет и форма показывают состояние, при сбое появляется бейдж «!»
/// и (по желанию) значок мигает, пока сбой не подтверждён кликом. Уведомления Windows идут отсюда же.
/// </summary>
public sealed class Tray : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly System.Windows.Forms.Timer _blinkTimer = new() { Interval = 550 };
    private readonly ToolStripMenuItem _topmost;
    private readonly ToolStripMenuItem _autostart;
    private readonly ToolStripMenuItem _stripItem;
    private readonly ToolStripMenuItem _stripLeft;
    private readonly ToolStripMenuItem _stripTray;

    private Icon? _current;
    private string _style = "dot";
    private Status _worst = Status.Pending;
    private string _tip = "Мониторинг сайтов";
    private bool _badge;
    private bool _blinkRequested;
    private bool _testing;
    private bool _phase;

    public event Action? BalloonClicked;

    private bool Blinking => _blinkRequested || _testing;

    public Tray(MainWindow w)
    {
        // ShowCheckMargin обязателен: без него галочки у «Поверх всех окон», «Запускать с Windows» и т.п. не рисуются
        var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        menu.Items.Add("Показать / скрыть", null, (_, _) => w.ToggleVisible());
        menu.Items.Add("Обновить сейчас", null, (_, _) => w.RefreshNow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Настройки…", null, (_, _) => w.OpenSettingsWindow());
        menu.Items.Add("Открыть monitors.json в редакторе", null, (_, _) => w.OpenConfigInEditor());
        menu.Items.Add(new ToolStripSeparator());

        _topmost = new ToolStripMenuItem("Поверх всех окон", null, (_, _) => w.SetTopmost(!w.Topmost));
        _autostart = new ToolStripMenuItem("Запускать с Windows", null, (_, _) => w.SetAutostart(!Autostart.IsEnabled));
        menu.Items.Add(_topmost);
        menu.Items.Add(_autostart);
        menu.Items.Add(new ToolStripSeparator());

        _stripItem = new ToolStripMenuItem("Полоса на панели задач", null,
            (_, _) => { if (w.StripEnabled) w.DisableStrip(); else w.EnableStrip(); });
        _stripLeft = new ToolStripMenuItem("Слева (у края панели)", null,
            (_, _) => w.SetStripAnchor(StripAnchor.Left));
        _stripTray = new ToolStripMenuItem("Рядом с треем", null,
            (_, _) => w.SetStripAnchor(StripAnchor.BeforeTray));
        menu.Items.Add(_stripItem);
        menu.Items.Add(_stripLeft);
        menu.Items.Add(_stripTray);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => w.ExitApp());

        menu.Opening += (_, _) =>
        {
            _topmost.Checked = w.Topmost;
            _autostart.Checked = Autostart.IsEnabled;
            _stripItem.Checked = w.StripEnabled;
            _stripLeft.Enabled = _stripTray.Enabled = w.StripEnabled;
            _stripLeft.Checked = w.StripAnchor == StripAnchor.Left;
            _stripTray.Checked = w.StripAnchor == StripAnchor.BeforeTray;
        };
        _menu = menu;

        _icon = new NotifyIcon { ContextMenuStrip = menu, Visible = true, Text = _tip };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) w.ToggleVisible();
        };
        _icon.BalloonTipClicked += (_, _) => BalloonClicked?.Invoke();

        _blinkTimer.Tick += (_, _) => { _phase = !_phase; Render(); };
        Render();
    }

    /// <summary>Показать то же меню у курсора (правый клик по полосе на панели задач).</summary>
    public void ShowMenu() => _menu.Show(Cursor.Position);

    public void Configure(string style)
    {
        if (string.Equals(_style, style, StringComparison.OrdinalIgnoreCase)) return;
        _style = style;
        Render();
    }

    public void SetState(Status worst, string tooltip, bool alertActive)
    {
        _worst = worst;
        _tip = tooltip;
        _badge = alertActive;
        Render();
    }

    public void SetBlinking(bool on)
    {
        _blinkRequested = on;
        UpdateBlinkTimer();
    }

    /// <summary>Кнопка «Проверить уведомление»: значок мигает несколько секунд.</summary>
    public void FlashTest(int ms)
    {
        _testing = true;
        UpdateBlinkTimer();
        var t = new System.Windows.Forms.Timer { Interval = ms };
        t.Tick += (_, _) =>
        {
            t.Stop();
            t.Dispose();
            _testing = false;
            UpdateBlinkTimer();
            Render();
        };
        t.Start();
    }

    public void ShowBalloon(string title, string text, bool error)
    {
        _icon.BalloonTipTitle = title.Length > 63 ? title[..63] : title;
        _icon.BalloonTipText = text.Length > 250 ? text[..250] + "…" : text;
        _icon.BalloonTipIcon = error ? ToolTipIcon.Error : ToolTipIcon.Info;
        _icon.ShowBalloonTip(10000);
    }

    private void UpdateBlinkTimer()
    {
        if (Blinking)
        {
            if (!_blinkTimer.Enabled) _blinkTimer.Start();
        }
        else
        {
            _blinkTimer.Stop();
            _phase = false;
            Render();
        }
    }

    private void Render()
    {
        var next = TrayIcons.CreateIcon(_style, _worst, _badge || _testing, Blinking && _phase);
        _icon.Icon = next;
        _current?.Dispose();
        _current = next;
        _icon.Text = _tip.Length > 63 ? _tip[..63] : _tip;
    }

    public void Dispose()
    {
        _blinkTimer.Stop();
        _blinkTimer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _current?.Dispose();
    }
}
