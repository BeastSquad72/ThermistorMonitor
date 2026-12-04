using System;
using System.Collections.Generic;
using System.Text;

namespace ThermistorMonitor.App.Prediction;

/// <summary>
/// Creates placeholder data with a plausible (but invented) signal.
/// Replace with real data when available.
/// </summary>
public static class SyntheticDataGenerator
{
    public static List<FeatureRow> MakeSynthetic(int nPatients = 60, int days = 120, int seed = 42)
    {
        var rng = new Random(seed);
        var rows = new List<FeatureRow>();

        for (int p = 0; p < nPatients; p++)
        {
            double baseHrv = Normal(rng, 55, 10);
            double baseHr = Normal(rng, 64, 6);
            double susceptibility = Normal(rng, 0, 0.5); // patient-level random effect

            for (int d = 0; d < days; d++)
            {
                double hrv = baseHrv + Normal(rng, 0, 8);
                double sleep = Math.Clamp(Normal(rng, 7, 1.2), 3, 10);
                double restingHr = baseHr + Normal(rng, 0, 3);
                double skinTemp = Normal(rng, 0, 0.3);
                double eda = Math.Abs(Normal(rng, 3, 1.2));
                double sleepEff = Math.Clamp(Normal(rng, 0.88, 0.06), 0.5, 1);
                double steps = Math.Clamp(Normal(rng, 7, 3), 0, 20);
                double spo2 = Math.Clamp(Normal(rng, 94, 1.5), 85, 99);
                double hrvDelta = hrv - baseHrv + Normal(rng, 0, 3);
                double sleepDelta = sleep - 7 + Normal(rng, 0, 0.5);

                // Hidden "true" risk model: more HRV drop, sleep deficit, EDA,
                // and skin temperature deviation all raise migraine risk.
                double logit = -2.6
                               - 0.05 * hrvDelta
                               + 0.35 * Math.Abs(Math.Min(sleepDelta, 0))
                               + 0.30 * (eda - 3)
                               + 0.8 * skinTemp
                               + susceptibility;
                double prob = 1.0 / (1.0 + Math.Exp(-logit));

                rows.Add(new FeatureRow
                {
                    PatientId = p,
                    Day = d,
                    // Same order as FeatureSchema.Features
                    Features = new[]
                    {
                        (float)hrv, (float)restingHr, (float)skinTemp, (float)eda,
                        (float)sleep, (float)sleepEff, (float)steps, (float)spo2,
                        (float)hrvDelta, (float)sleepDelta,
                    },
                    MigraineNext24h = rng.NextDouble() < prob,
                });
            }
        }

        return rows;
    }

    // Box-Muller transform: turns uniform random numbers into a normal distribution
    private static double Normal(Random rng, double mean, double sd)
    {
        double u1 = 1.0 - rng.NextDouble();
        double u2 = rng.NextDouble();
        return mean + sd * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}