using System;
using System.Collections.Generic;
using System.Text;

using System.Globalization;
using System.IO;

namespace ThermistorMonitor.App.Prediction;

/// <summary>
/// Loads feature rows from a CSV file. The header row must contain:
/// patient_id, day, every name in FeatureSchema.Features, and migraine_next_24h (0 or 1).
/// </summary>
public static class CsvDataLoader
{
    public static List<FeatureRow> LoadCsv(string path)
    {
        // Simple reader: no quoted fields, columns are looked up by header name
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2)
            throw new InvalidDataException("CSV file has no data rows.");

        var header = lines[0].Split(',').Select(h => h.Trim()).ToList();

        int Col(string name)
        {
            int i = header.IndexOf(name);
            if (i < 0) throw new InvalidDataException($"Missing column: {name}");
            return i;
        }

        int cPatient = Col("patient_id");
        int cDay = Col("day");
        int cLabel = Col("migraine_next_24h");
        int[] cFeat = FeatureSchema.Features.Select(Col).ToArray();

        // InvariantCulture so "36.5" parses correctly regardless of PC regional settings
        var inv = CultureInfo.InvariantCulture;

        var rows = new List<FeatureRow>();
        foreach (var line in lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var parts = line.Split(',');
            rows.Add(new FeatureRow
            {
                PatientId = int.Parse(parts[cPatient], inv),
                Day = int.Parse(parts[cDay], inv),
                Features = cFeat.Select(c => float.Parse(parts[c], inv)).ToArray(),
                MigraineNext24h = int.Parse(parts[cLabel], inv) == 1,
            });
        }

        return rows;
    }
}
