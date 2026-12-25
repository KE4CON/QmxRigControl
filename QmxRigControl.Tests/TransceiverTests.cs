using QmxRigControl.CatEngine;
using QmxRigControl.RigModel;

namespace QmxRigControl.Tests;

/// <summary>Transceiver against the simulated radio. Timing-dependent, so in the SerialIo collection
/// (QA.md: non-parallel, generous timeouts).</summary>
[Collection("SerialIo")]
public class TransceiverTests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(5);

    private static async Task<(Transceiver, SimulatedRadioTransport)> Connect(RadioFamily family)
    {
        var radio = new SimulatedRadioTransport(family);
        var rig = new Transceiver(radio, Generous);
        await rig.ConnectAsync();
        return (rig, radio);
    }

    [Fact]
    public async Task IdentifiesQmxAndReadsState()
    {
        var (rig, _) = await Connect(RadioFamily.Qmx);
        Assert.Equal(RadioFamily.Qmx, rig.Firmware!.Family);
        Assert.Same(RadioCapabilities.Qmx, rig.Capabilities);
        Assert.Equal(7_030_000, rig.State.VfoAHz);
        Assert.Equal(7_074_000, rig.State.VfoBHz);
        Assert.Equal(OperatingMode.Cw, rig.State.Mode);
        Assert.Equal(22.75, rig.State.AfGainDb);
        Assert.Equal(63, rig.State.RfGainDb);
        Assert.Equal(18, rig.State.KeyerWpm);
        Assert.Equal(30, rig.State.SMeterDb);
        Assert.Null(rig.State.Swr);
        Assert.NotNull(rig.State.LcdText);
    }

    [Fact]
    public async Task IdentifiesQdxAndSkipsQmxOnlyCommands()
    {
        var (rig, radio) = await Connect(RadioFamily.Qdx);
        Assert.Equal(RadioFamily.Qdx, rig.Firmware!.Family);
        Assert.Equal(OperatingMode.Usb, rig.State.Mode);
        Assert.Null(rig.State.SMeterDb);
        Assert.DoesNotContain(radio.Received, c => c.StartsWith("SM") || c.StartsWith("RG") || c.StartsWith("KS") || c.StartsWith("LC"));
    }

    [Fact]
    public async Task SetFrequencyReachesRadio()
    {
        var (rig, radio) = await Connect(RadioFamily.Qmx);
        await rig.SetFrequencyAsync(14_060_000);
        Assert.Equal(14_060_000, radio.VfoAHz);
        Assert.Contains("FA00014060000;", radio.Received);
        Assert.Equal(14_060_000, rig.State.VfoAHz);
    }

    [Theory]
    [InlineData(RadioFamily.Qmx)]
    [InlineData(RadioFamily.Qdx)]
    public async Task IqModeTurnsOnAndOffOnBothRadios(RadioFamily family)
    {
        var (rig, radio) = await Connect(family);
        await rig.SetIqModeAsync(true);
        Assert.True(radio.IqMode);
        Assert.True(rig.State.IqMode);
        Assert.Contains("Q91;", radio.Received);
        await rig.SetIqModeAsync(false);
        Assert.False(radio.IqMode);
        Assert.Contains("Q90;", radio.Received);
    }

    [Theory]
    [InlineData(150, 150)]
    [InlineData(-420, -420)]
    [InlineData(0, 0)]
    public async Task RitOffsetClearsThenSets(int hz, int expected)
    {
        var (rig, radio) = await Connect(RadioFamily.Qmx);
        radio.RitHz = 300; // left over from before: must not add up
        await rig.SetRitOffsetAsync(hz);
        Assert.Equal(expected, radio.RitHz);
        Assert.True(radio.RitOn);
        Assert.Equal(expected, rig.State.RitOffsetHz);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => rig.SetRitOffsetAsync(1_000));
    }

    [Fact]
    public async Task QdxRefusesCwBeforeSending()
    {
        var (rig, _) = await Connect(RadioFamily.Qdx);
        // QDX refuses CW; the model refuses it before the radio does.
        await Assert.ThrowsAsync<NotSupportedException>(() => rig.SetModeAsync(OperatingMode.Cw));
    }

    [Fact]
    public async Task RadioErrorReplySurfacesAsCatException()
    {
        var (rig, radio) = await Connect(RadioFamily.Qmx);
        radio.Refuse.Add(CatCommands.RfGain);
        var ex = await Assert.ThrowsAsync<CatException>(() => rig.SetRfGainAsync(40));
        Assert.Contains("RG40", ex.Message);
        Assert.Equal(63, rig.State.RfGainDb); // state unchanged when the radio refuses
    }

    [Fact]
    public async Task TransmitIsLockedUntilAllowed()
    {
        var (rig, radio) = await Connect(RadioFamily.Qmx);
        await Assert.ThrowsAsync<TransmitNotAllowedException>(() => rig.SetTransmitAsync(true));
        await Assert.ThrowsAsync<TransmitNotAllowedException>(() => rig.SendCwAsync("TEST"));
        Assert.False(radio.Transmitting);
        Assert.DoesNotContain(radio.Received, c => c.StartsWith("TQ1") || c.StartsWith("KY "));

        rig.TransmitAllowed = true;
        await rig.SetTransmitAsync(true);
        Assert.True(radio.Transmitting);
    }

    [Fact]
    public async Task UnkeyIsAlwaysAllowed()
    {
        var (rig, radio) = await Connect(RadioFamily.Qmx);
        await rig.SetTransmitAsync(false);
        Assert.Contains("TQ0;", radio.Received);
    }

    [Fact]
    public async Task SendsCwWhenAllowed()
    {
        var (rig, radio) = await Connect(RadioFamily.Qmx);
        rig.TransmitAllowed = true;
        await rig.SendCwAsync("cq pota");
        Assert.Equal("CQ POTA", radio.LastCwSent);
    }

    [Fact]
    public async Task PollingPicksUpChangesMadeOnTheRadio()
    {
        var (rig, radio) = await Connect(RadioFamily.Qmx);
        var seen = new TaskCompletionSource<RadioState>(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.StateChanged += (_, s) => { if (s.VfoAHz == 10_116_000) seen.TrySetResult(s); };
        radio.VfoAHz = 10_116_000; // operator turns the knob
        rig.StartPolling(TimeSpan.FromMilliseconds(20));
        var state = await seen.Task.WaitAsync(Generous);
        Assert.Equal(10_116_000, state.VfoAHz);
        await rig.StopPollingAsync();
    }

    [Fact]
    public async Task PollingRaisesCwDecoderText()
    {
        var (rig, radio) = await Connect(RadioFamily.Qmx);
        var got = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.CwDecoded += (_, t) => got.TrySetResult(t);
        radio.CwDecoded = "CQ DE W1AW";
        rig.StartPolling(TimeSpan.FromMilliseconds(20));
        Assert.Equal("CQ DE W1AW", await got.Task.WaitAsync(Generous));
        await rig.StopPollingAsync();
    }

    [Fact]
    public async Task NoReplyTimesOut()
    {
        var silent = new SilentTransport();
        var rig = new Transceiver(silent, TimeSpan.FromMilliseconds(200));
        var ex = await Assert.ThrowsAsync<CatException>(() => rig.ConnectAsync());
        Assert.Contains("No reply", ex.Message);
    }

    [Fact]
    public async Task WrongRadioIsRejected()
    {
        var other = new FixedReplyTransport("ID019;");
        var rig = new Transceiver(other, Generous);
        await Assert.ThrowsAsync<CatException>(() => rig.ConnectAsync());
    }

    [Fact]
    public async Task SimulatedRadioNeverReordersReplies()
    {
        // Regression: replies to separate writes must arrive in write order, as on a real serial port.
        var radio = new SimulatedRadioTransport(RadioFamily.Qmx);
        await radio.OpenAsync();
        var parser = new CatFrameParser();
        var seen = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const int Rounds = 300;
        radio.DataReceived += (_, b) =>
        {
            lock (seen)
            {
                foreach (var r in parser.Feed(b)) seen.Add(r.Command);
                if (seen.Count == Rounds * 2) done.TrySetResult();
            }
        };
        radio.Refuse.Add(CatCommands.RfGain);
        for (int i = 0; i < Rounds; i++)
        {
            await radio.WriteAsync(CatCommandBuilder.SetRfGain(40));          // answered "?;"
            await radio.WriteAsync(CatCommandBuilder.Get(CatCommands.Identity)); // answered "ID020;"
        }
        await done.Task.WaitAsync(Generous);
        for (int i = 0; i < Rounds; i++)
        {
            Assert.Equal("?", seen[2 * i]);
            Assert.Equal("ID", seen[2 * i + 1]);
        }
    }

    private sealed class SilentTransport : ICatTransport
    {
        public bool IsOpen { get; private set; }
        public event EventHandler<byte[]>? DataReceived { add { } remove { } }
        public Task OpenAsync(CancellationToken ct = default) { IsOpen = true; return Task.CompletedTask; }
        public Task CloseAsync() { IsOpen = false; return Task.CompletedTask; }
        public Task WriteAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FixedReplyTransport(string reply) : ICatTransport
    {
        public bool IsOpen { get; private set; }
        public event EventHandler<byte[]>? DataReceived;
        public Task OpenAsync(CancellationToken ct = default) { IsOpen = true; return Task.CompletedTask; }
        public Task CloseAsync() { IsOpen = false; return Task.CompletedTask; }
        public Task WriteAsync(byte[] data, CancellationToken ct = default)
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes(reply);
            _ = Task.Run(() => DataReceived?.Invoke(this, bytes));
            return Task.CompletedTask;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

[CollectionDefinition("SerialIo", DisableParallelization = true)]
public class SerialIoCollection;
