using System;
using System.Collections.Generic;
using System.Text;

namespace ThermistorMonitor.App.Prediction;

public static class FeatureSchema
{
    // Must be a const: it is used inside an attribute in FeatureRow.cs
    public const int FeatureCount = 10;

    public static readonly string[] Features =
    {
        "hrv_rmssd",        // heart rate variability (ms), lower = more stress
        "resting_hr",       // bpm
        "skin_temp_dev",    // deviation from personal baseline (C)
        "eda_mean",         // electrodermal activity (uS), stress proxy
        "sleep_hours",
        "sleep_efficiency", // 0-1
        "activity_steps",   // thousands
        "spo2_min",         // % overnight minimum
        "hrv_delta_3d",     // change in HRV vs 3-day average
        "sleep_delta_3d",   // change in sleep hours vs 3-day average
    };
}
