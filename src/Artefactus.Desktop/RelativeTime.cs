using System.Globalization;

namespace Artefactus.Desktop;

/// <summary>Short human times for the feed: "just now", "5 min ago", "3 h ago", "yesterday", "12 Nov", "12 Nov 2025".</summary>
public static class RelativeTime
{
    public static string Format(DateTimeOffset now, DateTimeOffset when)
    {
        var age = now - when;
        if (age < TimeSpan.FromMinutes(1)) return "just now";
        if (age < TimeSpan.FromHours(1)) return ((int)age.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min ago";
        if (age < TimeSpan.FromHours(24)) return ((int)age.TotalHours).ToString(CultureInfo.InvariantCulture) + " h ago";
        var local = when.ToLocalTime();
        var today = now.ToLocalTime().Date;
        if (local.Date == today.AddDays(-1)) return "yesterday";
        if (age < TimeSpan.FromDays(7)) return ((int)age.TotalDays).ToString(CultureInfo.InvariantCulture) + " days ago";
        return local.Year == today.Year
            ? local.ToString("d MMM", CultureInfo.InvariantCulture)
            : local.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>An exact local time for tooltips.</summary>
    public static string Exact(DateTimeOffset when) =>
        when.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}
