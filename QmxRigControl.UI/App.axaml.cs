using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using QmxRigControl.Services;
using QmxRigControl.UI.ViewModels;
using QmxRigControl.UI.Views;

namespace QmxRigControl.UI;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var ui = new AvaloniaUiDispatcher();
            var vm = new MainWindowViewModel(SettingsService.ForCurrentUser(), ui);
            try
            {
                vm.Logbook = new LoggerViewModel(QsoLogger.OpenDefault(), vm.Settings, ui);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                // Rig control still works without the log (P17: show what still works).
                vm.StatusText = $"The logbook could not be opened ({ex.Message}). Rig control still works.";
                vm.StatusIsError = true;
            }
            var window = new MainWindow { DataContext = vm };
            window.Closing += async (_, _) => await vm.ShutdownAsync();
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
