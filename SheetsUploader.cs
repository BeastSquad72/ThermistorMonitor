using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace ThermistorMonitor.App.Data
{
    // Test helper: posts samples to the Apps Script web app, the same way
    // the browser bridge page will do with real watch data.
    public sealed class SheetsUploader : IDisposable
    {
        private readonly string _execUrl;
        private readonly HttpClient _http = new();
        private readonly ConcurrentQueue<object> _queue = new();
        private readonly System.Timers.Timer _flushTimer;
        private readonly TimeSpan _minGap = TimeSpan.FromSeconds(1); // same as the watch's SEND_MS
        private DateTime _lastQueued = DateTime.MinValue;
        private IBangleDataSource? _source;

        public event Action<string>? StatusChanged;

        public SheetsUploader(string execUrl)
        {
            _execUrl = execUrl;
            _flushTimer = new System.Timers.Timer(5000);   // send a batch every 5 s
            _flushTimer.Elapsed += async (_, _) => await FlushAsync();
        }

        public void Attach(IBangleDataSource source)
        {
            _source = source;
            source.SampleReceived += OnSample;
            _flushTimer.Start();
        }

        public void Detach()
        {
            _flushTimer.Stop();
            if (_source != null) _source.SampleReceived -= OnSample;
            _source = null;
        }

        private void OnSample(BangleSample s)
        {
            if (s.Timestamp - _lastQueued < _minGap) return;   // 25 Hz -> 1 row per second
            _lastQueued = s.Timestamp;
            _queue.Enqueue(new
            {
                t = new DateTimeOffset(s.Timestamp).ToUnixTimeMilliseconds(),
                raw = s.RawPpg,
                vc = s.VcPpg,
                bpm = s.Bpm,
                temp = s.ThermistorC
            });
        }

        private async Task FlushAsync()
        {
            var rows = new List<object>();
            while (_queue.TryDequeue(out var r)) rows.Add(r);
            if (rows.Count == 0) return;
            try
            {
                var body = new StringContent(JsonSerializer.Serialize(rows), Encoding.UTF8, "text/plain");
                var resp = await _http.PostAsync(_execUrl, body);
                StatusChanged?.Invoke(resp.IsSuccessStatusCode
                    ? $"Sent {rows.Count} rows to Google Sheets"
                    : $"Sheets upload failed: {(int)resp.StatusCode}");
            }
            catch (Exception ex) { StatusChanged?.Invoke("Sheets upload error: " + ex.Message); }
        }

        public void Dispose() { Detach(); _flushTimer.Dispose(); _http.Dispose(); }
    }
}