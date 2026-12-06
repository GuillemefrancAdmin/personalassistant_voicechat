using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Scheduling;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class SchedulingTests
{
    // The fake clock's local zone is UTC, so its local time is the instant written here.
    private static readonly DateTimeOffset Start = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero); // a Tuesday

    private static DateTime At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0);

    // ---- schedules

    [Fact]
    public void A_daily_task_runs_at_its_time_each_day()
    {
        var s = TaskSchedule.Daily("23:30");
        Assert.Equal(At(8, 23, 30), s.NextAfter(At(8, 9)));
        Assert.Equal(At(9, 23, 30), s.NextAfter(At(8, 23, 30))); // strictly after
    }

    [Fact]
    public void A_weekday_task_waits_for_its_next_chosen_day()
    {
        var s = TaskSchedule.OnDays("18:00", "mon", "wed", "fri");
        Assert.Equal(At(9, 18), s.NextAfter(At(8, 9))); // Tuesday 9 h: Wednesday 18 h
        Assert.Equal(At(11, 18), s.NextAfter(At(9, 18))); // Wednesday after 18 h: Friday
        Assert.Equal(At(14, 18), s.NextAfter(At(11, 18))); // Friday after 18 h: next Monday
    }

    [Fact]
    public void An_every_n_hours_task_follows_a_grid_from_its_start_time()
    {
        var s = TaskSchedule.EveryHours(3, "07:00", from: "2026-12-08");
        Assert.Equal(At(8, 7), s.NextAfter(At(8, 6)));
        Assert.Equal(At(8, 10), s.NextAfter(At(8, 7)));
        Assert.Equal(At(8, 10), s.NextAfter(At(8, 9, 59)));
        Assert.Equal(At(9, 4), s.NextAfter(At(9, 1, 30))); // 07 + 3k crosses midnight: 04:00 on the 9th
    }

    [Fact]
    public void A_once_task_has_no_run_after_its_time()
    {
        var s = TaskSchedule.Once(At(25, 8));
        Assert.Equal(At(25, 8), s.NextAfter(At(24, 12)));
        Assert.Null(s.NextAfter(At(25, 8)));
    }

    [Theory]
    [InlineData("daily", "7h", null, null, null)]
    [InlineData("weekdays", "07:00", null, null, null)] // no day
    [InlineData("weekdays", "07:00", null, "lun", null)] // not a day name
    [InlineData("every_hours", "07:00", null, null, 0)]
    [InlineData("every_hours", "07:00", null, null, 25)]
    [InlineData("once", "07:00", null, null, null)] // no date
    [InlineData("monthly", "07:00", null, null, null)]
    public void An_invalid_schedule_is_refused_and_never_runs(string kind, string time, string? date, string? day, int? hours)
    {
        var s = new TaskSchedule { Kind = kind, Time = time, Date = date, Days = day is null ? [] : [day], Hours = hours };
        Assert.NotNull(s.Validate());
        Assert.Null(s.NextAfter(At(8, 0)));
    }

    [Fact]
    public void Missed_runs_count_as_one_the_latest()
    {
        var s = TaskSchedule.Daily("23:30");
        Assert.Equal(At(10, 23, 30), s.LatestDue(after: At(7, 23, 30), now: At(11, 8)));
        Assert.Null(s.LatestDue(after: At(10, 23, 30), now: At(11, 8)));
    }

    [Fact]
    public void A_schedule_says_itself_in_french()
    {
        Assert.Equal("chaque jour à 23 h 30", TaskSchedule.Daily("23:30").Describe());
        Assert.Equal("chaque lundi, vendredi à 8 h", TaskSchedule.OnDays("08:00", "mon", "fri").Describe());
        Assert.Equal("toutes les 3 h depuis 7 h", TaskSchedule.EveryHours(3, "07:00").Describe());
    }

    // ---- the store

    private static TaskStore Store(TempDir dir, FakeTimeProvider? time = null) => new(dir.File(TaskStore.FileName), time ?? new FakeTimeProvider(Start));

    [Fact]
    public void A_first_load_has_only_the_memory_check_at_23_30()
    {
        using var dir = new TempDir();
        var task = Assert.Single(Store(dir).All());
        Assert.Equal(ScheduledTask.MemoryCheckId, task.Id);
        Assert.True(task.IsMemoryCheck);
        Assert.True(task.Enabled);
        Assert.Equal("chaque jour à 23 h 30", task.Schedule.Describe());
        Assert.Equal(At(8, 23, 30), task.NextRun);
    }

    [Fact]
    public void Tasks_are_remembered_between_runs()
    {
        using var dir = new TempDir();
        var created = Store(dir).Create("Météo du matin", "Donne-moi la météo de Québec.", TaskSchedule.Daily("07:00"), "a4054874").Task!;
        var again = Store(dir).Get(created.Id)!;
        Assert.Equal("Météo du matin", again.Name);
        Assert.Equal("a4054874", again.Person);
        Assert.Equal(At(9, 7), again.NextRun);
        Assert.Equal(2, Store(dir).All().Count);
    }

    [Fact]
    public void A_task_without_a_name_instruction_or_valid_schedule_is_refused()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        Assert.NotNull(store.Create(" ", "x", TaskSchedule.Daily("07:00"), null).Error);
        Assert.NotNull(store.Create("a", " ", TaskSchedule.Daily("07:00"), null).Error);
        Assert.NotNull(store.Create("a", "x", TaskSchedule.Daily("25:99"), null).Error);
        Assert.Single(store.All());
    }

    [Fact]
    public void Renaming_a_task_keeps_its_id_and_a_new_schedule_starts_from_now()
    {
        using var dir = new TempDir();
        var clock = new FakeTimeProvider(Start);
        var store = Store(dir, clock);
        var id = store.Create("a", "x", TaskSchedule.Daily("07:00"), null).Task!.Id;
        clock.Advance(TimeSpan.FromDays(3));
        var renamed = store.Update(id, t => t with { Name = "b", Schedule = TaskSchedule.Daily("07:00") }).Task!;
        Assert.Equal((id, "b"), (renamed.Id, renamed.Name));
        Assert.Null(renamed.LastScheduledFor); // same schedule said again with another list: not a new schedule

        var moved = store.Update(id, t => t with { Schedule = TaskSchedule.Daily("08:00") }).Task!;
        Assert.Equal(At(11, 9), moved.LastScheduledFor); // from now: no catch-up of the days before
    }

    [Fact]
    public void The_memory_check_can_be_moved_and_turned_off_but_not_deleted_or_changed_in_kind()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        Assert.NotNull(store.Remove(ScheduledTask.MemoryCheckId));
        var moved = store.Update(ScheduledTask.MemoryCheckId, t => t with
        {
            Schedule = TaskSchedule.Daily("22:00"), Enabled = false, Kind = ScheduledTask.InstructionKind, Instruction = "autre",
        }).Task!;
        Assert.True(moved.IsMemoryCheck);
        Assert.Equal("", moved.Instruction);
        Assert.False(moved.Enabled);
        Assert.Equal("22:00", moved.Schedule.Time);
    }

    [Fact]
    public void An_unreadable_file_is_set_aside_and_the_memory_check_is_back()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File(TaskStore.FileName), "{ not json");
        var store = Store(dir);
        Assert.Single(store.All());
        Assert.NotNull(store.BrokenFileMovedTo);
        Assert.True(File.Exists(store.BrokenFileMovedTo));
    }

    [Fact]
    public void Unread_results_are_told_once_to_their_person_or_to_anyone_when_for_nobody()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        store.AddUnread(new UnreadResult("t1", "Vérifier la mémoire", "francois", "Une note ajoutée.", At(8, 23, 30)));
        store.AddUnread(new UnreadResult("t2", "Météo", null, "Neige.", At(8, 7)));
        // Maxime hears the result meant for anyone (and not François's); it is told once.
        Assert.Equal(["Neige."], store.TakeUnreadFor("maxime").Select(u => u.Text));
        Assert.Equal(["Une note ajoutée."], store.TakeUnreadFor("francois").Select(u => u.Text));
        Assert.Empty(store.TakeUnreadFor("francois"));
        Assert.Empty(Store(dir).Unread()); // and it stays told after a restart
    }

    // ---- the planner

    private static (TaskPlanner Planner, TaskStore Store, FakeTimeProvider Clock, TempDir Dir) Plan(DateTimeOffset? at = null)
    {
        var dir = new TempDir();
        var clock = new FakeTimeProvider(at ?? Start);
        var store = Store(dir, clock);
        return (new TaskPlanner(store, clock), store, clock, dir);
    }

    [Fact]
    public void Nothing_is_due_before_the_time_and_the_run_starts_once_at_it()
    {
        var (planner, store, clock, dir) = Plan();
        using var _ = dir;
        Assert.Empty(planner.Due());
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 23, 30, 5, TimeSpan.Zero));
        var due = Assert.Single(planner.Due());
        Assert.Equal((ScheduledTask.MemoryCheckId, At(8, 23, 30), false), (due.TaskId, due.ScheduledFor, due.CatchUp));
        Assert.True(planner.TryStart(due));
        Assert.Empty(planner.Due()); // running
        planner.Finish(due.TaskId, new TaskRun { Start = At(8, 23, 30), Result = "ok" }, scheduled: true);
        Assert.Empty(planner.Due()); // not twice for the same time
        Assert.False(planner.TryStart(due));
        Assert.Equal(At(9, 23, 30), store.Get(due.TaskId)!.NextRun);
    }

    [Fact]
    public void A_run_missed_while_the_app_was_closed_happens_once_for_the_day_of_the_missed_time()
    {
        var (planner, _, clock, dir) = Plan(new DateTimeOffset(2026, 12, 8, 22, 0, 0, TimeSpan.Zero));
        using var _ = dir;
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero)); // app closed from 22 h to 8 h
        var due = Assert.Single(planner.Due());
        Assert.Equal(At(8, 23, 30), due.ScheduledFor);
        Assert.True(due.CatchUp);
        Assert.True(planner.TryStart(due));
        planner.Finish(due.TaskId, new TaskRun { Start = At(9, 8) }, scheduled: true);
        Assert.Empty(planner.Due());
    }

    [Fact]
    public void Several_missed_days_count_as_one_run()
    {
        var (planner, _, clock, dir) = Plan();
        using var _ = dir;
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero));
        var due = Assert.Single(planner.Due());
        Assert.Equal(At(11, 23, 30), due.ScheduledFor);
    }

    [Fact]
    public void A_new_task_never_catches_up_before_it_existed()
    {
        var (planner, store, clock, dir) = Plan(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        using var _ = dir;
        store.Update(ScheduledTask.MemoryCheckId, t => t with { Enabled = false });
        store.Create("Matin", "x", TaskSchedule.Daily("07:00"), null);
        Assert.Empty(planner.Due()); // 7 h today is before its creation
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 9, 7, 0, 1, TimeSpan.Zero));
        Assert.Equal(At(9, 7), Assert.Single(planner.Due()).ScheduledFor);
    }

    [Fact]
    public void Only_one_task_runs_at_a_time()
    {
        var (planner, store, clock, dir) = Plan();
        using var _ = dir;
        var other = store.Create("Autre", "x", TaskSchedule.Daily("23:30"), null).Task!;
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 23, 31, 0, TimeSpan.Zero));
        var first = planner.Due();
        Assert.Equal(2, first.Count);
        Assert.True(planner.TryStart(first[0]));
        Assert.False(planner.TryStart(first[1]));
        Assert.False(planner.TryStartNow(other.Id));
        Assert.Empty(planner.Due());
        planner.Finish(first[0].TaskId, new TaskRun { Start = At(8, 23, 31) }, scheduled: true);
        Assert.Equal(first[1].TaskId, Assert.Single(planner.Due()).TaskId);
    }

    [Fact]
    public void A_once_task_turns_itself_off_after_it_ran()
    {
        var (planner, store, clock, dir) = Plan();
        using var _ = dir;
        store.Update(ScheduledTask.MemoryCheckId, t => t with { Enabled = false });
        var id = store.Create("Une fois", "x", TaskSchedule.Once(At(8, 18)), null).Task!.Id;
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 18, 0, 30, TimeSpan.Zero));
        var due = Assert.Single(planner.Due());
        Assert.True(planner.TryStart(due));
        planner.Finish(id, new TaskRun { Start = At(8, 18) }, scheduled: true);
        Assert.False(store.Get(id)!.Enabled);
        Assert.Null(store.Get(id)!.NextRun);
    }

    [Fact]
    public void Run_now_leaves_the_schedule_alone()
    {
        var (planner, store, _, dir) = Plan(new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero));
        using var _ = dir;
        Assert.True(planner.TryStartNow(ScheduledTask.MemoryCheckId));
        planner.Finish(ScheduledTask.MemoryCheckId, new TaskRun { Start = At(8, 15), Result = "rien à vérifier" }, scheduled: false);
        var task = store.Get(ScheduledTask.MemoryCheckId)!;
        Assert.Equal(At(8, 23, 30), task.NextRun);
        Assert.Equal("rien à vérifier", task.LastRun!.Result);
    }

    [Fact]
    public void With_the_setting_off_the_missed_run_is_dropped_and_not_caught_up_later()
    {
        var (planner, _, clock, dir) = Plan();
        using var _ = dir;
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 23, 31, 0, TimeSpan.Zero));
        Assert.Equal(1, planner.SkipDue());
        clock.SetUtcNow(new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero)); // setting turned back on next morning
        Assert.Empty(planner.Due());
    }
}
