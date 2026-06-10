namespace OOTafeProject.Models;

public abstract class Activity
{
    protected Activity()
    {
        ActivityId = 0;
        DateStartTime = DateTime.Today.AddHours(9);
        Title = string.Empty;
        Cost = 0m;
        SourceLabel = "Manual";
    }

    protected Activity(int activityId, DateTime dateStartTime, string title, decimal cost)
    {
        ActivityId = activityId;
        DateStartTime = dateStartTime;
        Title = title;
        Cost = cost;
        SourceLabel = "Manual";
    }

    public int ActivityId { get; set; }

    public DateTime DateStartTime { get; set; }

    public string Title { get; set; }

    public decimal Cost { get; set; }

    public string SourceLabel { get; set; }

    public abstract ActivityType ActivityType { get; }

    public abstract string DetailLabel { get; }

    public abstract string DetailValue { get; }

    public virtual IEnumerable<string> Validate()
    {
        if (DateStartTime == default)
        {
            yield return "Enter a valid activity date and time.";
        }

        if (string.IsNullOrWhiteSpace(Title) || Title.Trim().Length < 3)
        {
            yield return "Title must contain at least 3 characters.";
        }

        if (Cost < 0)
        {
            yield return "Cost cannot be negative.";
        }
    }
}
