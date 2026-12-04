using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using ThermistorMonitor.Core.DataSources;
using ThermistorMonitor.Core.Models;

namespace ThermistorMonitor.App.DataSources;

/// <summary>
/// Receives text lines from a Bangle.js 2 over BLE using the Nordic UART Service
/// (what Espruino's Bluetooth.println() writes to).
/// Lives in the App project because it uses Windows-only Bluetooth APIs.
/// </summary>
public sealed class BluetoothDataSource : IDataSource
{
    private static readonly Guid NusService = Guid.Parse("6e400001-b5a3-f393-e0a9-e50e24dcca9e");
    private static readonly Guid NusTx      = Guid.Parse("6e400003-b5a3-f393-e0a9-e50e24dcca9e"); // device -> PC (notify)

    private readonly string _namePrefix;
    private readonly StringBuilder _buffer = new();
    private BluetoothLEAdvertisementWatcher? _watcher;
    private BluetoothLEDevice? _device;
    private GattCharacteristic? _tx;

    public event EventHandler<RawPacket>? PacketReceived;
    /// <summary>For the Bluetooth connection panel: "Scanning...", "Connected", errors, etc.</summary>
    public event EventHandler<string>? StatusChanged;

    public BluetoothDataSource(string deviceNamePrefix = "Bangle.js") => _namePrefix = deviceNamePrefix;

    public void Start()
    {
        if (_watcher != null) return;
        _watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        _watcher.Received += OnAdvertisement;
        _watcher.Start();
        Status("Scanning for " + _namePrefix + "...");
    }

    public void Stop()
    {
        if (_watcher != null)
        {
            _watcher.Received -= OnAdvertisement;
            _watcher.Stop();
            _watcher = null;
        }
        Disconnect();
        Status("Stopped");
    }

    private async void OnAdvertisement(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        if (!args.Advertisement.LocalName.StartsWith(_namePrefix, StringComparison.OrdinalIgnoreCase)) return;

        sender.Stop();                       // found it; stop scanning
        _watcher = null;
        try { await ConnectAsync(args.BluetoothAddress); }
        catch (Exception ex) { Status("Connect failed: " + ex.Message); }
    }

    private async Task ConnectAsync(ulong address)
    {
        Status("Connecting...");
        _device = await BluetoothLEDevice.FromBluetoothAddressAsync(address)
                  ?? throw new InvalidOperationException("Device not reachable");
        _device.ConnectionStatusChanged += (d, _) =>
        {
            if (d.ConnectionStatus == BluetoothConnectionStatus.Disconnected) Status("Disconnected");
        };

        var svc = await _device.GetGattServicesForUuidAsync(NusService);
        if (svc.Status != GattCommunicationStatus.Success || svc.Services.Count == 0)
            throw new InvalidOperationException("Nordic UART service not found");

        var chars = await svc.Services[0].GetCharacteristicsForUuidAsync(NusTx);
        if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics.Count == 0)
            throw new InvalidOperationException("UART TX characteristic not found");

        _tx = chars.Characteristics[0];
        _tx.ValueChanged += OnValueChanged;
        var result = await _tx.WriteClientCharacteristicConfigurationDescriptorAsync(
            GattClientCharacteristicConfigurationDescriptorValue.Notify);
        if (result != GattCommunicationStatus.Success)
            throw new InvalidOperationException("Could not enable notifications: " + result);

        Status("Connected to " + _device.Name);
    }

    // BLE notifications arrive in ~20-byte chunks, so buffer until a full line is present.
    private void OnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        using var reader = DataReader.FromBuffer(args.CharacteristicValue);
        var bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);

        lock (_buffer)
        {
            _buffer.Append(Encoding.UTF8.GetString(bytes));
            int nl;
            while ((nl = IndexOfNewline()) >= 0)
            {
                string line = _buffer.ToString(0, nl).Trim('\r');
                _buffer.Remove(0, nl + 1);
                if (line.Length > 0)
                    PacketReceived?.Invoke(this, new RawPacket(line, DateTime.UtcNow));
            }
        }
    }

    private int IndexOfNewline()
    {
        for (int i = 0; i < _buffer.Length; i++) if (_buffer[i] == '\n') return i;
        return -1;
    }

    private void Disconnect()
    {
        if (_tx != null) { _tx.ValueChanged -= OnValueChanged; _tx = null; }
        _device?.Dispose();
        _device = null;
        lock (_buffer) _buffer.Clear();
    }

    private void Status(string text) => StatusChanged?.Invoke(this, text);

    public void Dispose() => Stop();
}
