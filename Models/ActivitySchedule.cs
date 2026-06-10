namespace OOTafeProject.Models;

public sealed class ActivitySchedule
{
    private readonly List<Activity> _activities = [];

    public IReadOnlyList<Activity> Activities => _activities;

    public void ReplaceAll(IEnumerable<Activity> activities)
    {
        _activities.Clear();
        _activities.AddRange(activities);
    }

    public int GetNextActivityId()
    {
        return _activities.Count == 0 ? 1 : _activities.Max(activity => activity.ActivityId) + 1;
    }
}
