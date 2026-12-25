namespace QmxRigControl.UI.ViewModels;

/// <summary>File open/save pickers, behind an interface so view-models stay testable (the window
/// supplies the Avalonia implementation).</summary>
public interface IFileDialogs
{
    Task<string?> PickAdifToOpenAsync();
    Task<string?> PickAdifToSaveAsync(string suggestedName);
}
