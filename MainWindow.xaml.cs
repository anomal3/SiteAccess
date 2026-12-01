using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace SiteWidget;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<TargetVm> _items = new();
    private readonly ICollectionView _stripView;
    private readonly WidgetState _state = WidgetState.Load();
    private readonly CancellationTokenSource _cts = new();
    private readonly Tray _tray;
    private readonly SemaphoreSlim _refreshSignal = new(0, 1);
    private readonly AlertTracker _alerts = new();

    private TaskbarStrip? _strip;
    private SettingsWindow? _settings;

    private MonitorConfig _config = ConfigStore.LoadDefault();
    private DateTime _configStamp;
    private string? _configError;
    private bool _exiting;
    private bool _unacknowledged;      // есть сбой, который пользователь ещё не «увидел»
    private DateTime _hiddenByFocusAt;

    public MainWindow()
    {
        InitializeComponent();
        List.ItemsSource = _items;

        // В полосе показываем только отмеченные цели и все упавшие
        _stripView = new CollectionViewSource { Source = _items }.View;
        _stripView.Filter = o => o is TargetVm { InStrip: true };

        _tray = new Tray(this);
        _tray.BalloonClicked += () => Dispatcher.BeginInvoke(() => { Acknowledge(); ShowWidget(); });

        ConfigStore.EnsureFile();
        ReloadConfig(force: true);

        Topmost = _state.Topmost;
        UpdatePinVisual();

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) =>
        {
            PlaceWindow();
            _ = MonitorLoop(_cts.Token);
            if (_state.StripEnabled) EnableStrip();
        };

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    // ===== Внешний вид: акрил Windows 11, скруглённые углы, без кнопки в панели задач =====

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;

        // не показываем в Alt+Tab, как и системные виджеты
        int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW);

        ApplySystemLook(hwnd);
    }

    private void ApplySystemLook(IntPtr hwnd)
    {
        int dark = Theme.IsLight ? 0 : 1;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        int round = Native.DWMWCP_ROUND;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        if (Native.SupportsBackdrop)
        {
            // Прозрачный WPF-фон + системный акрил: окно выглядит как родной флайаут Windows 11
            var src = HwndSource.FromHwnd(hwnd);
            if (src?.CompositionTarget != null)
                src.CompositionTarget.BackgroundColor = System.Windows.Media.Colors.Transparent;
            Background = System.Windows.Media.Brushes.Transparent;

            var m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(hwnd, ref m);

            int backdrop = Native.DWMSBT_TRANSIENTWINDOW;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        Dispatcher.BeginInvoke(() =>
        {
            Theme.Apply();
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) ApplySystemLook(hwnd);
            if (!Native.SupportsBackdrop)
                SetResourceReference(BackgroundProperty, "WindowFallback");
        });
    }

    // ===== Высота списка: не больше ~70% рабочей области, дальше появляется прокрутка =====

    private void UpdateScrollHeight()
    {
        double max = Math.Max(240, SystemParameters.WorkArea.Height * 0.70 - 90);
        Scroll.MaxHeight = max;
    }

    // ===== Положение: правый нижний угол рабочей области, дальше запоминаем =====

    private void PlaceWindow()
    {
        var area = SystemParameters.WorkArea;
        UpdateScrollHeight();
        UpdateLayout();

        double left = _state.Left ?? area.Right - ActualWidth - 16;
        double top = _state.Top ?? area.Bottom - ActualHeight - 16;

        Left = Math.Clamp(left, area.Left, Math.Max(area.Left, area.Right - ActualWidth));
        Top = Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight));
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { /* мышь уже отпущена */ }
        _state.Left = Left;
        _state.Top = Top;
        _state.Save();
    }

    // Размер списка меняется (добавили/убрали цели) — держим нижний край на месте
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (!IsLoaded || sizeInfo.PreviousSize.Height < 1) return;
        var area = SystemParameters.WorkArea;
        double delta = sizeInfo.NewSize.Height - sizeInfo.PreviousSize.Height;
        if (Math.Abs(delta) < 1) return;
        Top = Math.Clamp(Top - delta, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight));
    }

    // ===== Показать / скрыть =====

    private void OnDeactivated(object? sender, EventArgs e)
    {
        // Виджет не закрывается при потере фокуса, пока закреплён поверх всех окон
        if (Topmost || !_hideOnDeactivate) return;
        _hiddenByFocusAt = DateTime.UtcNow;
        Hide();
    }

    // Если есть полоса на панели задач, карточки работают как флайаут: закрываются при клике мимо.
    // Без полосы это обычное окно, которое остаётся на экране.
    private bool _hideOnDeactivate;

    public void ToggleVisible()
    {
        if (IsVisible && !_exiting) { Hide(); return; }
        // клик по полосе сначала снимает фокус (флайаут прячется), потом приходит сам клик — не открываем заново
        if ((DateTime.UtcNow - _hiddenByFocusAt).TotalMilliseconds < 300) return;
        ShowWidget();
    }

    private void ShowWidget()
    {
        Acknowledge();
        UpdateScrollHeight();
        if (_strip?.IsEmbedded == true) PlaceAboveStrip();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // ===== Полоса на панели задач =====

    public bool StripEnabled => _strip != null;
    public StripAnchor StripAnchor => _state.Anchor;

    public void EnableStrip()
    {
        if (_strip != null) return;

        var strip = new TaskbarStrip(_stripView) { Anchor = _state.Anchor, Rows = _config.StripRows };
        strip.Clicked += ToggleVisible;
        strip.RightClicked += () => Dispatcher.BeginInvoke(() => _tray.ShowMenu());

        if (!strip.TryEmbed())
        {
            strip.Dispose();
            _state.StripEnabled = false;   // панели задач нет (или это не Explorer) — работаем как обычное окно
            _state.Save();
            return;
        }

        _strip = strip;
        _hideOnDeactivate = true;
        _state.StripEnabled = true;
        _state.Save();
    }

    public void DisableStrip()
    {
        _strip?.Dispose();
        _strip = null;
        _hideOnDeactivate = false;
        _state.StripEnabled = false;
        _state.Save();
    }

    public void SetStripAnchor(StripAnchor anchor)
    {
        _state.Anchor = anchor;
        _state.Save();
        if (_strip == null) return;
        // пересоздаём, чтобы позиция применилась сразу
        DisableStrip();
        _state.StripEnabled = true;
        EnableStrip();
    }

    /// <summary>Ставит окно карточек над полосой (или над панелью задач), в границах рабочей области.</summary>
    private void PlaceAboveStrip()
    {
        if (_strip == null || !_strip.TryGetScreenRect(out var r)) return;

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var area = SystemParameters.WorkArea;
        UpdateLayout();

        double centerX = (r.Left + r.Right) / 2.0 / dpi.DpiScaleX;
        double left = centerX - ActualWidth / 2;
        double top = area.Bottom - ActualHeight - 12;

        Left = Math.Clamp(left, area.Left + 8, Math.Max(area.Left + 8, area.Right - ActualWidth - 8));
        Top = Math.Max(area.Top, top);
    }

    private void OnHideClick(object sender, RoutedEventArgs e) => Hide();

    // ===== Кнопки и меню =====

    public new bool Topmost
    {
        get => base.Topmost;
        private set => base.Topmost = value;
    }

    public void SetTopmost(bool on)
    {
        Topmost = on;
        _state.Topmost = on;
        _state.Save();
        UpdatePinVisual();
    }

    private void UpdatePinVisual()
    {
        PinBtn.Content = Topmost ? "\uE840" : "\uE718";           // закреплено / не закреплено
        PinBtn.ToolTip = Topmost ? "Не держать поверх окон" : "Поверх всех окон";
    }

    public void SetAutostart(bool on)
    {
        try { Autostart.Set(on); }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "Автозапуск"); }
    }

    private void OnPinClick(object sender, RoutedEventArgs e) => SetTopmost(!Topmost);
    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshNow();
    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettingsWindow();

    // ===== Окно настроек =====

    public void OpenSettingsWindow()
    {
        ConfigStore.EnsureFile();
        if (_settings != null)
        {
            _settings.Activate();
            return;
        }

        try
        {
            _settings = new SettingsWindow(this);
            _settings.Show();
            _settings.Activate();
        }
        catch (Exception ex)
        {
            _settings = null;
            // если конфиг сломан и окно не открылось — даём править файл вручную
            System.Windows.MessageBox.Show($"Не удалось открыть настройки:\n{ex.Message}\n\nОткрою файл в редакторе.",
                "Мониторинг сайтов", MessageBoxButton.OK, MessageBoxImage.Warning);
            OpenConfigInEditor();
        }
    }

    public void SettingsClosed(SettingsWindow w)
    {
        if (ReferenceEquals(_settings, w)) _settings = null;
    }

    /// <summary>Открыть monitors.json в Notepad++ (или в редакторе из настроек), а не в Visual Studio.</summary>
    public void OpenConfigInEditor()
    {
        ConfigStore.EnsureFile();
        string? configured = null;
        try { configured = ConfigStore.LoadAll().Editor; } catch { /* файл с ошибкой — берём редактор по умолчанию */ }

        try { EditorLauncher.Open(ConfigStore.FilePath, configured); }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "Не удалось открыть редактор");
        }
    }

    /// <summary>Применить настройки оболочки из окна настроек: полоса, положение, автозапуск.</summary>
    public void ApplyShell(bool strip, StripAnchor anchor, bool autostart)
    {
        SetAutostart(autostart);

        bool anchorChanged = anchor != _state.Anchor;
        _state.Anchor = anchor;
        _state.Save();

        if (!strip) { if (_strip != null) DisableStrip(); return; }

        if (_strip == null) EnableStrip();
        else if (anchorChanged) SetStripAnchor(anchor);
    }

    /// <summary>Мгновенно перечитать файл настроек (после сохранения в окне настроек) и проверить заново.</summary>
    public void ReloadNow()
    {
        ReloadConfig(force: true);
        RefreshNow();
    }

    // ===== Значок в трее =====

    /// <summary>Пробный показ стиля значка из окна настроек.</summary>
    public void PreviewTrayIcon(string style) => _tray.Configure(style);

    public void RestoreTrayIcon() => _tray.Configure(_config.TrayIcon);

    // ===== Тревоги =====

    /// <summary>Пользователь посмотрел на виджет: гасим мигание, бейдж «!» остаётся пока цель не заработает.</summary>
    private void Acknowledge()
    {
        if (!_unacknowledged) return;
        _unacknowledged = false;
        _tray.SetBlinking(false);
    }

    private void RaiseAlerts(MonitorConfig cfg)
    {
        var live = cfg.Targets.Where(t => t.Alert).Select(t => t.Key).ToList();
        _alerts.Prune(live);
        if (!cfg.Alerts.Enabled) return;

        var a = cfg.Alerts;
        foreach (var vm in _items)
        {
            var target = cfg.Targets.FirstOrDefault(t => t.Key == vm.Key);
            if (target is not { Alert: true } || vm.Status == Status.Pending) continue;

            var kind = _alerts.Update(vm.Key, vm.IsDown, a.FailuresBeforeAlert, a.RepeatMinutes, out var downFor);
            switch (kind)
            {
                case AlertKind.Down:
                case AlertKind.Reminder:
                    Notify(a, $"Сбой: {vm.Name}", $"{vm.Sub}\n{vm.Detail}" +
                        (kind == AlertKind.Reminder ? $"\nНе работает уже {AlertTracker.FormatSpan(downFor)}" : ""),
                        error: true);
                    if (a.Blink) { _unacknowledged = true; _tray.SetBlinking(true); }
                    break;

                case AlertKind.Recovered when a.OnRecovery:
                    Notify(a, $"Снова работает: {vm.Name}",
                        $"{vm.Sub}\nБыл недоступен {AlertTracker.FormatSpan(downFor)}", error: false, sound: false);
                    break;
            }
        }

        if (_alerts.ActiveCount == 0) { _unacknowledged = false; _tray.SetBlinking(false); }
    }

    private void Notify(AlertConfig a, string title, string text, bool error, bool sound = true)
    {
        if (a.Toast) _tray.ShowBalloon(title, text, error);
        if (a.Sound && sound) SystemSounds.Exclamation.Play();
    }

    /// <summary>Кнопка «Проверить уведомление» в окне настроек: всё как при реальном сбое, но без изменения состояния.</summary>
    public void TestAlert(AlertConfig a)
    {
        if (a.Toast) _tray.ShowBalloon("Проверка уведомления", "Так будет выглядеть сообщение о сбое сайта.", error: true);
        if (a.Sound) SystemSounds.Exclamation.Play();
        if (a.Blink) _tray.FlashTest(4000);
    }

    // ===== Обновление, выход =====

    public void RefreshNow()
    {
        if (_refreshSignal.CurrentCount == 0) _refreshSignal.Release();
    }

    public void ExitApp()
    {
        _exiting = true;
        _cts.Cancel();
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _settings?.Close();
        _strip?.Dispose();
        _tray.Dispose();
        _state.Save();
        System.Windows.Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting) { e.Cancel = true; Hide(); }   // Alt+F4 прячет в трей, выход — через меню трея
        base.OnClosing(e);
    }

    // ===== Конфиг: перечитывается сам при изменении файла =====

    private void ReloadConfig(bool force = false)
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(ConfigStore.FilePath);
            if (!force && stamp == _configStamp) return;
            _configStamp = stamp;

            _config = ConfigStore.Load();
            _configError = null;
            SyncItems();

            _tray.Configure(_config.TrayIcon);
            if (_strip != null)
            {
                _strip.Rows = _config.StripRows;
                _strip.Relayout();
            }
        }
        catch (Exception ex)
        {
            _configError = "Ошибка в monitors.json: " + ex.Message;
            _configStamp = File.Exists(ConfigStore.FilePath) ? File.GetLastWriteTimeUtc(ConfigStore.FilePath) : default;
        }
    }

    private void SyncItems()
    {
        var wanted = _config.Targets;
        for (int i = _items.Count - 1; i >= 0; i--)
            if (!wanted.Any(t => t.Key == _items[i].Key)) _items.RemoveAt(i);

        for (int i = 0; i < wanted.Count; i++)
        {
            var existing = _items.FirstOrDefault(v => v.Key == wanted[i].Key);
            if (existing == null)
                _items.Insert(Math.Min(i, _items.Count), new TargetVm(wanted[i]));
            else
            {
                existing.UpdateConfig(wanted[i]);
                int cur = _items.IndexOf(existing);
                if (cur != i && i < _items.Count) _items.Move(cur, i);
            }
        }
        _stripView.Refresh();
    }

    // ===== Цикл мониторинга =====

    private async Task MonitorLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                ReloadConfig();
                var cfg = _config;
                var snapshot = cfg.Targets.ToList();

                // не больше MaxParallel проверок разом: иначе роутер теряет SYN и появляются ложные «1–3 секунды»
                using var gate = new SemaphoreSlim(cfg.MaxParallel);
                var results = await Task.WhenAll(snapshot.Select(async t =>
                {
                    await gate.WaitAsync(ct);
                    try { return (Target: t, Result: await Checker.CheckAsync(t, cfg, ct)); }
                    finally { gate.Release(); }
                }));

                foreach (var (target, result) in results)
                    _items.FirstOrDefault(v => v.Key == target.Key)?.Apply(result);

                _stripView.Refresh();     // упавшая цель появляется в полосе, даже если её там не просили
                _strip?.Relayout();

                RaiseAlerts(cfg);
                UpdateSummary();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                SummaryText.Text = "Сбой цикла: " + ex.Message;
            }

            try
            {
                var delay = Task.Delay(TimeSpan.FromSeconds(_config.IntervalSeconds), ct);
                var manual = _refreshSignal.WaitAsync(ct);
                await Task.WhenAny(delay, manual);
            }
            catch (OperationCanceledException) { return; }
        }
    }

    private void UpdateSummary()
    {
        if (_configError != null)
        {
            SummaryText.Text = _configError;
            _tray.SetState(Status.Down, "Ошибка в monitors.json", alertActive: true);
            return;
        }

        int total = _items.Count;
        int up = _items.Count(i => i.Status is Status.Up or Status.Slow);
        int down = _items.Count(i => i.Status == Status.Down);
        int slow = _items.Count(i => i.Status == Status.Slow);

        SummaryText.Text = total == 0
            ? "Нет целей: добавьте их в настройках"
            : down == 0
                ? (slow == 0 ? $"Все работает · {total} из {total}" : $"Работает, но медленно: {slow} · {DateTime.Now:HH:mm:ss}")
                : $"Недоступно: {down} из {total} · {DateTime.Now:HH:mm:ss}";

        var worst = down > 0 ? Status.Down : slow > 0 ? Status.Slow : total > 0 ? Status.Up : Status.Pending;
        var tip = down > 0
            ? "Недоступно: " + string.Join(", ", _items.Where(i => i.Status == Status.Down).Select(i => i.Name))
            : $"Все в порядке ({up}/{total})";

        // бейдж «!» — пока есть цель в состоянии тревоги (не просто один случайный сбой)
        _tray.SetState(worst, tip, alertActive: _alerts.ActiveCount > 0);
    }
}
