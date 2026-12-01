using System.IO;
using System.Threading;
using System.Windows;

namespace SiteWidget;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // служебный режим: SiteWidget.exe --icons <файл.png> рисует лист сравнения значков и выходит
        if (e.Args.Length >= 2 && e.Args[0] == "--icons")
        {
            try { TrayIcons.RenderSheet(e.Args[1]); } catch { /* лист нужен только для просмотра */ }
            Shutdown();
            return;
        }

        _single = new Mutex(true, "SiteWidget.SingleInstance.7F3A", out bool isNew);
        if (!isNew)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SiteWidget");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"), $"{DateTime.Now:s} {args.Exception}\n\n");
            }
            catch { /* лог не критичен */ }
            args.Handled = true;
        };

        Theme.Apply();
        var main = new MainWindow();
        main.Show();

        // SiteWidget.exe --settings: сразу открыть окно настроек (удобно для ярлыка и для проверки)
        if (e.Args.Contains("--settings"))
            main.Dispatcher.BeginInvoke(main.OpenSettingsWindow, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.ReleaseMutex();
        _single?.Dispose();
        base.OnExit(e);
    }
}
