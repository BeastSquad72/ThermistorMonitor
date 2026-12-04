using System;
using System.Collections.Generic;
using System.Text;

using Microsoft.ML.Data;

namespace ThermistorMonitor.App.Prediction;

/// <summary>
/// One patient-day of wearable features (renamed from PatientDay).
/// </summary>
public class FeatureRow
{
    public int PatientId { get; set; }
    public int Day { get; set; }

    // All features in one vector, in the order defined in FeatureSchema.Features
    [VectorType(FeatureSchema.FeatureCount)]
    public float[] Features { get; set; } = new float[FeatureSchema.FeatureCount];

    // ML.NET's binary trainers look for a column named "Label"
    [ColumnName("Label")]
    public bool MigraineNext24h { get; set; }
}

/// <summary>
/// What we read back from the model after scoring.
/// FastForest outputs a "Score" column (higher = more likely a migraine).
/// </summary>
public class Scored
{
    [ColumnName("Score")]
    public float Probability { get; set; }
}