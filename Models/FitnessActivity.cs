namespace OOTafeProject.Models;

public sealed class FitnessActivity : Activity
{
    public FitnessActivity()
    {
        Location = string.Empty;
    }

    public FitnessActivity(int activityId, DateTime dateStartTime, string title, decimal cost, string location)
        : base(activityId, dateStartTime, title, cost)
    {
        Location = location;
    }

    public string Location { get; set; }

    public override ActivityType ActivityType => ActivityType.Fitness;

    public override string DetailLabel => "Location";

    public override string DetailValue => Location;

    public override IEnumerable<string> Validate()
    {
        foreach (var error in base.Validate())
        {
            yield return error;
        }

        if (string.IsNullOrWhiteSpace(Location))
        {
            yield return "Fitness activities require a location.";
        }
    }
}
