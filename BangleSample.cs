using System;

namespace ThermistorMonitor.App.Data
{
    // One sample, matching the fields shown in the Bangle.js 2 viewer
    public record BangleSample(
        DateTime Timestamp,
        int RawPpg,          // raw PPG value
        double VcPpg,        // voltage/current PPG signal
        int Bpm,             // beats per minute
        double ThermistorC,  // thermistor temperature in °C
        double Spo2 = double.NaN);  //NaN = not available

    public enum DataSourceKind { Simulated, Bluetooth, GoogleSheets }

    // Bluetooth and Google Sheets readers implement this too,
    // so the UI doesn't care where samples come from
    public interface IBangleDataSource
    {
        event Action<BangleSample> SampleReceived;
        void Start();
        void Stop();
    }

    public sealed class SimulatedBangleSource : IBangleDataSource
    {
        public event Action<BangleSample> SampleReceived;

        private readonly System.Timers.Timer _timer;
        private readonly Random _rng = new();
        private double _t;                 // seconds elapsed
        private double _phase;             // pulse phase (radians)
        private double _targetBpm = 72;
        private double _bpm = 72;
        private double _tempC = 33.0;
        private const double SampleHz = 25; // Bangle HRM-raw runs around 25 Hz
        private double _spo2 = 97.5;

        public SimulatedBangleSource()
        {
            _timer = new System.Timers.Timer(1000.0 / SampleHz);
            _timer.Elapsed += (_, _) => Tick();
        }

        public void Start() => _timer.Start();
        public void Stop() => _timer.Stop();

        private void Tick()
        {
            double dt = 1.0 / SampleHz;
            _t += dt;

            // bpm wanders slowly toward a moving target
            if (_rng.NextDouble() < 0.01)
                _targetBpm = Math.Clamp(_targetBpm + _rng.Next(-6, 7), 55, 120);
            _bpm += (_targetBpm - _bpm) * 0.02;

            // pulse waveform: fundamental + dicrotic-notch harmonic
            _phase += 2 * Math.PI * (_bpm / 60.0) * dt;
            double pulse = Math.Sin(_phase) + 0.35 * Math.Sin(2 * _phase + 0.8);
            double noise = (_rng.NextDouble() - 0.5) * 0.08;

            int raw = (int)(32000 + 1500 * (pulse + noise));   // raw PPG counts
            double vcPpg = 1.65 + 0.25 * (pulse + noise);      // volts, centered mid-rail

            // thermistor: slow drift plus small noise
            _tempC += (_rng.NextDouble() - 0.5) * 0.02;
            _tempC = Math.Clamp(_tempC, 30.0, 38.0);

            _spo2 += (_rng.NextDouble() - 0.5) * 0.05;
            _spo2 = Math.Clamp(_spo2, 94.0, 100.0);

            SampleReceived?.Invoke(new BangleSample(
                DateTime.Now, raw, vcPpg, (int)Math.Round(_bpm), Math.Round(_tempC, 2),Math.Round(_spo2,1)));
        }
    }
}