using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace SiteWidget;

/// <summary>
/// Открывает monitors.json в нужном редакторе. Не используем ассоциацию .json:
/// у разработчика она часто ведёт в Visual Studio.
/// </summary>
public static class EditorLauncher
{
    /// <summary>Заданный пользователем редактор, иначе Notepad++, иначе null (тогда Блокнот).</summary>
    public static string? Resolve(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured.Trim('"', ' ')))
            return configured.Trim('"', ' ');

        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\notepad++.exe");
            if (k?.GetValue(null) is string p && File.Exists(p)) return p;
        }
        catch { /* реестр недоступен — пробуем стандартные папки */ }

        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Notepad++\notepad++.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Notepad++\notepad++.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Notepad++\notepad++.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static string Describe(string? configured)
    {
        var exe = Resolve(configured);
        return exe != null ? $"Сейчас используется: {exe}" : "Notepad++ не найден — будет открываться Блокнот";
    }

    public static void Open(string file, string? configured)
    {
        var exe = Resolve(configured) ?? "notepad.exe";
        Process.Start(new ProcessStartInfo(exe, $"\"{file}\"") { UseShellExecute = false });
    }
}
