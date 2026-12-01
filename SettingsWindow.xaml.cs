using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace SiteWidget;

public sealed class IconChoice
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public ImageSource Preview { get; init; } = null!;
}

public partial class SettingsWindow : Window
{
    private readonly MainWindow _main;
    private readonly MonitorConfig _cfg;
    private readonly ObservableCollection<TargetConfig> _targets;
    private bool _saved;
    private bool _loading = true;

    public SettingsWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;

        _cfg = ConfigStore.LoadAll();
        foreach (var t in _cfg.Targets)
            t.Type = t.IsTcp ? "tcp" : "http";            // чтобы в таблице всегда было явное значение
        _targets = new ObservableCollection<TargetConfig>(_cfg.Targets);

        TargetsGrid.ItemsSource = _targets;

        LoadGeneral();
        LoadIcons();
        LoadAlerts();

        _loading = false;
        Closed += OnWindowClosed;
    }

    // ===== загрузка значений в поля =====

    private void LoadGeneral()
    {
        IntervalBox.Text = _cfg.IntervalSeconds.ToString(CultureInfo.InvariantCulture);
        TimeoutBox.Text = _cfg.TimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        SlowBox.Text = _cfg.SlowMs.ToString(CultureInfo.InvariantCulture);
        new[] { Rows0, Rows1, Rows2, Rows3 }[Math.Clamp(_cfg.StripRows, 0, 3)].IsChecked = true;

        StripCheck.IsChecked = _main.StripEnabled;
        AnchorLeft.IsChecked = _main.StripAnchor == StripAnchor.Left;
        AnchorTray.IsChecked = _main.StripAnchor == StripAnchor.BeforeTray;
        AutostartCheck.IsChecked = Autostart.IsEnabled;
        UpdateAutostartInfo();
        AutostartCheck.Checked += (_, _) => UpdateAutostartInfo();
        AutostartCheck.Unchecked += (_, _) => UpdateAutostartInfo();

        EditorBox.Text = _cfg.Editor ?? "";
        UpdateEditorInfo();
    }

    private void UpdateAutostartInfo()
    {
        bool want = AutostartCheck.IsChecked == true;
        bool now = Autostart.IsEnabled;
        AutostartInfo.Text = want
            ? (now ? "Виджет запустится при входе в Windows и сразу появится на панели задач."
                   : "Будет включено после «Применить» или «Сохранить».")
            : (now ? "Будет выключено после «Применить» или «Сохранить»."
                   : "Автозапуск выключен: после перезагрузки виджет нужно запускать вручную.");
    }

    private void LoadIcons()
    {
        var items = TrayIcons.Styles
            .Select(s => new IconChoice
            {
                Id = s.Id,
                Title = s.Title,
                Preview = TrayIcons.Preview(s.Id, Theme.IsTaskbarLight),
            })
            .ToList();
        IconList.ItemsSource = items;
        IconList.SelectedItem = items.FirstOrDefault(i =>
            string.Equals(i.Id, _cfg.TrayIcon, StringComparison.OrdinalIgnoreCase)) ?? items[0];
    }

    private void LoadAlerts()
    {
        var a = _cfg.Alerts;
        AlertsEnabled.IsChecked = a.Enabled;
        AlertToast.IsChecked = a.Toast;
        AlertSound.IsChecked = a.Sound;
        AlertBlink.IsChecked = a.Blink;
        AlertRecovery.IsChecked = a.OnRecovery;
        FailBox.Text = a.FailuresBeforeAlert.ToString(CultureInfo.InvariantCulture);
        RepeatBox.Text = a.RepeatMinutes.ToString(CultureInfo.InvariantCulture);

        AlertsEnabled.Checked += (_, _) => AlertOptions.IsEnabled = true;
        AlertsEnabled.Unchecked += (_, _) => AlertOptions.IsEnabled = false;
        AlertOptions.IsEnabled = a.Enabled;
    }

    // ===== список целей =====

    private TargetConfig? Selected => TargetsGrid.SelectedItem as TargetConfig;

    private void SelectAndEdit(TargetConfig t)
    {
        TargetsGrid.SelectedItem = t;
        TargetsGrid.ScrollIntoView(t);
        TargetsGrid.CurrentCell = new DataGridCellInfo(t, TargetsGrid.Columns[1]);
        TargetsGrid.Focus();
    }

    private void OnAddSite(object sender, RoutedEventArgs e)
    {
        var t = new TargetConfig { Name = "Новый сайт", Type = "http", Url = "https://" };
        _targets.Add(t);
        SelectAndEdit(t);
    }

    private void OnAddPort(object sender, RoutedEventArgs e)
    {
        var t = new TargetConfig { Name = "Новый порт", Type = "tcp", Port = 443, ShowInStrip = false };
        _targets.Add(t);
        SelectAndEdit(t);
    }

    private void OnDuplicate(object sender, RoutedEventArgs e)
    {
        TargetsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (Selected is not { } s) return;
        var copy = new TargetConfig
        {
            Name = s.Name + " (копия)", Type = s.Type, Url = s.Url, Ip = s.Ip, Host = s.Host,
            Port = s.Port, IgnoreTls = s.IgnoreTls, Enabled = s.Enabled, ShowInStrip = s.ShowInStrip, Alert = s.Alert,
        };
        _targets.Insert(_targets.IndexOf(s) + 1, copy);
        SelectAndEdit(copy);
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        TargetsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (Selected is not { } s) return;
        int i = _targets.IndexOf(s);
        _targets.Remove(s);
        if (_targets.Count > 0) TargetsGrid.SelectedIndex = Math.Min(i, _targets.Count - 1);
    }

    private void OnUp(object sender, RoutedEventArgs e) => Move(-1);
    private void OnDown(object sender, RoutedEventArgs e) => Move(+1);

    private void Move(int delta)
    {
        TargetsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (Selected is not { } s) return;
        int i = _targets.IndexOf(s), j = i + delta;
        if (j < 0 || j >= _targets.Count) return;
        _targets.Move(i, j);
        TargetsGrid.SelectedItem = s;
        TargetsGrid.ScrollIntoView(s);
    }

    // ===== редактор =====

    private void OnEditorChanged(object sender, TextChangedEventArgs e) => UpdateEditorInfo();

    private void UpdateEditorInfo() =>
        EditorInfo.Text = string.IsNullOrWhiteSpace(EditorBox.Text)
            ? "Поле пустое: используется Notepad++, если он установлен, иначе Блокнот. " + EditorLauncher.Describe(null)
            : EditorLauncher.Describe(EditorBox.Text);

    private void OnBrowseEditor(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Выберите редактор",
            Filter = "Программы (*.exe)|*.exe|Все файлы|*.*",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) == true) EditorBox.Text = dlg.FileName;
    }

    private void OnOpenFile(object sender, RoutedEventArgs e)
    {
        ConfigStore.EnsureFile();
        try { EditorLauncher.Open(ConfigStore.FilePath, EditorBox.Text); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Не удалось открыть редактор"); }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        ConfigStore.EnsureFile();
        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{ConfigStore.FilePath}\"");
    }

    // ===== значок и уведомления =====

    private void OnIconSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || IconList.SelectedItem is not IconChoice c) return;
        _main.PreviewTrayIcon(c.Id);
    }

    private void OnTestAlert(object sender, RoutedEventArgs e) =>
        _main.TestAlert(ReadAlerts(out _));

    private AlertConfig ReadAlerts(out string? error)
    {
        error = null;
        var a = new AlertConfig
        {
            Enabled = AlertsEnabled.IsChecked == true,
            Toast = AlertToast.IsChecked == true,
            Sound = AlertSound.IsChecked == true,
            Blink = AlertBlink.IsChecked == true,
            OnRecovery = AlertRecovery.IsChecked == true,
        };
        if (!TryInt(FailBox.Text, 1, 20, out var f)) error = "«Тревога после … проверок»: целое число от 1 до 20";
        else if (!TryInt(RepeatBox.Text, 0, 1440, out var r)) error = "«Напоминать каждые»: целое число от 0 до 1440";
        else { a.FailuresBeforeAlert = f; a.RepeatMinutes = r; }
        return a;
    }

    // ===== проверка и сохранение =====

    private static bool TryInt(string? text, int min, int max, out int value) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
        && value >= min && value <= max;

    private string? Validate(out TargetConfig? bad)
    {
        bad = null;
        foreach (var t in _targets.Where(t => t.Enabled))
        {
            t.Name = (t.Name ?? "").Trim();
            if (t.Name.Length == 0) { bad = t; return "У включённой цели не заполнено название."; }

            if (string.Equals(t.Type, "tcp", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(t.Ip) && string.IsNullOrWhiteSpace(t.Host))
                { bad = t; return $"«{t.Name}»: для порта укажите IP или хост."; }
                if (t.Port is not (>= 1 and <= 65535))
                { bad = t; return $"«{t.Name}»: порт должен быть числом от 1 до 65535."; }
            }
            else
            {
                var url = (t.Url ?? "").Trim();
                if (url.Length > 0 && !url.Contains("://")) url = "https://" + url;
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || string.IsNullOrEmpty(u.Host))
                { bad = t; return $"«{t.Name}»: адрес сайта должен быть вида https://example.com"; }
                t.Url = url;
                if (!string.IsNullOrWhiteSpace(t.Ip) && !IPAddress.TryParse(t.Ip.Trim(), out _))
                { bad = t; return $"«{t.Name}»: для сайта в поле IP нужен IP-адрес (имя хоста здесь не подходит)."; }
            }
        }
        return null;
    }

    private bool Save()
    {
        TargetsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        TargetsGrid.CommitEdit();

        var problem = Validate(out var bad);
        if (problem != null)
        {
            if (bad != null) SelectAndEdit(bad);
            MessageBox.Show(this, problem, "Проверьте настройки", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        if (!TryInt(IntervalBox.Text, 3, 3600, out var interval)) return Fail("Интервал проверки: целое число от 3 до 3600 секунд.");
        if (!TryInt(TimeoutBox.Text, 1, 60, out var timeout)) return Fail("Таймаут: целое число от 1 до 60 секунд.");
        if (!TryInt(SlowBox.Text, 100, 600000, out var slow)) return Fail("Порог «медленно»: целое число от 100 мс.");

        var alerts = ReadAlerts(out var alertError);
        if (alertError != null) return Fail(alertError);

        _cfg.IntervalSeconds = interval;
        _cfg.TimeoutSeconds = timeout;
        _cfg.SlowMs = slow;
        _cfg.StripRows = Rows1.IsChecked == true ? 1 : Rows2.IsChecked == true ? 2 : Rows3.IsChecked == true ? 3 : 0;
        _cfg.Editor = string.IsNullOrWhiteSpace(EditorBox.Text) ? null : EditorBox.Text.Trim().Trim('"');
        _cfg.TrayIcon = (IconList.SelectedItem as IconChoice)?.Id ?? "dot";
        _cfg.Alerts = alerts;
        _cfg.Targets = _targets.ToList();

        try { ConfigStore.Save(_cfg); }
        catch (Exception ex) { return Fail("Не удалось сохранить файл: " + ex.Message); }

        _main.ApplyShell(StripCheck.IsChecked == true,
            AnchorTray.IsChecked == true ? StripAnchor.BeforeTray : StripAnchor.Left,
            AutostartCheck.IsChecked == true);
        _main.ReloadNow();

        _saved = true;
        UpdateAutostartInfo();
        bool autostartOk = Autostart.IsEnabled == (AutostartCheck.IsChecked == true);
        StatusText.Text = autostartOk
            ? $"Сохранено {DateTime.Now:HH:mm:ss}"
            : $"Сохранено {DateTime.Now:HH:mm:ss}, но автозапуск не применился (проверьте права или антивирус)";
        return true;
    }

    private bool Fail(string message)
    {
        MessageBox.Show(this, message, "Проверьте настройки", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void OnApply(object sender, RoutedEventArgs e) => Save();

    private void OnSaveClose(object sender, RoutedEventArgs e)
    {
        if (Save()) Close();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        // не сохранили — возвращаем в трее прежний значок
        if (!_saved) _main.RestoreTrayIcon();
        _main.SettingsClosed(this);
    }
}

