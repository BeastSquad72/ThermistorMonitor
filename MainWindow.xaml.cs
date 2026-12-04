using System.Data;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ThermistorMonitor.App.Data;
using ThermistorMonitor.App.DataSources;
using ThermistorMonitor.Core.DataSources;
using ThermistorMonitor.Core.Models;

namespace ThermistorMonitor.App;

/// <summary>Temporary harness to prove the data sources work. Replaced by MainViewModel + the real screen.</summary>
public partial class MainWindow : Window
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(3);

    // Positions of the items in SourceBox (counting from 0). Must match the order in MainWindow.xaml.
    private const int SimulatedIndex = 0;
    private const int GoogleSheetsIndex = 2;
    private const int MatlabFileIndex = 3;

    private IDataSource? _source;
    private DateTime _lastPacketUtc;
    private readonly DispatcherTimer _staleTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    // Google Sheets settings, filled in by the pop-up form
    private string _sheetLink = "";
    private string _sheetId = "";
    private string _apiKey = "";
    private string _sheetRange = "Sheet1!A2:B";
    private string _execUrl = "";
    private SheetsUploader? _uploader;
    private long _lastShownMs;


    // MATLAB file source: the packet file chosen with the file picker
    private string _filePath = "";

    public MainWindow()
    {
        InitializeComponent();
        ModeBox.ItemsSource = Enum.GetValues<SimulationMode>();
        ModeBox.SelectedIndex = 0;

        _staleTimer.Tick += (_, _) =>
        {
            if (_source != null && DateTime.UtcNow - _lastPacketUtc > StaleAfter)
                SetBadge(ReadingStatus.Stale);
        };

        SetBadge(null);
    }

    // ---- source selection ---------------------------------------------------

    private const double BaseWidth = 940;      // normal window width (matches the XAML)
    private const double SheetsWidth = 1060;    // room for "Sheets settings..."
    private const double MatlabWidth = 1180;    // wide enough for Choose file... + checkbox
    private readonly PpgAnalyzer _ppg = new();
    private void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // This event can fire during InitializeComponent, before the controls exist
        if (!IsLoaded) return;

        int index = SourceBox.SelectedIndex;

        bool isSheets = index == GoogleSheetsIndex;
        bool isMatlab = index == MatlabFileIndex;

        SheetsSettingsButton.Visibility = isSheets ? Visibility.Visible : Visibility.Collapsed;
        FileButton.Visibility = isMatlab ? Visibility.Visible : Visibility.Collapsed;
        ReplayBox.Visibility = isMatlab ? Visibility.Visible : Visibility.Collapsed;

        // Expand the form for the sources that show extra controls
        Width = isMatlab ? MatlabWidth
              : isSheets ? SheetsWidth
              : BaseWidth;

        // The event fires once while the window is still loading, before these controls exist.
        if (SheetsSettingsButton == null || FileButton == null || ReplayBox == null) return;

        //index = SourceBox.SelectedIndex;
        SheetsSettingsButton.Visibility = index == GoogleSheetsIndex ? Visibility.Visible : Visibility.Collapsed;

        var fileVisibility = index == MatlabFileIndex ? Visibility.Visible : Visibility.Collapsed;
        FileButton.Visibility = fileVisibility;
        ReplayBox.Visibility = fileVisibility;

        // BeginInvoke lets the dropdown finish closing before a form or file picker opens.
        if (index == GoogleSheetsIndex)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!OpenSheetsDialog() && _sheetId.Length == 0)
                    SourceBox.SelectedIndex = SimulatedIndex;   // cancelled before anything was entered
            });
        }

    }

    // ---- Google Sheets form --------------------------------------------------

    private void SheetsSettings_Click(object sender, RoutedEventArgs e) => OpenSheetsDialog();

    /// <summary>Opens the pop-up form. Returns true if the user pressed OK.</summary>
    private bool OpenSheetsDialog()
    {
        var dlg = new GoogleSheetsDialog(_sheetLink, _apiKey, _sheetRange, _execUrl) { Owner = this };
        if (dlg.ShowDialog() != true) return false;

        _sheetLink = dlg.SheetLink;
        _sheetId = dlg.SheetId;
        _apiKey = dlg.ApiKey;
        _sheetRange = dlg.SheetRange;
        _execUrl = dlg.ExecUrl;
        StatusText.Text = "Google Sheet set. Press Start.";
        return true;
    }

    // ---- MATLAB file picker --------------------------------------------------

    private void ChooseFile_Click(object sender, RoutedEventArgs e) => ChooseFile();

    /// <summary>Lets the user pick the packet file MATLAB writes. Returns true if a file was chosen.</summary>
    private bool ChooseFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the packet file written by MATLAB (for example ppg_live_packets.txt)",
            Filter = "Packet files (*.txt)|*.txt|All files (*.*)|*.*",
            CheckFileExists = false   // allow choosing a file MATLAB has not created yet
        };
        if (dlg.ShowDialog(this) != true) return false;

        _filePath = dlg.FileName;
        StatusText.Text = "File set: " + Path.GetFileName(_filePath) + ". Press Start.";
        return true;
    }

    // ---- start / stop -------------------------------------------------------

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        Stop_Click(sender, e);
        PacketList.Items.Clear();
        _lastPacketUtc = DateTime.UtcNow;
        _lastShownMs = 0;

        int index = SourceBox.SelectedIndex;

        if (index == SimulatedIndex)
        {
            _lastShown = DateTime.MinValue;
            ResetReadouts();
            StartSimulated();
            //_source = new SimulatedDataSource { Mode = (SimulationMode)ModeBox.SelectedItem };
            StatusText.Text = "Simulated source running";
            _staleTimer.Start();
            return;
        }
        else if (index == GoogleSheetsIndex)
        {
            if (_sheetId.Length == 0 && !OpenSheetsDialog())
            {
                StatusText.Text = "Google Sheets settings are required";
                return;
            }

            var sheets = new GoogleSheetsDataSource(_sheetId, _apiKey, _sheetRange)
            {
                Interval = TimeSpan.FromSeconds(2),
                ReplayExistingRows = true // Change to false from live testing

            };

            sheets.StatusChanged += (_, s) => Dispatcher.BeginInvoke(() => StatusText.Text = s);
            _source = sheets;
        }
        else if (index == MatlabFileIndex)
        {
            if (_filePath.Length == 0)
            {
                StatusText.Text = "Choose the MATLAB packet file first";
                return;
            }

            var file = new FileTailDataSource(_filePath) { ReadFromStart = ReplayBox.IsChecked == true };
            file.StatusChanged += (_, s) => Dispatcher.BeginInvoke(() => StatusText.Text = s);
            _source = file;
        }
        else
        {
            var bt = new BluetoothDataSource();
            bt.StatusChanged += (_, s) => Dispatcher.BeginInvoke(() => StatusText.Text = s);
            _source = bt;
        }

        _source.PacketReceived += OnPacket;
        _source.Start();
        _staleTimer.Start();
    }

    
    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _staleTimer.Stop();
        StopSimulated();
        if (_source != null)
        {
            _source.PacketReceived -= OnPacket;
            _source.Dispose();
            _source = null;
            StatusText.Text = "Stopped";
        }
        SetBadge(null);
    }

    private IBangleDataSource? _bangleSource;

    private void StartSimulated()
    {
        _bangleSource = new SimulatedBangleSource();
        _bangleSource.SampleReceived += OnBangleSample;

        if (_execUrl.Length > 0)
        {
            _uploader = new SheetsUploader(_execUrl);
            _uploader.StatusChanged += s => Dispatcher.BeginInvoke(() => StatusText.Text = s);
            _uploader.Attach(_bangleSource);
        }

        _bangleSource.Start();
    }

    private void StopSimulated()
    {
        _uploader?.Dispose();
        _uploader = null;

        if (_bangleSource == null) return;
        _bangleSource.Stop();
        _bangleSource.SampleReceived -= OnBangleSample;
        _bangleSource = null;
        StatusText.Text = "Stopped";
    }
    /*private void StartSimulated()
    {
        _bangleSource = new SimulatedBangleSource();
        _bangleSource.SampleReceived += OnBangleSample;
        _bangleSource.Start();
    }

    private void StopSimulated()
    {
        if (_bangleSource == null) return;
        _bangleSource.Stop();
        _bangleSource.SampleReceived -= OnBangleSample;
        _bangleSource = null;
        StatusText.Text = "Stopped";
    }*/

    private void ResetReadouts()
    {
        // Original four readout blocks
        RawText.Text = "--";
        VcText.Text = "--";
        BpmText.Text = "--";
        TempText.Text = "--";

        // Waveform panels
        _ppg.Reset();
        PpgWave.Clear();
        SpO2Wave.Clear();
        TempWave.Clear();
        PpgValue.Text = "--";
        PpgSub.Text = "perfusion index";
        SpO2Value.Text = "--";
        TempValue.Text = "--";
    }

    // Runs on the timer thread, so marshal to the UI thread
    private void OnBangleSample(BangleSample s) => Dispatcher.BeginInvoke(() =>
    {
        _lastPacketUtc = DateTime.UtcNow;
        _ppg.Add(s.RawPpg);
        PpgWave.Add(_ppg.DeltaPercent);

        // Sampling-rate throttle
        if (DateTime.UtcNow - _lastShown < _sampleInterval) return;
        _lastShown = DateTime.UtcNow;

        RawText.Text = s.RawPpg.ToString();
        VcText.Text = s.VcPpg.ToString("F3");
        BpmText.Text = s.Bpm.ToString();
        TempText.Text = s.ThermistorC.ToString("F2");

        // Numbers and slow trends update at the selected interval
        PpgValue.Text = _ppg.PerfusionIndex.ToString("F1") + " %";
        PpgSub.Text = $"perfusion index, now {_ppg.DeltaPercent:+0.0;-0.0} %";
        TempValue.Text = s.ThermistorC.ToString("F2") + " °C";
        TempWave.Add(s.ThermistorC);
        if (!double.IsNaN(s.Spo2))
        {
            SpO2Value.Text = s.Spo2.ToString("F1") + " %";
            SpO2Wave.Add(s.Spo2);
        }

        PacketList.Items.Add($"{s.Timestamp:HH:mm:ss.fff}  {s.RawPpg},{s.VcPpg:F3},{s.Bpm},{s.ThermistorC:F2}");
        if (PacketList.Items.Count > 200) PacketList.Items.RemoveAt(0);
        PacketList.ScrollIntoView(PacketList.Items[^1]);

        SetBadge(ReadingStatus.Valid);
    });

    //Clears the data
    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        // Clear the packet list, whether it's filled directly or bound to a collection
        if (PacketList.ItemsSource is System.Collections.IList boundList && !boundList.IsReadOnly)
            boundList.Clear();
        else if (PacketList.ItemsSource == null)
            PacketList.Items.Clear();

        ResetReadouts();
        _lastShown = DateTime.MinValue;
    }

    // ---- packets and status badge ------------------------------------------

    private void OnPacket(object? sender, RawPacket p) => Dispatcher.BeginInvoke(() =>
    {
        _lastPacketUtc = DateTime.UtcNow;

        // Bangle rows from the Google Sheet ("B,ms,raw,vc,bpm,temp").
        // Keep this block if you added it earlier; otherwise leave it out.
        if (p.Line.StartsWith("B,"))
        {
            ShowBangleLine(p.Line);
            return;
        }

        // Sampling-rate throttle for the list. The MATLAB file source skips the throttle,
        // so every line in the file is shown.
        bool showAll = SourceBox.SelectedIndex == MatlabFileIndex;
        if (showAll || DateTime.UtcNow - _lastShown >= _sampleInterval)
        {
            _lastShown = DateTime.UtcNow;

            PacketList.Items.Add($"{p.ReceivedUtc.ToLocalTime():HH:mm:ss.fff}  {p.Line}");
            if (PacketList.Items.Count > 200) PacketList.Items.RemoveAt(0);
            PacketList.ScrollIntoView(PacketList.Items[^1]);
        }

        // PLACEHOLDER until PacketParser + ReadingValidator exist:
        // a ratio pinned at 0 or 1 means open/short circuit.
        string last = p.Line[(p.Line.LastIndexOf(',') + 1)..];
        if (double.TryParse(last, NumberStyles.Float, CultureInfo.InvariantCulture, out double ratio))
            SetBadge(ratio <= 0.0 || ratio >= 1.0 ? ReadingStatus.SensorFault : ReadingStatus.Valid);
    });

    /*private void OnPacket(object? sender, RawPacket p) => Dispatcher.BeginInvoke(() =>
    {
        _lastPacketUtc = DateTime.UtcNow;

        if (p.Line.StartsWith("B,"))
        {
            ShowBangleLine(p.Line);
            return;
        }

        // Sampling-rate throttle: only the list is limited
        if (DateTime.UtcNow - _lastShown >= _sampleInterval)
        {
            _lastShown = DateTime.UtcNow;

            PacketList.Items.Add($"{p.ReceivedUtc.ToLocalTime():HH:mm:ss.fff}  {p.Line}");
            if (PacketList.Items.Count > 200) PacketList.Items.RemoveAt(0);
            PacketList.ScrollIntoView(PacketList.Items[^1]);
        }

        // PLACEHOLDER until PacketParser + ReadingValidator exist:
        // a ratio pinned at 0 or 1 means open/short circuit.
        string last = p.Line[(p.Line.LastIndexOf(',') + 1)..];
        if (double.TryParse(last, NumberStyles.Float, CultureInfo.InvariantCulture, out double ratio))
            SetBadge(ratio <= 0.0 || ratio >= 1.0 ? ReadingStatus.SensorFault : ReadingStatus.Valid);
    });*/

    //This method handles ""B,ms,raw,vc,bpm,temp" lines coming from the sheet"
    // Handles "B,ms,raw,vc,bpm,temp" lines coming from the sheet
    private void ShowBangleLine(string line)
    {
        var f = line.Split(',');
        if (f.Length < 6) return;
        var ci = CultureInfo.InvariantCulture;
        if (!long.TryParse(f[1], NumberStyles.Float, ci, out long ms) ||
            !double.TryParse(f[2], NumberStyles.Float, ci, out double raw) ||
            !double.TryParse(f[3], NumberStyles.Float, ci, out double vc) ||
            !double.TryParse(f[4], NumberStyles.Float, ci, out double bpm) ||
            !double.TryParse(f[5], NumberStyles.Float, ci, out double temp)) return;

        // Throttle by the row's own timestamp, because sheet rows arrive in bursts
        if (ms - _lastShownMs < (long)_sampleInterval.TotalMilliseconds) return;
        _lastShownMs = ms;

        RawText.Text = ((int)raw).ToString();
        VcText.Text = vc.ToString("F3");
        BpmText.Text = ((int)Math.Round(bpm)).ToString();
        TempText.Text = temp.ToString("F2");

        var time = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
        PacketList.Items.Add($"{time:HH:mm:ss.fff}  {(int)raw},{vc:F3},{(int)Math.Round(bpm)},{temp:F2}");
        if (PacketList.Items.Count > 200) PacketList.Items.RemoveAt(0);
        PacketList.ScrollIntoView(PacketList.Items[^1]);

        SetBadge(ReadingStatus.Valid);
    }

    private void ModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_source is SimulatedDataSource sim && ModeBox.SelectedItem is SimulationMode m)
            sim.Mode = m;   // inject faults while it runs
    }

    /// <summary>Sets badge colour and text. Pass null for "no data yet / stopped".
    /// Later this moves into a status-to-badge converter bound from the ViewModel.</summary>
    private void SetBadge(ReadingStatus? status)
    {
        (string text, string colour) = status switch
        {
            ReadingStatus.Valid => ("VALID", "#2E7D32"),
            ReadingStatus.OutOfRange => ("OUT OF RANGE", "#EF6C00"),
            ReadingStatus.Stale => ("STALE", "#546E7A"),
            ReadingStatus.SensorFault => ("SENSOR FAULT", "#C62828"),
            _ => ("NO DATA", "#9E9E9E"),
        };
        BadgeText.Text = text;
        StatusBadge.Background = (Brush)new BrushConverter().ConvertFromString(colour)!;
    }
    private TimeSpan _sampleInterval = TimeSpan.FromSeconds(1);
    private DateTime _lastShown = DateTime.MinValue;

    private void SampleRateBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SampleRateBox.SelectedItem is ComboBoxItem item &&
            double.TryParse(item.Tag?.ToString(), out double seconds))
        {
            _sampleInterval = TimeSpan.FromSeconds(seconds);
            _lastShown = DateTime.MinValue;   // next sample shows immediately
        }
    }

    private void OpenPrediction_Click(object sender, RoutedEventArgs e)
    {
        var window = new Views.PredictionWindow { Owner = this };
        window.Show(); // non-modal: you can keep using the main window while it's open
    }

}
