using System;
using System.Collections.Generic;
using System.Text;

using Microsoft.ML;
using Microsoft.ML.Trainers.FastTree;

namespace ThermistorMonitor.App.Prediction;

/// <summary>
/// How much PR-AUC dropped when one feature was shuffled. Bigger = the model relied on it more.
/// </summary>
public record FeatureImportance(string Name, double PrAucDrop);

/// <summary>
/// Everything the UI needs after a training run (replaces the old Console output).
/// </summary>
public record TrainingResult(
    int RowCount,
    int PatientCount,
    double MigraineRate,
    double RocAuc,
    double PrAuc,
    double PrAucBaseline,
    float Threshold,
    double ThresholdPrecision,
    double ThresholdRecall,
    ClassStats NoMigraine,
    ClassStats Migraine,
    ConfusionCounts Confusion,
    List<FeatureImportance> Importances);

/// <summary>
/// Trains a random forest (ML.NET FastForest) to predict migraine onset in the next 24 hours.
/// Training is CPU-heavy: call Train from a background task (Task.Run), not the UI thread.
/// </summary>
public class MigrainePredictor
{
    private const int Seed = 42;

    private readonly MLContext _ml = new(seed: Seed);
    private ITransformer? _model;

    public bool IsTrained => _model != null;

    /// <summary>The alert cutoff chosen during training (best F1 on the test set).</summary>
    public float Threshold { get; private set; }

    public TrainingResult Train(List<FeatureRow> all, int importanceRepeats = 10)
    {
        // Split by PATIENT so no one appears in both train and test
        var (train, test) = DataSplitter.GroupSplit(all, testSize: 0.25, seed: Seed);

        var options = new FastForestBinaryTrainer.Options
        {
            LabelColumnName = "Label",
            FeatureColumnName = "Features",
            NumberOfTrees = 500,
            NumberOfLeaves = 128,            // sklearn leaves are unbounded; ML.NET needs a cap
            MinimumExampleCountPerLeaf = 5,  // like min_samples_leaf=5
            FeatureFraction = 0.33,          // ~sqrt(10)/10; applied PER TREE here, not per split
            Seed = Seed,
        };

        var trainer = _ml.BinaryClassification.Trainers.FastForest(options);
        _model = trainer.Fit(_ml.Data.LoadFromEnumerable(train));

        // Score the held-out patients
        float[] proba = Predict(test);
        bool[] y = test.Select(r => r.MigraineNext24h).ToArray();

        double baseline = y.Count(v => v) / (double)y.Length;
        double rocAuc = Metrics.RocAuc(y, proba);
        double prAuc = Metrics.AveragePrecision(y, proba);

        // Pick the alert threshold with the best F1.
        // NOTE: tuning on the test set is optimistic; use a validation split in real use.
        var curve = Metrics.PrCurve(y, proba);
        int best = Metrics.BestF1Index(curve);
        Threshold = curve.Thresholds[best];

        bool[] predicted = proba.Select(p => p >= Threshold).ToArray();
        var confusion = Metrics.Confusion(y, predicted);
        var (noMigraine, migraine) = Metrics.ClassReport(confusion);

        // Permutation importance: shuffle one feature at a time, measure the PR-AUC drop
        var rng = new Random(Seed);
        var importances = new List<FeatureImportance>();
        for (int f = 0; f < FeatureSchema.FeatureCount; f++)
        {
            double sumDrop = 0;
            for (int r = 0; r < importanceRepeats; r++)
            {
                var shuffled = DataSplitter.ShuffleColumn(test, f, rng);
                sumDrop += prAuc - Metrics.AveragePrecision(y, Predict(shuffled));
            }

            importances.Add(new FeatureImportance(
                FeatureSchema.Features[f], sumDrop / importanceRepeats));
        }

        return new TrainingResult(
            RowCount: all.Count,
            PatientCount: all.Select(r => r.PatientId).Distinct().Count(),
            MigraineRate: all.Average(r => r.MigraineNext24h ? 1.0 : 0.0),
            RocAuc: rocAuc,
            PrAuc: prAuc,
            PrAucBaseline: baseline,
            Threshold: Threshold,
            ThresholdPrecision: curve.Precision[best],
            ThresholdRecall: curve.Recall[best],
            NoMigraine: noMigraine,
            Migraine: migraine,
            Confusion: confusion,
            Importances: importances.OrderByDescending(i => i.PrAucDrop).ToList());
    }

    /// <summary>
    /// Migraine probability (0 to 1) for each row. Train must have been called first.
    /// </summary>
    public float[] Predict(List<FeatureRow> rows)
    {
        if (_model == null)
            throw new InvalidOperationException("Model is not trained yet. Call Train first.");

        IDataView scored = _model.Transform(_ml.Data.LoadFromEnumerable(rows));
        return _ml.Data.CreateEnumerable<Scored>(scored, reuseRowObject: false)
                       .Select(s => s.Probability)
                       .ToArray();
    }
}
