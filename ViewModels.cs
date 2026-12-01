using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace SiteWidget;

/// <summary>Строка в виджете: одна цель мониторинга + её текущее состояние.</summary>
public sealed class TargetVm : INotifyPropertyChanged
{
    private const int HistoryLength = 24;

    private TargetConfig _config;
    private string? _remoteIp;
    private Status _status = Status.Pending;
    private Brush _brush = Theme.Pending;
    private string _latency = "…";
    private string _detail = "Проверка…";

    public TargetVm(TargetConfig config) => _config = config;

    public string Key => _config.Key;
    public string Name => _config.Name;
    public Status Status => _status;
    public bool IsDown => _status == Status.Down;

    /// <summary>В полосе на панели задач: если включено в настройках, а упавшие цели показываются всегда.</summary>
    public bool InStrip => _config.ShowInStrip || _status == Status.Down;

    public ObservableCollection<Brush> History { get; } = new();

    public string Sub
    {
        get
        {
            string where;
            if (_config.IsTcp)
                where = $"{_config.Ip ?? _config.Host}:{_config.Port}";
            else
            {
                var host = Uri.TryCreate(_config.Url, UriKind.Absolute, out var u) ? u.Host : _config.Url ?? "";
                where = !string.IsNullOrEmpty(_remoteIp) && _remoteIp != host ? $"{host} · {_remoteIp}" : host;
            }
            return where;
        }
    }

    /// <summary>Что показывать справа от названия в полосе на панели задач.</summary>
    public string StripValue => _status switch
    {
        Status.Down => "сбой",
        Status.Pending => "…",
        _ => _latency,
    };

    public Brush StatusBrush { get => _brush; private set => Set(ref _brush, value); }
    public string Latency { get => _latency; private set => Set(ref _latency, value); }
    public string Detail { get => _detail; private set => Set(ref _detail, value); }

    public void UpdateConfig(TargetConfig config)
    {
        _config = config;
        Raise(nameof(Name));
        Raise(nameof(Sub));
        Raise(nameof(InStrip));
    }

    public void Apply(CheckResult r)
    {
        _status = r.Status;
        if (!string.IsNullOrEmpty(r.RemoteIp)) _remoteIp = r.RemoteIp;

        StatusBrush = Theme.For(r.Status);
        Latency = r.Ms is int ms ? $"{ms} мс" : "—";
        Detail = r.Detail;

        History.Add(Theme.For(r.Status));
        while (History.Count > HistoryLength) History.RemoveAt(0);

        Raise(nameof(Status));
        Raise(nameof(IsDown));
        Raise(nameof(InStrip));
        Raise(nameof(StripValue));
        Raise(nameof(Sub));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? n = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    private void Set<T>(ref T field, T value, [CallerMemberName] string? n = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(n);
    }
}
