using Avalonia.Threading;

namespace QmxRigControl.UI.ViewModels;

/// <summary>Moves work onto the UI thread. An interface so view-model tests can run without Avalonia.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}

/// <summary>Runs the action immediately (tests).</summary>
public sealed class ImmediateUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}
