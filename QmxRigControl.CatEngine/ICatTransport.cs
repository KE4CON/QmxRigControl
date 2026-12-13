namespace QmxRigControl.CatEngine;

/// <summary>
/// The physical connection to the radio (USB virtual COM port, or a simulated radio in demo mode
/// and tests). CatEngine and RigModel never touch System.IO.Ports directly, so everything above this
/// interface can be tested without a radio attached (standard P7).
/// </summary>
public interface ICatTransport : IAsyncDisposable
{
    bool IsOpen { get; }

    /// <summary>Raised on a background thread with the raw bytes the radio sent.</summary>
    event EventHandler<byte[]>? DataReceived;

    Task OpenAsync(CancellationToken ct = default);
    Task CloseAsync();
    Task WriteAsync(byte[] data, CancellationToken ct = default);
}
