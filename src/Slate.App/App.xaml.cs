using System.IO;
using System.Threading;
using System.Windows;

namespace Slate.App;

public partial class App : Application
{
    private Mutex? instance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instance = new Mutex(true, "Local\\Slate.Desktop." + Environment.UserName, out var created);
        if (!created)
        {
            MessageBox.Show("Slate is already open. Open your board from File → Open in that window.", "Slate", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(); return;
        }
        DispatcherUnhandledException += (_, args) =>
        {
            try { File.AppendAllText(Path.Combine(Settings.DataDirectory, "error.log"), $"{DateTime.Now:u}\n{args.Exception}\n"); } catch { }
            MessageBox.Show("Slate couldn't complete that action. Your last automatic save is still on disk.\n\n" + args.Exception.Message, "Slate", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        var window = new MainWindow(e.Args.FirstOrDefault(a => a.EndsWith(".slate", StringComparison.OrdinalIgnoreCase)));
        MainWindow = window;
        window.Show();
    }
    protected override void OnExit(ExitEventArgs e) { instance?.Dispose(); base.OnExit(e); }
}
