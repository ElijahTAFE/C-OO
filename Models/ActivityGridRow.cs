namespace OOTafeProject.Models;

public sealed class ActivityGridRow
{
    public int ActivityId { get; set; }

    public string ActivityType { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public string DateStartTime { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public decimal Cost { get; set; }

    public string Location { get; set; } = string.Empty;

    public int? MinParticipants { get; set; }
}
