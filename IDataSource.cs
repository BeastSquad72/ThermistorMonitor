using ThermistorMonitor.Core.Models;

namespace ThermistorMonitor.Core.DataSources;

/// <summary>
/// Anything that can produce raw packet lines. The ViewModel only knows this
/// interface, so Simulated and Bluetooth sources can be swapped freely.
/// </summary>
public interface IDataSource : IDisposable
{
    event EventHandler<RawPacket>? PacketReceived;
    void Start();
    void Stop();
}
 