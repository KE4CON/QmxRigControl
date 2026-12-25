using Avalonia.Controls;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.UI.Views;

public partial class MainWindow : Window
{
    private LoggerWindow? _logbook;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm) vm.OpenLogbookRequested += (_, _) => ShowLogbook(vm);
        };
    }

    private void ShowLogbook(MainWindowViewModel vm)
    {
        if (vm.Logbook == null) return;
        if (_logbook == null)
        {
            _logbook = new LoggerWindow { DataContext = vm.Logbook };
            _logbook.Closed += (_, _) => _logbook = null;
            _logbook.Show(this);
        }
        else
        {
            _logbook.Activate();
        }
    }
}
