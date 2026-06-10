using OOTafeProject.Models;
using System.Globalization;

namespace OOTafeProject.Services;

public sealed class ActivityAnalyticsService
{
    private static readonly CultureInfo AustralianCulture = CultureInfo.GetCultureInfo("en-AU");

    public ActivitySummary BuildSummary(IEnumerable<Activity> activities)
    {
        var activityList = activities.ToList();
        decimal totalCost = activityList.Sum(activity => activity.Cost);
        decimal averageCost = activityList.Count == 0 ? 0m : decimal.Round(totalCost / activityList.Count, 2);
        Activity? mostExpensive = activityList
            .OrderByDescending(activity => activity.Cost)
            .ThenBy(activity => activity.DateStartTime)
            .FirstOrDefault();

        return new ActivitySummary
        {
            TotalActivities = activityList.Count,
            TotalCost = totalCost,
            AverageCost = averageCost,
            FreeActivities = activityList.Count(activity => activity.Cost == 0m),
            MostExpensiveTitle = mostExpensive is null
                ? "N/A"
                : $"{mostExpensive.Title} ({mostExpensive.Cost.ToString("C", AustralianCulture)})"
        };
    }

    public IReadOnlyList<Activity> FilterByDate(IEnumerable<Activity> activities, DateTime date, DateComparisonMode mode)
    {
        DateOnly comparisonDate = DateOnly.FromDateTime(date);

        return mode switch
        {
            DateComparisonMode.Before => activities
                .Where(activity => DateOnly.FromDateTime(activity.DateStartTime) < comparisonDate)
                .OrderBy(activity => activity.DateStartTime)
                .ToList(),
            DateComparisonMode.After => activities
                .Where(activity => DateOnly.FromDateTime(activity.DateStartTime) > comparisonDate)
                .OrderBy(activity => activity.DateStartTime)
                .ToList(),
            _ => activities
                .Where(activity => DateOnly.FromDateTime(activity.DateStartTime) == comparisonDate)
                .OrderBy(activity => activity.DateStartTime)
                .ToList()
        };
    }

    public IReadOnlyList<Activity> FilterByDateRange(IEnumerable<Activity> activities, DateTime startDate, DateTime endDate)
    {
        DateOnly start = DateOnly.FromDateTime(startDate);
        DateOnly end = DateOnly.FromDateTime(endDate);

        return activities
            .Where(activity =>
            {
                DateOnly activityDate = DateOnly.FromDateTime(activity.DateStartTime);
                return activityDate >= start && activityDate <= end;
            })
            .OrderBy(activity => activity.DateStartTime)
            .ToList();
    }
}
