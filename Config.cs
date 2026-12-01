using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SiteWidget;

/// <summary>Настройки уведомлений о сбоях.</summary>
public sealed class AlertConfig
{
    /// <summary>Главный выключатель всех уведомлений.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Всплывающее уведомление Windows.</summary>
    public bool Toast { get; set; } = true;

    /// <summary>Звук при сбое.</summary>
    public bool Sound { get; set; } = true;

    /// <summary>Мигание значка в трее, пока сбой не подтверждён (клик по значку или полосе).</summary>
    public bool Blink { get; set; } = true;

    /// <summary>Сообщить, когда сайт снова заработал.</summary>
    public bool OnRecovery { get; set; } = true;

    /// <summary>Сколько проверок подряд должны провалиться, прежде чем поднимать тревогу (защита от единичных сбоев).</summary>
    public int FailuresBeforeAlert { get; set; } = 2;

    /// <summary>Повторять напоминание каждые N минут, пока сбой продолжается. 0 — не повторять.</summary>
    public int RepeatMinutes { get; set; }
}

/// <summary>Настройки мониторинга. Лежат в %AppData%\SiteWidget\monitors.json.</summary>
public sealed class MonitorConfig
{
    public int IntervalSeconds { get; set; } = 10;
    public int TimeoutSeconds { get; set; } = 8;
    public int SlowMs { get; set; } = 1500;

    /// <summary>
    /// Сколько проверок идёт одновременно. Много параллельных подключений разом теряют SYN на роутере/у провайдера,
    /// и цель получает ложные «1 с / 3 с» из-за повторной отправки. 4 — без ложных срабатываний.
    /// </summary>
    public int MaxParallel { get; set; } = 4;

    /// <summary>Сколько строк в полосе на панели задач: 0 — подобрать автоматически (2–3), иначе 1–3.</summary>
    public int StripRows { get; set; }

    /// <summary>Вид значка в трее: dot, shield, pulse, globe, bars, ring.</summary>
    public string TrayIcon { get; set; } = "dot";

    /// <summary>Путь к редактору для monitors.json. Пусто — Notepad++ (если найден), иначе Блокнот.</summary>
    public string? Editor { get; set; }

    public AlertConfig Alerts { get; set; } = new();
    public List<TargetConfig> Targets { get; set; } = new();
}

/// <summary>Одна цель мониторинга: сайт (http) или TCP-порт.</summary>
public sealed class TargetConfig
{
    public string Name { get; set; } = "";

    /// <summary>"http" или "tcp". Если не указан: есть url → http, иначе tcp.</summary>
    public string? Type { get; set; }

    public string? Url { get; set; }

    /// <summary>
    /// Принудительный IP. Для http: подключаемся именно к этому IP, а Host/SNI берём из url
    /// (так проверяется конкретный сервер, когда на одном IP живёт несколько сайтов).
    /// </summary>
    public string? Ip { get; set; }

    /// <summary>Имя хоста для tcp, если IP не задан.</summary>
    public string? Host { get; set; }

    public int? Port { get; set; }

    /// <summary>Не проверять сертификат (например, самоподписанный на своём сервере).</summary>
    public bool IgnoreTls { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Показывать в полосе на панели задач. Если цель упала, она появится там в любом случае.</summary>
    public bool ShowInStrip { get; set; } = true;

    /// <summary>Присылать уведомления о сбое этой цели.</summary>
    public bool Alert { get; set; } = true;

    [JsonIgnore]
    public bool IsTcp => string.Equals(Type, "tcp", StringComparison.OrdinalIgnoreCase)
                         || (string.IsNullOrWhiteSpace(Type) && string.IsNullOrWhiteSpace(Url));

    [JsonIgnore]
    public string Key => $"{Name}|{Url}|{Ip}|{Host}|{Port}|{IsTcp}";
}

public static class ConfigStore
{
    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SiteWidget");

    public static string FilePath => Path.Combine(Dir, "monitors.json");

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // кириллица читаемо, а не \u0414
    };

    private const string DefaultJson = """
        {
          "intervalSeconds": 10,
          "timeoutSeconds": 8,
          "slowMs": 1500,
          "stripRows": 0,
          "trayIcon": "dot",
          "alerts": { "enabled": true, "toast": true, "sound": true, "blink": true, "onRecovery": true, "failuresBeforeAlert": 2, "repeatMinutes": 0 },
          "targets": [
            { "name": "Google", "url": "https://google.com" },
            { "name": "Habr",   "url": "https://habr.ru" }
          ]
        }
        """;

    /// <summary>Создаёт файл настроек из шаблона рядом с exe, если его ещё нет.</summary>
    public static void EnsureFile()
    {
        Directory.CreateDirectory(Dir);
        if (File.Exists(FilePath)) return;

        var template = Path.Combine(AppContext.BaseDirectory, "monitors.json");
        if (File.Exists(template)) File.Copy(template, FilePath);
        else File.WriteAllText(FilePath, DefaultJson);
    }

    /// <summary>Только включённые цели, значения приведены к допустимым границам.</summary>
    public static MonitorConfig Load()
    {
        var cfg = LoadAll();
        cfg.Targets = cfg.Targets.Where(t => t.Enabled).ToList();
        return cfg;
    }

    /// <summary>Весь файл целиком, включая выключенные цели (для окна настроек).</summary>
    public static MonitorConfig LoadAll()
    {
        var cfg = JsonSerializer.Deserialize<MonitorConfig>(File.ReadAllText(FilePath), ReadOptions)
                  ?? new MonitorConfig();

        cfg.IntervalSeconds = Math.Clamp(cfg.IntervalSeconds, 3, 3600);
        cfg.TimeoutSeconds = Math.Clamp(cfg.TimeoutSeconds, 1, 60);
        cfg.SlowMs = Math.Max(100, cfg.SlowMs);
        cfg.StripRows = Math.Clamp(cfg.StripRows, 0, 3);
        cfg.MaxParallel = Math.Clamp(cfg.MaxParallel, 1, 32);
        cfg.Alerts ??= new AlertConfig();
        cfg.Alerts.FailuresBeforeAlert = Math.Clamp(cfg.Alerts.FailuresBeforeAlert, 1, 20);
        cfg.Alerts.RepeatMinutes = Math.Clamp(cfg.Alerts.RepeatMinutes, 0, 1440);
        if (string.IsNullOrWhiteSpace(cfg.TrayIcon)) cfg.TrayIcon = "dot";

        foreach (var t in cfg.Targets)
        {
            if (string.IsNullOrWhiteSpace(t.Name))
                t.Name = t.Url ?? t.Ip ?? t.Host ?? "Без имени";
            if (!t.IsTcp && !string.IsNullOrWhiteSpace(t.Url) && !t.Url.Contains("://"))
                t.Url = "https://" + t.Url;
        }
        return cfg;
    }

    /// <summary>Сохраняет настройки (старый файл остаётся рядом как monitors.json.bak).</summary>
    public static void Save(MonitorConfig cfg)
    {
        Directory.CreateDirectory(Dir);
        if (File.Exists(FilePath))
            File.Copy(FilePath, FilePath + ".bak", overwrite: true);

        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, WriteOptions));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public static MonitorConfig LoadDefault() =>
        JsonSerializer.Deserialize<MonitorConfig>(DefaultJson, ReadOptions)!;
}
