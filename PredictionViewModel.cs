using System;
using System.Collections.Generic;
using System.Text;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using ThermistorMonitor.App.Prediction;

namespace ThermistorMonitor.App.ViewModels;

/// <summary>
/// Sits between the window and MigrainePredictor: holds the settings the user can change,
/// runs training in the background, and exposes the results as display text.
/// </summary>
public class PredictionViewModel : INotifyPropertyChanged
{
    private readonly MigrainePredictor _predictor = new();

    private bool _isBusy;
    private bool _useSyntheticData = true;
    private string _csvPath = "neurosense_data.csv";
    private string _status = "Ready";

    private string _summaryText = "";
    private string _rocAucText = "";
    private string _prAucText = "";
    private string _thresholdText = "";
    private string _noMigraineText = "";
    private string _migraineText = "";
    private string _confusionText = "";

    public PredictionViewModel()
    {
        TrainCommand = new AsyncRelayCommand(TrainAsync, () => !IsBusy);
    }

    // ----- Settings the user can change -----

    public bool UseSyntheticData
    {
        get => _useSyntheticData;
        set => SetField(ref _useSyntheticData, value);
    }

    public string CsvPath
    {
        get => _csvPath;
        set => SetField(ref _csvPath, value);
    }

    // ----- State -----

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
                CommandManager.InvalidateRequerySuggested(); // re-check whether Train is allowed
        }
    }

    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    // ----- Results (display text) -----

    public string SummaryText { get => _summaryText; private set => SetField(ref _summaryText, value); }
    public string RocAucText { get => _rocAucText; private set => SetField(ref _rocAucText, value); }
    public string PrAucText { get => _prAucText; private set => SetField(ref _prAucText, value); }
    public string ThresholdText { get => _thresholdText; private set => SetField(ref _thresholdText, value); }
    public string NoMigraineText { get => _noMigraineText; private set => SetField(ref _noMigraineText, value); }
    public string MigraineText { get => _migraineText; private set => SetField(ref _migraineText, value); }
    public string ConfusionText { get => _confusionText; private set => SetField(ref _confusionText, value); }

    /// <summary>Feature importance table, already sorted from most to least important.</summary>
    public ObservableCollection<FeatureImportance> Importances { get; } = new();

    // ----- Commands -----

    public ICommand TrainCommand { get; }

    private async Task TrainAsync()
    {
        IsBusy = true;
        Status = "Training... this can take several seconds.";

        try
        {
            // Copy settings to locals so the background task doesn't touch UI-bound properties
            bool synthetic = UseSyntheticData;
            string path = CsvPath;

            // Training is CPU-heavy, so run it off the UI thread to keep the window responsive
            TrainingResult result = await Task.Run(() =>
            {
                var rows = synthetic
                    ? SyntheticDataGenerator.MakeSynthetic()
                    : CsvDataLoader.LoadCsv(path);
                return _predictor.Train(rows);
            });

            // Back on the UI thread here, so updating bound properties is safe
            ShowResult(result);
            Status = "Done";
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowResult(TrainingResult r)
    {
        SummaryText = $"Rows: {r.RowCount} | patients: {r.PatientCount} | migraine rate: {r.MigraineRate:P1}";
        RocAucText = $"{r.RocAuc:F3}";
        PrAucText = $"{r.PrAuc:F3} (baseline = {r.PrAucBaseline:F3})";
        ThresholdText = $"{r.Threshold:F2} (precision {r.ThresholdPrecision:F2}, recall {r.ThresholdRecall:F2})";

        NoMigraineText = FormatClass(r.NoMigraine);
        MigraineText = FormatClass(r.Migraine);

        ConfusionText =
            $"True neg: {r.Confusion.TrueNegative}   False pos: {r.Confusion.FalsePositive}\n" +
            $"False neg: {r.Confusion.FalseNegative}   True pos: {r.Confusion.TruePositive}";

        Importances.Clear();
        foreach (var item in r.Importances)
            Importances.Add(item);
    }

    private static string FormatClass(ClassStats s) =>
        $"Precision {s.Precision:F2}   Recall {s.Recall:F2}   F1 {s.F1:F2}   Support {s.Support}";

    // ----- INotifyPropertyChanged plumbing -----

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

/// <summary>
/// Minimal async button command. If your project already uses CommunityToolkit.Mvvm
/// or has its own RelayCommand, you can swap this out.
/// </summary>
internal sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    // WPF re-checks CanExecute whenever CommandManager decides something may have changed
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    public async void Execute(object? parameter) => await _execute();
}
