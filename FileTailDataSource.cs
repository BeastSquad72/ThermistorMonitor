using System.Text;
using ThermistorMonitor.Core.Models;

namespace ThermistorMonitor.Core.DataSources;

/// <summary>
/// Watches a text file that another program keeps appending to (for example the MATLAB script
/// ppg_simulator_live.m writing ppg_live_packets.txt) and raises PacketReceived for every NEW line.
/// Works like "tail -f". Each line should already be in packet format: T,&lt;ms&gt;,&lt;ratio&gt;
/// </summary>
public sealed class FileTailDataSource : IDataSource
{
    private readonly string _path;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private long _position;          // how many bytes of the file we have already handled
    private string _lastStatus = "";

    public event EventHandler<RawPacket>? PacketReceived;
    /// <summary>For the connection text on screen: "Watching...", "Waiting for file...", etc.</summary>
    public event EventHandler<string>? StatusChanged;

    /// <summary>How often the file is checked for new lines.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>False (default): ignore lines already in the file at Start, only report new ones.
    /// True: read the whole file first, then keep following it (useful for replaying a finished file).</summary>
    public bool ReadFromStart { get; set; }

    public FileTailDataSource(string path) => _path = path;

    public void Start()
    {
        lock (_lock)
        {
            if (_cts != null) return;
            _position = 0;
            if (!ReadFromStart)
            {
                try { if (File.Exists(_path)) _position = new FileInfo(_path).Length; }
                catch (IOException) { _position = 0; }
            }
            _lastStatus = "";
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => RunAsync(ct));   // background thread, so file reads never block the screen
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
            using var timer = new PeriodicTimer(PollInterval);
            do
            {
                PollOnce();
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { /* normal stop */ }
    }

    private void PollOnce()
    {
        string name = Path.GetFileName(_path);
        try
        {
            // FileShare.ReadWrite lets us read while MATLAB still has the file open for writing.
            using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Status("Watching " + name);

            // A shorter file than before means it was restarted (MATLAB script re-run): begin again at the top.
            if (fs.Length < _position) _position = 0;
            if (fs.Length == _position) return;

            fs.Seek(_position, SeekOrigin.Begin);
            var buffer = new byte[fs.Length - _position];
            fs.ReadExactly(buffer, 0, buffer.Length);

            // Only use complete lines. A half-written last line stays unread until its newline arrives.
            int lastNewline = Array.LastIndexOf(buffer, (byte)'\n');
            if (lastNewline < 0) return;

            string text = Encoding.UTF8.GetString(buffer, 0, lastNewline + 1);
            _position += lastNewline + 1;

            foreach (string raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.Length > 0)
                    PacketReceived?.Invoke(this, new RawPacket(line, DateTime.UtcNow));
            }
        }
        catch (FileNotFoundException) { Status("Waiting for file: " + name); }
        catch (DirectoryNotFoundException) { Status("Waiting for file: " + name); }
        catch (IOException) { /* file busy for a moment: try again on the next tick */ }
        catch (UnauthorizedAccessException) { /* same */ }
    }

    // Only reports a status when it changes, so the screen text is not rewritten every 200 ms.
    private void Status(string text)
    {
        if (text == _lastStatus) return;
        _lastStatus = text;
        StatusChanged?.Invoke(this, text);
    }

    public void Dispose() => Stop();
}
