namespace OOTafeProject.Models;

public sealed class ActivitySummary
{
    public int TotalActivities { get; set; }

    public decimal TotalCost { get; set; }

    public decimal AverageCost { get; set; }

    public int FreeActivities { get; set; }

    public string MostExpensiveTitle { get; set; } = "N/A";
}
