using Avalonia.Controls;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.UI.Views;

public partial class WaterfallWindow : Window
{
    public WaterfallWindow()
    {
        InitializeComponent();
        // Closing the window stops capture and gives the radio's audio back (I/Q mode off).
        Closing += async (_, _) =>
        {
            if (DataContext is WaterfallViewModel { IsRunning: true } vm)
                await vm.StopCaptureAsync(turnOffIqMode: true, "Stopped when the waterfall window closed.");
        };
    }
}
