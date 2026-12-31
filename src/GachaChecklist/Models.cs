using System.Text.Json.Serialization;

namespace GachaChecklist;

/// <summary>One server region of a game as listed on gachalist.com.</summary>
public sealed record RegionInfo(string Name, string Status, TimeOnly? DailyResetUtc)
{
    [JsonIgnore]
    public bool IsUsable => DailyResetUtc is not null && Status != "eos";
}

public sealed record GameInfo(string Slug, string Name, string? IconUrl, IReadOnlyList<RegionInfo> Regions)
{
    // Most games have no separate Europe entry; these are the labels that cover EU players, best first.
    private static readonly string[] EuRegions = ["Europe", "NA/EU", "West", "Global"];

    /// <summary>The region an EU player is on, or null when the site does not make it clear.</summary>
    public RegionInfo? FindEuRegion() => EuRegions
        .Select(name => Regions.FirstOrDefault(r => r.Name == name && r.IsUsable))
        .FirstOrDefault(r => r is not null);
}

/// <summary>A reminder for unfinished games: either at a local time every day, or some hours before each game's reset.</summary>
public sealed record Reminder(TimeOnly? DailyAt, int? HoursBefore)
{
    public static Reminder At(TimeOnly localTime) => new(localTime, null);
    public static Reminder Before(int hours) => new(null, hours);

    /// <summary>The latest moment up to now at which this reminder was due, or null if it is still to come.</summary>
    public DateTimeOffset? LastDue(DateTimeOffset nextReset, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (HoursBefore is { } hours)
        {
            var due = nextReset.AddHours(-hours);
            return due <= now ? due : null;
        }

        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var dueToday = OnDay(today);
        return dueToday <= now ? dueToday : OnDay(today.AddDays(-1));

        DateTimeOffset OnDay(DateTime day)
        {
            var local = day + DailyAt!.Value.ToTimeSpan();
            return new DateTimeOffset(local, zone.GetUtcOffset(local));
        }
    }
}

/// <summary>A game on the user's checklist.</summary>
public sealed class TrackedGame
{
    public required string Slug { get; set; }
    public required string Name { get; set; }

    /// <summary>The site region being followed, or null when the user typed the time in.</summary>
    public string? Region { get; set; }

    public TimeOnly ResetUtc { get; set; }
    public DateTimeOffset? DoneAt { get; set; }

    /// <summary>Reminders due up to this moment are dealt with, so each one is shown only once.</summary>
    public DateTimeOffset? RemindedAt { get; set; }

    /// <summary>The shortcut or program the user chose to start the game with, or null to look for its shortcut.</summary>
    public string? LaunchPath { get; set; }

    public DateTimeOffset LastReset(DateTimeOffset now)
    {
        var today = new DateTimeOffset(now.UtcDateTime.Date + ResetUtc.ToTimeSpan(), TimeSpan.Zero);
        return today <= now ? today : today.AddDays(-1);
    }

    public DateTimeOffset NextReset(DateTimeOffset now) => LastReset(now).AddDays(1);

    public bool IsDone(DateTimeOffset now) => DoneAt >= LastReset(now);

    /// <summary>
    /// Whether a reminder came due since the last reset and was not shown yet. One missed while the PC was off
    /// is therefore still shown later, but not after the reset has passed.
    /// </summary>
    public bool IsReminderDue(DateTimeOffset now, IEnumerable<Reminder> reminders, TimeZoneInfo zone)
    {
        if (IsDone(now))
            return false;
        var lastReset = LastReset(now);
        var since = RemindedAt > lastReset ? RemindedAt.Value : lastReset;
        return reminders.Any(r => r.LastDue(NextReset(now), now, zone) > since);
    }
}

public sealed class AppData
{
    public List<TrackedGame> Games { get; set; } = [];

    /// <summary>Every game name the site knows, cached for the search box.</summary>
    public List<string> KnownNames { get; set; } = [];

    public DateTimeOffset? LastRefresh { get; set; }
    public bool StartWithWindows { get; set; } = true;

    public List<Reminder> Reminders { get; set; } = [Reminder.At(new TimeOnly(20, 0))];
}
