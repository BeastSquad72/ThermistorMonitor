using System.Collections.Generic;
using System.Linq;

namespace ThermistorMonitor.App.Data
{
    // Splits raw PPG into a slow baseline (DC) and the pulsatile part (AC)
    public sealed class PpgAnalyzer
    {
        private const double Alpha = 0.02;      // ~2 s baseline at 25 Hz
        private const int WindowSamples = 75;   // 3 s at 25 Hz
        private readonly Queue<double> _acWindow = new();
        private double _dc;
        private bool _started;

        public double DeltaPercent { get; private set; }     // AC as % of baseline: blood volume change
        public double PerfusionIndex { get; private set; }   // pulse amplitude as % of baseline

        public void Add(double raw)
        {
            if (!_started) { _dc = raw; _started = true; }
            _dc += (raw - _dc) * Alpha;
            double ac = raw - _dc;

            DeltaPercent = _dc != 0 ? ac / _dc * 100 : 0;
            _acWindow.Enqueue(ac);
            if (_acWindow.Count > WindowSamples) _acWindow.Dequeue();
            PerfusionIndex = _dc != 0 ? (_acWindow.Max() - _acWindow.Min()) / _dc * 100 : 0;
        }

        public void Reset() { _acWindow.Clear(); _started = false; DeltaPercent = 0; PerfusionIndex = 0; }
    }
}
