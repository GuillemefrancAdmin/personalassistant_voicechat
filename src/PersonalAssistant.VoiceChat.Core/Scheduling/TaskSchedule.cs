using System.Globalization;

namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>When a scheduled task runs. All times are the computer's local time, written without a zone
/// (<see cref="DateTime"/> of kind Unspecified), so a schedule keeps its clock time when the zone or summer time changes.</summary>
public sealed record TaskSchedule
{
    public const string OnceKind = "once";
    public const string DailyKind = "daily";
    public const string WeekdaysKind = "weekdays";
    public const string EveryHoursKind = "every_hours";

    public static readonly IReadOnlyList<string> Kinds = [OnceKind, DailyKind, WeekdaysKind, EveryHoursKind];
    /// <summary>Weekday names in the order of <see cref="DayOfWeek"/> starting with Monday.</summary>
    public static readonly IReadOnlyList<string> DayNames = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    /// <summary><see cref="OnceKind"/>, <see cref="DailyKind"/>, <see cref="WeekdaysKind"/> or <see cref="EveryHoursKind"/>.</summary>
    public string Kind { get; init; } = DailyKind;
    /// <summary>The time of day « HH:mm »: when it runs (once, daily, weekdays) or its first run of the day grid (every N hours).</summary>
    public string Time { get; init; } = "23:30";
    /// <summary>« yyyy-MM-dd »: the day of a « once » task, or the day an « every N hours » grid starts from (none: a fixed grid).</summary>
    public string? Date { get; init; }
    /// <summary>« mon »…« sun » of a weekdays task.</summary>
    public IReadOnlyList<string> Days { get; init; } = [];
    /// <summary>The N of « every N hours », 1 to 24.</summary>
    public int? Hours { get; init; }

    private const int MaxSteps = 20_000;

    /// <summary>Two schedules are equal when they say the same, comparing the days by content.</summary>
    public bool Equals(TaskSchedule? other) =>
        other is not null && Kind == other.Kind && Time == other.Time && Date == other.Date && Hours == other.Hours
        && Days.SequenceEqual(other.Days);

    public override int GetHashCode() => HashCode.Combine(Kind, Time, Date, Hours, Days.Count);

    public static TaskSchedule Once(DateTime at) => new() { Kind = OnceKind, Time = FormatTime(at), Date = FormatDate(at) };
    public static TaskSchedule Daily(string time) => new() { Kind = DailyKind, Time = time };
    public static TaskSchedule OnDays(string time, params string[] days) => new() { Kind = WeekdaysKind, Time = time, Days = days };
    public static TaskSchedule EveryHours(int hours, string time, string? from = null) =>
        new() { Kind = EveryHoursKind, Time = time, Hours = hours, Date = from };

    public static string FormatTime(DateTime t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);
    public static string FormatDate(DateTime t) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool TryParseTime(string? text, out TimeSpan time)
    {
        time = default;
        if (!DateTime.TryParseExact(text, "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            && !DateTime.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return false;
        time = t.TimeOfDay;
        return true;
    }

    private static bool TryParseDate(string? text, out DateTime date) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>Why the schedule cannot run, in French for the window, or null when it is valid.</summary>
    public string? Validate()
    {
        if (!Kinds.Contains(Kind)) return "Type de planification inconnu.";
        if (!TryParseTime(Time, out _)) return "L'heure doit être au format HH:mm.";
        switch (Kind)
        {
            case OnceKind when !TryParseDate(Date, out _):
                return "Il faut une date (aaaa-mm-jj).";
            case WeekdaysKind when Days.Count == 0 || Days.Any(d => !DayNames.Contains(d)):
                return "Il faut au moins un jour de la semaine (lun à dim).";
            case EveryHoursKind when Hours is not (>= 1 and <= 24):
                return "Le nombre d'heures doit être entre 1 et 24.";
            case EveryHoursKind when Date is not null && !TryParseDate(Date, out _):
                return "La date de départ doit être au format aaaa-mm-jj.";
        }
        return null;
    }

    /// <summary>The first run strictly after <paramref name="after"/> (local time), or null when there is none (a « once » task
    /// already past, or an invalid schedule).</summary>
    public DateTime? NextAfter(DateTime after)
    {
        if (Validate() is not null) return null;
        TryParseTime(Time, out var time);
        switch (Kind)
        {
            case OnceKind:
                TryParseDate(Date, out var day);
                var at = day.Date + time;
                return at > after ? at : null;
            case DailyKind:
            case WeekdaysKind:
                var date = after.Date;
                for (var i = 0; i < 400; i++, date = date.AddDays(1))
                {
                    var candidate = date + time;
                    if (candidate > after && (Kind == DailyKind || Days.Contains(DayNames[((int)date.DayOfWeek + 6) % 7]))) return candidate;
                }
                return null;
            default:
                var anchor = (TryParseDate(Date, out var from) ? from.Date : new DateTime(2000, 1, 1)) + time;
                var step = TimeSpan.FromHours(Hours!.Value);
                if (after < anchor) return anchor;
                var k = (long)Math.Floor((after - anchor) / step) + 1;
                return anchor + k * step;
        }
    }

    /// <summary>The latest run in (<paramref name="after"/>, <paramref name="now"/>], or null when none is due. Several missed runs
    /// count as one: the latest.</summary>
    public DateTime? LatestDue(DateTime after, DateTime now)
    {
        DateTime? latest = null;
        var cursor = after;
        for (var i = 0; i < MaxSteps; i++)
        {
            var next = NextAfter(cursor);
            if (next is null || next > now) break;
            latest = next;
            cursor = next.Value;
        }
        return latest;
    }

    /// <summary>« chaque jour à 23 h 30 », « le lundi, mercredi à 18 h », « toutes les 3 h à partir de 7 h », « le 2026-12-25 à 8 h »…</summary>
    public string Describe()
    {
        TryParseTime(Time, out var t);
        var clock = t.Minutes == 0 ? $"{t.Hours} h" : $"{t.Hours} h {t.Minutes:00}";
        return Kind switch
        {
            OnceKind => $"le {Date} à {clock}",
            DailyKind => $"chaque jour à {clock}",
            WeekdaysKind => $"chaque {string.Join(", ", Days.Select(DayLabel))} à {clock}",
            EveryHoursKind => Hours == 1 ? $"toutes les heures depuis {clock}" : $"toutes les {Hours} h depuis {clock}",
            _ => "",
        };
    }

    private static string DayLabel(string day) => day switch
    {
        "mon" => "lundi", "tue" => "mardi", "wed" => "mercredi", "thu" => "jeudi", "fri" => "vendredi", "sat" => "samedi", "sun" => "dimanche",
        _ => day,
    };
}
