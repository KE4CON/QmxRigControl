using QmxRigControl.CatEngine;

namespace QmxRigControl.RigModel;

/// <summary>
/// The only place a <see cref="Transceiver"/> is built, so the UI never constructs a CatEngine
/// transport itself (P7, and STACK-DOTNET "every construction site").
/// </summary>
public static class TransceiverFactory
{
    /// <summary>A real radio on a USB virtual COM port.</summary>
    public static Transceiver ForSerialPort(string portName) => new(new SerialCatTransport(portName));

    /// <summary>Demo mode: a simulated radio. It can never transmit on the air (P8).</summary>
    public static Transceiver ForDemo(RadioFamily family) => new(new SimulatedRadioTransport(family));

    public static IReadOnlyList<string> AvailableSerialPorts() => SerialCatTransport.AvailablePorts();
}
