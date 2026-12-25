using Avalonia.Controls;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.UI.Views;

public partial class MainWindow : Window
{
    private LoggerWindow? _logbook;
    private WaterfallWindow? _waterfall;

    private void ShowWaterfall(MainWindowViewModel vm)
    {
        if (_waterfall == null)
        {
            if (vm.Waterfall.AudioInputs.Count == 0) vm.Waterfall.RefreshAudioInputsCommand.Execute(null);
            _waterfall = new WaterfallWindow { DataContext = vm.Waterfall };
            _waterfall.Closed += (_, _) => _waterfall = null;
            _waterfall.Show(this);
        }
        else
        {
            _waterfall.Activate();
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.OpenLogbookRequested += (_, _) => ShowLogbook(vm);
                vm.OpenWaterfallRequested += (_, _) => ShowWaterfall(vm);
            }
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
