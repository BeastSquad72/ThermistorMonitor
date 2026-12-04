using System;
using System.Windows;
using System.Windows.Media;

namespace ThermistorMonitor.App.Controls
{
    public sealed class WaveformControl : FrameworkElement
    {
        private double[] _buf = new double[250];
        private int _n;

        public Brush Stroke { get; set; } = Brushes.LimeGreen;
        public double MinSpan { get; set; } = 1.0;   // smallest vertical range shown

        public int Capacity
        {
            get => _buf.Length;
            set { _buf = new double[Math.Max(10, value)]; _n = 0; InvalidateVisual(); }
        }

        public void Add(double v)
        {
            if (_n == _buf.Length) { Array.Copy(_buf, 1, _buf, 0, _n - 1); _n--; }
            _buf[_n++] = v;
            InvalidateVisual();
        }

        public void Clear() { _n = 0; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
            if (_n < 2 || w < 10 || h < 10) return;

            double min = double.MaxValue, max = double.MinValue;
            for (int i = 0; i < _n; i++) { min = Math.Min(min, _buf[i]); max = Math.Max(max, _buf[i]); }
            double span = Math.Max(max - min, MinSpan) * 1.15;
            double mid = (max + min) / 2;
            min = mid - span / 2;

            var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(50, 50, 50)), 1);
            for (int k = 1; k < 4; k++)
                dc.DrawLine(gridPen, new Point(0, h * k / 4), new Point(w, h * k / 4));

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                for (int i = 0; i < _n; i++)
                {
                    var p = new Point(w * i / (_buf.Length - 1), h - (_buf[i] - min) / span * h);
                    if (i == 0) ctx.BeginFigure(p, false, false); else ctx.LineTo(p, true, false);
                }
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(Stroke, 1.5), geo);
        }
    }
}
