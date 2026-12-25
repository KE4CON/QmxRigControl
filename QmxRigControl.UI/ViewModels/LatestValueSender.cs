namespace QmxRigControl.UI.ViewModels;

/// <summary>
/// Sends only the newest value of a slider: while one send is in flight, later values replace each
/// other and the last one is sent when the first finishes. Keeps a dragged slider from queueing dozens
/// of CAT commands. Used on the UI thread only.
/// </summary>
public sealed class LatestValueSender<T>
{
    private bool _busy;
    private bool _hasPending;
    private T _pending = default!;

    public async void Send(T value, Func<T, Task> send)
    {
        if (_busy)
        {
            _pending = value;
            _hasPending = true;
            return;
        }
        _busy = true;
        try
        {
            T current = value;
            while (true)
            {
                await send(current); // send() reports its own errors (RunAsync)
                if (!_hasPending) break;
                current = _pending;
                _hasPending = false;
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
