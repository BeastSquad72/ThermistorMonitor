using ThermistorMonitor.Core.DataSources;
using ThermistorMonitor.Core.Models;
using Xunit;

namespace ThermistorMonitor.Tests;

public class SimulatedDataSourceTests
{
    private static async Task<List<RawPacket>> Collect(SimulatedDataSource src, TimeSpan duration)
    {
        var packets = new List<RawPacket>();
        src.PacketReceived += (_, p) => { lock (packets) packets.Add(p); };
        src.Start();
        await Task.Delay(duration);
        src.Stop();
        lock (packets) return packets.ToList();
    }

    [Fact]
    public async Task Normal_mode_emits_packets_in_expected_format()
    {
        var src = new SimulatedDataSource { Interval = TimeSpan.FromMilliseconds(50) };
        var packets = await Collect(src, TimeSpan.FromMilliseconds(400));

        Assert.NotEmpty(packets);
        Assert.All(packets, p => Assert.StartsWith("T,", p.Line));
    }

    [Fact]
    public async Task Packet_loss_mode_sends_nothing()
    {
        var src = new SimulatedDataSource { Interval = TimeSpan.FromMilliseconds(50), Mode = SimulationMode.PacketLoss };
        var packets = await Collect(src, TimeSpan.FromMilliseconds(400));

        Assert.Empty(packets);
    }

    [Fact]
    public async Task Open_circuit_sends_zero_ratio_and_short_circuit_sends_one()
    {
        var open = new SimulatedDataSource { Interval = TimeSpan.FromMilliseconds(50), Mode = SimulationMode.OpenCircuit };
        var shortC = new SimulatedDataSource { Interval = TimeSpan.FromMilliseconds(50), Mode = SimulationMode.ShortCircuit };

        var o = await Collect(open, TimeSpan.FromMilliseconds(300));
        var s = await Collect(shortC, TimeSpan.FromMilliseconds(300));

        Assert.All(o, p => Assert.EndsWith(",0.00000", p.Line));
        Assert.All(s, p => Assert.EndsWith(",1.00000", p.Line));
    }
}
