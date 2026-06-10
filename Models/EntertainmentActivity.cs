namespace OOTafeProject.Models;

public sealed class EntertainmentActivity : Activity
{
    public EntertainmentActivity()
    {
        MinParticipants = 2;
    }

    public EntertainmentActivity(int activityId, DateTime dateStartTime, string title, decimal cost, int minParticipants)
        : base(activityId, dateStartTime, title, cost)
    {
        MinParticipants = minParticipants;
    }

    public int MinParticipants { get; set; }

    public override ActivityType ActivityType => ActivityType.Entertainment;

    public override string DetailLabel => "Minimum Participants";

    public override string DetailValue => MinParticipants.ToString();

    public override IEnumerable<string> Validate()
    {
        foreach (var error in base.Validate())
        {
            yield return error;
        }

        if (MinParticipants < 2)
        {
            yield return "Entertainment activities require at least 2 participants.";
        }
    }
}
