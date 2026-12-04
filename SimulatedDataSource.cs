using System.Globalization;
using ThermistorMonitor.Core.Models;

namespace ThermistorMonitor.Core.DataSources;

public enum SimulationMode { Normal, OpenCircuit, ShortCircuit, PacketLoss, Malformed }

/// <summary>
/// Generates packets like the Bangle.js would send, with noise and injectable faults.
/// Line format (ASSUMED, match it to the real firmware): T,&lt;ms&gt;,&lt;ratio&gt;
/// where ratio = ADC reading 0..1 from a divider: Vcc - thermistor - node - R_fixed - GND,
/// so ratio = R_fixed / (R_fixed + R_thermistor).
/// </summary>
public sealed class SimulatedDataSource : IDataSource
{
    // Move these to the Settings/Constants class so the converter shares them.
    private const double Beta = 3950.0;
    private const double R0 = 10_000.0;       // thermistor ohms at 25 C
    private const double RFixed = 10_000.0;
    private const double T0K = 298.15;

    private readonly Random _rng = new();
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private readonly DateTime _startedUtc = DateTime.UtcNow;

    public event EventHandler<RawPacket>? PacketReceived;

    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(1);
    public double TrueTemperatureC { get; set; } = 36.5;
    public double NoiseStdDevRatio { get; set; } = 0.0005;   // noise on the ADC ratio
    public SimulationMode Mode { get; set; } = SimulationMode.Normal;

    public void Start()
    {
        lock (_lock)
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            _ = RunAsync(_cts.Token);
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval);
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (Mode == SimulationMode.PacketLoss) continue;   // send nothing -> stale
                PacketReceived?.Invoke(this, new RawPacket(BuildLine(), DateTime.UtcNow));
            }
        }
        catch (OperationCanceledException) { /* normal stop */ }
    }

    private string BuildLine()
    {
        if (Mode == SimulationMode.Malformed) return "T,abc,???";

        long ms = (long)(DateTime.UtcNow - _startedUtc).TotalMilliseconds;
        double ratio = Mode switch
        {
            SimulationMode.OpenCircuit  => 0.0,   // thermistor open: R huge, node pulled to GND
            SimulationMode.ShortCircuit => 1.0,   // thermistor shorted: node at Vcc
            _ => RatioFromTemperature(TrueTemperatureC) + Gaussian() * NoiseStdDevRatio
        };
        ratio = Math.Clamp(ratio, 0.0, 1.0);
        return string.Create(CultureInfo.InvariantCulture, $"T,{ms},{ratio:F5}");
    }

    private static double RatioFromTemperature(double tempC)
    {
        double tK = tempC + 273.15;
        double rTherm = R0 * Math.Exp(Beta * (1.0 / tK - 1.0 / T0K));   // beta equation, solved for R
        return RFixed / (RFixed + rTherm);
    }

    private double Gaussian()   // Box-Muller
    {
        double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    public void Dispose() => Stop();
}
