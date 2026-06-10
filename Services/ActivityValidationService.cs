using OOTafeProject.Models;

namespace OOTafeProject.Services;

public sealed class ActivityValidationService
{
    public IReadOnlyList<string> Validate(Activity activity, IEnumerable<Activity> existingActivities)
    {
        var errors = activity.Validate().ToList();

        bool hasDuplicate = existingActivities.Any(existing =>
            existing.ActivityId != activity.ActivityId &&
            existing.DateStartTime == activity.DateStartTime &&
            string.Equals(existing.Title, activity.Title, StringComparison.OrdinalIgnoreCase));

        if (hasDuplicate)
        {
            errors.Add("An activity with the same title and date already exists.");
        }

        return errors;
    }
}
