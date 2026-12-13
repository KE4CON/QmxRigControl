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
            var vm = new MainWindowViewModel(SettingsService.ForCurrentUser(), new AvaloniaUiDispatcher());
            var window = new MainWindow { DataContext = vm };
            window.Closing += async (_, _) => await vm.ShutdownAsync();
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
