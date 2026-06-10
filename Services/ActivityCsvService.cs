using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using OOTafeProject.Models;

namespace OOTafeProject.Services;

public enum ActivityCsvKind
{
    Fitness,
    Entertainment
}

public sealed class ActivityCsvService
{
    private static readonly CultureInfo AustralianCulture = CultureInfo.GetCultureInfo("en-AU");

    public bool TryDetectActivityCsvKind(string filePath, out ActivityCsvKind kind)
    {
        kind = default;

        if (!File.Exists(filePath))
        {
            return false;
        }

        using var reader = new StreamReader(filePath);
        using var parser = new CsvParser(reader, CreateConfiguration());
        if (!parser.Read())
        {
            return false;
        }

        string[] headers = parser.Record ?? [];
        if (headers.Length == 0)
        {
            return false;
        }

        if (headers.Any(header => header.Contains("Location", StringComparison.OrdinalIgnoreCase)))
        {
            kind = ActivityCsvKind.Fitness;
            return true;
        }

        if (headers.Any(header => header.Contains("MinParticipants", StringComparison.OrdinalIgnoreCase)))
        {
            kind = ActivityCsvKind.Entertainment;
            return true;
        }

        return false;
    }

    public IReadOnlyList<FitnessActivity> LoadFitnessActivities(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return [];
        }

        using var reader = new StreamReader(filePath);
        using var csv = new CsvReader(reader, CreateConfiguration());
        List<FitnessCsvRecord> csvRecords = csv.GetRecords<FitnessCsvRecord>().ToList();

        return csvRecords.Select(record => new FitnessActivity(
                0,
                ParseDateTime(record.DateStartTime),
                record.Title.Trim(),
                ParseCost(record.Cost),
                record.Location.Trim())
            {
                SourceLabel = "CSV"
            })
            .ToList();
    }

    public IReadOnlyList<EntertainmentActivity> LoadEntertainmentActivities(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return [];
        }

        using var reader = new StreamReader(filePath);
        using var csv = new CsvReader(reader, CreateConfiguration());
        List<EntertainmentCsvRecord> csvRecords = csv.GetRecords<EntertainmentCsvRecord>().ToList();

        return csvRecords.Select(record => new EntertainmentActivity(
                0,
                ParseDateTime(record.DateStartTime),
                record.Title.Trim(),
                ParseCost(record.Cost),
                record.MinParticipants)
            {
                SourceLabel = "CSV"
            })
            .ToList();
    }

    public void SaveFitnessActivities(string filePath, IEnumerable<FitnessActivity> activities)
    {
        List<FitnessCsvRecord> records = activities
            .OrderBy(activity => activity.DateStartTime)
            .Select(activity => new FitnessCsvRecord
            {
                DateStartTime = FormatDateTime(activity.DateStartTime),
                Title = activity.Title,
                Cost = FormatCost(activity.Cost),
                Location = activity.Location
            })
            .ToList();

        using var writer = new StreamWriter(filePath);
        using var csv = new CsvWriter(writer, CreateConfiguration());
        csv.WriteRecords(records);
    }

    public void SaveEntertainmentActivities(string filePath, IEnumerable<EntertainmentActivity> activities)
    {
        List<EntertainmentCsvRecord> records = activities
            .OrderBy(activity => activity.DateStartTime)
            .Select(activity => new EntertainmentCsvRecord
            {
                DateStartTime = FormatDateTime(activity.DateStartTime),
                Title = activity.Title,
                Cost = FormatCost(activity.Cost),
                MinParticipants = activity.MinParticipants
            })
            .ToList();

        using var writer = new StreamWriter(filePath);
        using var csv = new CsvWriter(writer, CreateConfiguration());
        csv.WriteRecords(records);
    }

    public void ExportCombinedActivities(string filePath, IEnumerable<Activity> activities)
    {
        List<CombinedActivityCsvRecord> exportRecords = activities
            .OrderBy(activity => activity.DateStartTime)
            .Select(activity => new CombinedActivityCsvRecord
            {
                ActivityId = activity.ActivityId,
                DateStartTime = activity.DateStartTime.ToString("dd/MM/yyyy HH:mm", AustralianCulture),
                Title = activity.Title,
                Cost = activity.Cost,
                ActivityType = activity.ActivityType.ToString(),
                Location = activity is FitnessActivity fitness ? fitness.Location : string.Empty,
                MinParticipants = activity is EntertainmentActivity entertainment ? entertainment.MinParticipants : null
            })
            .ToList();

        using var writer = new StreamWriter(filePath);
        using var csv = new CsvWriter(writer, CreateConfiguration());
        csv.WriteRecords(exportRecords);
    }

    private static CsvConfiguration CreateConfiguration()
    {
        return new CsvConfiguration(AustralianCulture)
        {
            PrepareHeaderForMatch = args => args.Header.Trim(),
            MissingFieldFound = null,
            BadDataFound = null
        };
    }

    private static DateTime ParseDateTime(string rawValue)
    {
        string[] acceptedFormats =
        [
            "d/MM/yyyy H:mm",
            "d/MM/yyyy HH:mm",
            "dd/MM/yyyy H:mm",
            "dd/MM/yyyy HH:mm",
            "d/M/yyyy H:mm",
            "d/M/yyyy HH:mm",
            "dd/M/yyyy H:mm",
            "dd/M/yyyy HH:mm"
        ];

        if (DateTime.TryParseExact(rawValue, acceptedFormats, AustralianCulture, DateTimeStyles.None, out DateTime parsed))
        {
            return parsed;
        }

        if (DateTime.TryParse(rawValue, AustralianCulture, DateTimeStyles.None, out parsed))
        {
            return parsed;
        }

        throw new FormatException($"'{rawValue}' is not a valid activity date.");
    }

    private static decimal ParseCost(string rawValue)
    {
        if (decimal.TryParse(rawValue, NumberStyles.Number, AustralianCulture, out decimal parsed))
        {
            return parsed;
        }

        if (decimal.TryParse(rawValue, NumberStyles.Number, CultureInfo.InvariantCulture, out parsed))
        {
            return parsed;
        }

        throw new FormatException($"'{rawValue}' is not a valid activity cost.");
    }

    private static string FormatDateTime(DateTime value)
    {
        return value.ToString("dd/MM/yyyy HH:mm", AustralianCulture);
    }

    private static string FormatCost(decimal value)
    {
        return value.ToString("0.##", AustralianCulture);
    }

    private sealed class FitnessCsvRecord
    {
        public string DateStartTime { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public string Cost { get; set; } = string.Empty;

        public string Location { get; set; } = string.Empty;
    }

    private sealed class EntertainmentCsvRecord
    {
        public string DateStartTime { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public string Cost { get; set; } = string.Empty;

        public int MinParticipants { get; set; }
    }

    private sealed class CombinedActivityCsvRecord
    {
        public int ActivityId { get; set; }

        public string DateStartTime { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public decimal Cost { get; set; }

        public string ActivityType { get; set; } = string.Empty;

        public string Location { get; set; } = string.Empty;

        public int? MinParticipants { get; set; }
    }
}
