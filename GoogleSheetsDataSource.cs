using System.Text.Json;
using ThermistorMonitor.Core.Models;

namespace ThermistorMonitor.Core.DataSources;

/// <summary>
/// Polls a Google Sheet and turns each NEW row into a packet line, in the same format the
/// simulator and Bluetooth sources use:  T,&lt;ms&gt;,&lt;ratio&gt;
/// Assumed sheet layout (change BuildLine if yours differs):
///   column A = timestamp in ms, column B = ADC ratio 0..1, row 1 = headers.
/// Uses the Google Sheets API v4 with an API key; the sheet must be shared as
/// "Anyone with the link can view".
/// </summary>
public sealed class GoogleSheetsDataSource : IDataSource
{
    private readonly string _spreadsheetId;
    private readonly string _apiKey;
    private readonly string _range;            // e.g. "Sheet1!A2:B" (skips the header row)
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private int _rowsSeen;                     // how many rows we have already turned into packets
    private bool _firstPoll = true;

    public event EventHandler<RawPacket>? PacketReceived;
    /// <summary>For the connection text on screen: errors, "Polling sheet...", etc.</summary>
    public event EventHandler<string>? StatusChanged;

    /// <summary>How often the sheet is checked. Sheets cannot push, so we poll.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>False: ignore rows already in the sheet at Start and only report new ones.
    /// True: replay every existing row first (handy for testing with a pre-filled sheet).</summary>
    public bool ReplayExistingRows { get; set; } = false;

    public GoogleSheetsDataSource(string spreadsheetId, string apiKey, string range, HttpClient? httpClient = null)
    {
        _spreadsheetId = spreadsheetId;
        _apiKey = apiKey;
        _range = range;
        _ownsHttp = httpClient == null;
        _http = httpClient ?? new HttpClient();
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_cts != null) return;
            _rowsSeen = 0;
            _firstPoll = true;
            _cts = new CancellationTokenSource();
            _ = RunAsync(_cts.Token);
        }
        Status("Polling sheet...");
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
            do
            {
                await PollOnceAsync(ct);   // poll right away, then once per Interval
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { /* normal stop */ }
    }

    private async Task PollOnceAsync(CancellationToken ct)
    {
        try
        {
            // UNFORMATTED_VALUE avoids locale problems (e.g. "0,512" with a comma) in the sheet.
            string url = $"https://sheets.googleapis.com/v4/spreadsheets/{_spreadsheetId}" +
                         $"/values/{Uri.EscapeDataString(_range)}" +
                         $"?valueRenderOption=UNFORMATTED_VALUE&key={_apiKey}";

            using var response = await _http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));

            // An empty sheet has no "values" property at all.
            var rows = doc.RootElement.TryGetProperty("values", out var values)
                ? values.EnumerateArray().ToList()
                : new List<JsonElement>();

            if (_firstPoll)
            {
                _firstPoll = false;
                if (!ReplayExistingRows) { _rowsSeen = rows.Count; return; }   // skip history
            }

            for (int i = _rowsSeen; i < rows.Count; i++)
            {
                string? line = BuildLine(rows[i]);
                if (line != null)
                    PacketReceived?.Invoke(this, new RawPacket(line, DateTime.UtcNow));
            }
            _rowsSeen = rows.Count;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // Report and keep polling. If the sheet stays unreachable, no packets arrive
            // and the stale timer shows STALE, just like lost Bluetooth packets.
            Status("Sheet error: " + ex.Message);
        }
    }

    /// <summary>Turns one sheet row into a packet line. Returns null for rows we cannot use.</summary>
    private static string? BuildLine(JsonElement row)
    {
        var cells = row.EnumerateArray().Select(CellText).ToArray();

        //Bangle layout: A=ms, B=RawPPG, C=vcPPG, D=BPM, E=ThermistorC
        if (cells.Length >= 5 && cells.Take(5).All(c => c.Length > 0))
        {
            return $"B,{cells[0]},{cells[1]},{cells[2]},{cells[3]},{cells[4]}";
        }

        //Original thermistor Layout: A=ms, B=ratio
        if (cells.Length < 2 || cells[0].Length == 0 || cells[1].Length == 0) return null;
        return $"T,{cells[0]},{cells[1]}";
    }

    // Unformatted numbers arrive as JSON numbers, text as JSON strings; GetRawText keeps
    // numbers in invariant form (decimal point, never a comma).
    private static string CellText(JsonElement cell) =>
        cell.ValueKind == JsonValueKind.String ? cell.GetString() ?? "" : cell.GetRawText();

    private void Status(string text) => StatusChanged?.Invoke(this, text);

    public void Dispose()
    {
        Stop();
        if (_ownsHttp) _http.Dispose();
    }
}
