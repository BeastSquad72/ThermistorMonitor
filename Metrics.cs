using System;
using System.Collections.Generic;
using System.Text;

namespace ThermistorMonitor.App.Prediction;

/// <summary>
/// Precision-recall curve: one entry per distinct score used as a threshold.
/// Entries are ordered from the highest threshold to the lowest.
/// </summary>
public record PrCurveResult(List<float> Thresholds, List<double> Precision, List<double> Recall);

/// <summary>
/// Counts of correct and incorrect predictions at a chosen threshold.
/// </summary>
public record ConfusionCounts(int TruePositive, int FalsePositive, int FalseNegative, int TrueNegative);

/// <summary>
/// Precision, recall and F1 for one class, plus how many real examples it had.
/// </summary>
public record ClassStats(double Precision, double Recall, double F1, int Support);

/// <summary>
/// Evaluation metrics written by hand to match scikit-learn's definitions.
/// </summary>
public static class Metrics
{
    /// <summary>
    /// ROC-AUC: the chance a random migraine day scores higher than a random
    /// non-migraine day. Uses the rank-sum formulation, with ties handled.
    /// </summary>
    public static double RocAuc(bool[] y, float[] scores)
    {
        int n = scores.Length;
        int[] idx = Enumerable.Range(0, n).OrderBy(i => scores[i]).ToArray();

        var rank = new double[n];
        for (int i = 0; i < n;)
        {
            int j = i;
            while (j + 1 < n && scores[idx[j + 1]] == scores[idx[i]]) j++;

            double avg = (i + j) / 2.0 + 1; // average 1-based rank for tied scores
            for (int k = i; k <= j; k++) rank[idx[k]] = avg;
            i = j + 1;
        }

        double nPos = y.Count(v => v);
        double nNeg = n - nPos;

        double sumPos = 0;
        for (int i = 0; i < n; i++)
            if (y[i]) sumPos += rank[i];

        return (sumPos - nPos * (nPos + 1) / 2.0) / (nPos * nNeg);
    }

    /// <summary>
    /// Precision and recall at every distinct score used as a threshold
    /// (score >= threshold counts as a predicted migraine).
    /// </summary>
    public static PrCurveResult PrCurve(bool[] y, float[] scores)
    {
        int n = scores.Length;
        int[] idx = Enumerable.Range(0, n).OrderByDescending(i => scores[i]).ToArray();

        double totalPos = y.Count(v => v);
        var thr = new List<float>();
        var prec = new List<double>();
        var rec = new List<double>();

        double tp = 0, fp = 0;
        for (int i = 0; i < n; i++)
        {
            if (y[idx[i]]) tp++; else fp++;

            bool endOfTieGroup = i == n - 1 || scores[idx[i + 1]] != scores[idx[i]];
            if (endOfTieGroup)
            {
                thr.Add(scores[idx[i]]);
                prec.Add(tp / (tp + fp));
                rec.Add(tp / totalPos);
            }
        }

        return new PrCurveResult(thr, prec, rec);
    }

    /// <summary>
    /// PR-AUC (average precision): sum of precision weighted by each step up in recall.
    /// For an imbalanced alert system this matters more than accuracy.
    /// </summary>
    public static double AveragePrecision(bool[] y, float[] scores)
    {
        var curve = PrCurve(y, scores);

        double ap = 0, prevRecall = 0;
        for (int i = 0; i < curve.Thresholds.Count; i++)
        {
            ap += (curve.Recall[i] - prevRecall) * curve.Precision[i];
            prevRecall = curve.Recall[i];
        }

        return ap;
    }

    /// <summary>
    /// Finds the threshold with the best F1 score on the given curve.
    /// Returns its index so the caller can read the threshold, precision and recall.
    /// </summary>
    public static int BestF1Index(PrCurveResult curve)
    {
        int best = 0;
        double bestF1 = -1;

        for (int i = 0; i < curve.Thresholds.Count; i++)
        {
            double f1 = 2 * curve.Precision[i] * curve.Recall[i]
                        / (curve.Precision[i] + curve.Recall[i] + 1e-9);
            if (f1 > bestF1) { bestF1 = f1; best = i; }
        }

        return best;
    }

    /// <summary>
    /// Counts true/false positives and negatives for yes/no predictions.
    /// </summary>
    public static ConfusionCounts Confusion(bool[] y, bool[] predicted)
    {
        int tp = 0, fp = 0, fn = 0, tn = 0;
        for (int i = 0; i < y.Length; i++)
        {
            if (y[i] && predicted[i]) tp++;
            else if (!y[i] && predicted[i]) fp++;
            else if (y[i] && !predicted[i]) fn++;
            else tn++;
        }

        return new ConfusionCounts(tp, fp, fn, tn);
    }

    /// <summary>
    /// Per-class precision, recall and F1, like scikit-learn's classification report.
    /// </summary>
    public static (ClassStats NoMigraine, ClassStats Migraine) ClassReport(ConfusionCounts c)
    {
        return (
            MakeStats(c.TrueNegative, c.FalseNegative, c.FalsePositive), // "no migraine" as the positive class
            MakeStats(c.TruePositive, c.FalsePositive, c.FalseNegative)
        );

        static ClassStats MakeStats(int tp, int fp, int fn)
        {
            double p = tp + fp == 0 ? 0 : tp / (double)(tp + fp);
            double r = tp + fn == 0 ? 0 : tp / (double)(tp + fn);
            double f = p + r == 0 ? 0 : 2 * p * r / (p + r);
            return new ClassStats(p, r, f, tp + fn);
        }
    }
}
