using Avalonia.Controls;
using Avalonia.Platform.Storage;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.UI.Views;

public partial class LoggerWindow : Window, IFileDialogs
{
    private static readonly FilePickerFileType AdifType = new("ADIF log") { Patterns = ["*.adi", "*.adif"] };

    public LoggerWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is LoggerViewModel vm) vm.Dialogs = this;
        };
        Opened += (_, _) => this.FindControl<TextBox>("CallsignBox")?.Focus();
    }

    public async Task<string?> PickAdifToOpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import ADIF",
            AllowMultiple = false,
            FileTypeFilter = [AdifType, FilePickerFileTypes.All],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickAdifToSaveAsync(string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export ADIF",
            SuggestedFileName = suggestedName,
            DefaultExtension = "adi",
            FileTypeChoices = [AdifType],
        });
        return file?.TryGetLocalPath();
    }
}
