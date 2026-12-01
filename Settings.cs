using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace SiteWidget;

/// <summary>Положение окна и «поверх всех окон». %AppData%\SiteWidget\state.json</summary>
public sealed class WidgetState
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool Topmost { get; set; }

    /// <summary>Показывать компактную полосу прямо на панели задач.</summary>
    public bool StripEnabled { get; set; } = true;

    public StripAnchor Anchor { get; set; } = StripAnchor.Left;

    private static string FilePath => Path.Combine(ConfigStore.Dir, "state.json");

    public static WidgetState Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<WidgetState>(File.ReadAllText(FilePath)) ?? new WidgetState();
        }
        catch { /* битый файл — начинаем с нуля */ }
        return new WidgetState();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(ConfigStore.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* не критично */ }
    }
}

/// <summary>Автозапуск с Windows через HKCU\...\Run (права администратора не нужны).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SiteWidget";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enable)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                      ?? Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable && Environment.ProcessPath is { } exe)
            k.SetValue(ValueName, $"\"{exe}\"");
        else
            k.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
