using System;
using System.Collections.Generic;
using System.Text;

namespace ThermistorMonitor.App.Prediction;

/// <summary>
/// Splitting and shuffling helpers used for training, testing and importance scoring.
/// </summary>
public static class DataSplitter
{
    /// <summary>
    /// Splits rows into train and test sets BY PATIENT, so no patient appears in both.
    /// This avoids leakage from person-specific physiology, which would inflate results.
    /// </summary>
    public static (List<FeatureRow> Train, List<FeatureRow> Test) GroupSplit(
        List<FeatureRow> rows, double testSize = 0.25, int seed = 42)
    {
        var rng = new Random(seed);

        var ids = rows.Select(r => r.PatientId).Distinct().ToList();
        Shuffle(ids, rng);

        int nTest = (int)Math.Ceiling(ids.Count * testSize);
        var testIds = ids.Take(nTest).ToHashSet();

        var train = rows.Where(r => !testIds.Contains(r.PatientId)).ToList();
        var test = rows.Where(r => testIds.Contains(r.PatientId)).ToList();
        return (train, test);
    }

    /// <summary>
    /// Fisher-Yates shuffle, in place.
    /// </summary>
    public static void Shuffle<T>(IList<T> list, Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    /// <summary>
    /// Returns a copy of the rows with ONE feature column shuffled across rows.
    /// Used for permutation importance: if shuffling a feature hurts accuracy a lot,
    /// the model relied on it. The original rows are not modified.
    /// </summary>
    public static List<FeatureRow> ShuffleColumn(List<FeatureRow> rows, int feature, Random rng)
    {
        var values = rows.Select(r => r.Features[feature]).ToList();
        Shuffle(values, rng);

        var copy = new List<FeatureRow>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var f = (float[])rows[i].Features.Clone();
            f[feature] = values[i];

            copy.Add(new FeatureRow
            {
                PatientId = rows[i].PatientId,
                Day = rows[i].Day,
                Features = f,
                MigraineNext24h = rows[i].MigraineNext24h,
            });
        }

        return copy;
    }
}