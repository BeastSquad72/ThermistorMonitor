
using ThermistorMonitor.Core.DataSources;
using ThermistorMonitor.Core.Models;
using Xunit;

namespace ThermistorMonitor.Tests;

public class FileTailDataSourceTests
{
    private static (FileTailDataSource src, List<RawPacket> packets) Create(string path, bool fromStart = false)
    {
        var packets = new List<RawPacket>();
        var src = new FileTailDataSource(path) { PollInterval = TimeSpan.FromMilliseconds(50), ReadFromStart = fromStart };
        src.PacketReceived += (_, p) => { lock (packets) packets.Add(p); };
        return (src, packets);
    }

    private static int Count(List<RawPacket> packets) { lock (packets) return packets.Count; }

    [Fact]
    public async Task Lines_appended_after_start_are_received()
    {
        string path = Path.GetTempFileName();
        try
        {
            var (src, packets) = Create(path);
            src.Start();
            File.AppendAllText(path, "T,1,0.50000\nT,2,0.60000\n");
            await Task.Delay(500);
            src.Stop();

            Assert.Equal(2, Count(packets));
            Assert.Equal("T,1,0.50000", packets[0].Line);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Half_written_line_waits_for_its_newline()
    {
        string path = Path.GetTempFileName();
        try
        {
            var (src, packets) = Create(path);
            src.Start();
            File.AppendAllText(path, "T,1,0.50000\nT,2,0.");
            await Task.Delay(400);
            Assert.Equal(1, Count(packets));          // incomplete second line not sent yet

            File.AppendAllText(path, "60000\n");
            await Task.Delay(400);
            src.Stop();

            Assert.Equal(2, Count(packets));
            Assert.Equal("T,2,0.60000", packets[1].Line);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Restarted_file_is_read_again_from_the_top()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "T,1,0.50000\nT,2,0.60000\n");
            var (src, packets) = Create(path, fromStart: true);
            src.Start();
            await Task.Delay(400);
            Assert.Equal(2, Count(packets));

            File.WriteAllText(path, "T,9,0.5\n");      // shorter than before = the writer restarted
            await Task.Delay(400);
            src.Stop();

            Assert.Equal(3, Count(packets));
            Assert.Equal("T,9,0.5", packets[2].Line);
        }
        finally { File.Delete(path); }
    }
}
