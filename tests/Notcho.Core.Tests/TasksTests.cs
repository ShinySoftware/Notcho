using System.Globalization;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The task lists: which tasks each view shows and in what order, repeats, My Day's suggestions, reminders, lists and
/// tasks saved before there were lists. Monday 21 December 2026, twenty past two in the afternoon, throughout.
/// </summary>
public sealed class TasksTests
{
    static readonly DateTime Now = new(2026, 12, 21, 14, 20, 0);
    static readonly DateOnly Today = DateOnly.FromDateTime(Now);
    static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    static TaskItem Task(string text, int? dueIn = null, string? at = null, int createdAgo = 0) => new(
        text, text, new DateTimeOffset(Now, TimeSpan.Zero).AddMinutes(-createdAgo), null,
        dueIn == null ? null : Today.AddDays(dueIn.Value),
        at == null ? null : TimeOnly.Parse(at, CultureInfo.InvariantCulture));

    static (TasksService Tasks, TasksSettings Settings, Clock Clock) Service(string? json = null)
    {
        var settings = new TasksSettings();
        settings.Bind(new DrawTests.MemorySettings());
        settings.Tasks = json;
        var clock = new Clock(Now);
        return (new TasksService(settings, clock), settings, clock);
    }

    [Theory]
    [InlineData(TaskRepeat.Daily, "2026-12-21", "2026-12-22")]
    [InlineData(TaskRepeat.Weekdays, "2026-12-25", "2026-12-28")]
    [InlineData(TaskRepeat.Weekdays, "2026-12-26", "2026-12-28")]
    [InlineData(TaskRepeat.Weekdays, "2026-12-21", "2026-12-22")]
    [InlineData(TaskRepeat.Weekly, "2026-12-21", "2026-12-28")]
    [InlineData(TaskRepeat.Monthly, "2027-01-31", "2027-02-28")]
    [InlineData(TaskRepeat.Yearly, "2028-02-29", "2029-02-28")]
    public void ARepeatComesDueTheNextTime(TaskRepeat repeat, string from, string next)
        => Assert.Equal(DateOnly.Parse(next, CultureInfo.InvariantCulture), TaskRules.Next(repeat, DateOnly.Parse(from, CultureInfo.InvariantCulture)));

    [Fact]
    public void ARepeatCheckedOffLateComesBackOnceNotForEveryDayMissed()
    {
        // Due weekly on Mondays, last done three weeks ago: it comes back today, the Monday still to come.
        var task = Task("Bins", dueIn: -21) with { Repeat = TaskRepeat.Weekly, Remind = Today.AddDays(-21).ToDateTime(new TimeOnly(8, 0)), Reminded = true };
        var next = TaskRules.Repeated(task, Today, "next", new DateTimeOffset(Now, TimeSpan.Zero))!;
        Assert.Equal(Today, next.Due);
        Assert.Equal(Today.ToDateTime(new TimeOnly(8, 0)), next.Remind);
        Assert.False(next.Reminded);
    }

    [Fact]
    public void ARepeatStartsItsStepsAgainAndIsOffMyDay()
    {
        var task = Task("Review", dueIn: 0) with
        {
            Repeat = TaskRepeat.Daily,
            MyDay = Today,
            Steps = [new TaskStep("a", "Read", Done: true)],
            Important = true
        };
        var next = TaskRules.Repeated(task, Today, "next", new DateTimeOffset(Now, TimeSpan.Zero))!;
        Assert.Equal("next", next.Id);
        Assert.Equal(Today.AddDays(1), next.Due);
        Assert.Null(next.MyDay);
        Assert.Null(next.Completed);
        Assert.False(next.Steps[0].Done);
        Assert.True(next.Important);
        Assert.Null(TaskRules.Repeated(task with { Repeat = TaskRepeat.Never }, Today, "x", DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void ByDueWhatsDueComesFirstThenTheRestAsAdded()
    {
        TaskItem[] tasks = [Task("later", createdAgo: 1), Task("soon at 9", 1, "09:00"), Task("soon", 1), Task("first", createdAgo: 5), Task("overdue", -2)];
        var sorted = TaskRules.Sorted(tasks, TaskSort.Due, Us).Select(t => t.Text);
        Assert.Equal(["overdue", "soon", "soon at 9", "first", "later"], sorted);
    }

    [Fact]
    public void ByImportanceTheStarredComeFirst()
    {
        TaskItem[] tasks = [Task("b", 3), Task("a") with { Important = true }, Task("c", 1) with { Important = true }];
        Assert.Equal(["c", "a", "b"], TaskRules.Sorted(tasks, TaskSort.Importance, Us).Select(t => t.Text));
        Assert.Equal(["a", "b", "c"], TaskRules.Sorted(tasks, TaskSort.Alphabetical, Us).Select(t => t.Text));
    }

    [Theory]
    [InlineData(-1, TaskPlanned.Earlier)]
    [InlineData(0, TaskPlanned.Today)]
    [InlineData(1, TaskPlanned.Tomorrow)]
    [InlineData(6, TaskPlanned.ThisWeek)]
    [InlineData(7, TaskPlanned.Later)]
    public void PlannedGroupsByWhenItsDue(int days, TaskPlanned planned)
        => Assert.Equal(planned, TaskRules.PlannedOf(Today.AddDays(days), Today));

    [Fact]
    public void EachViewShowsItsOwn()
    {
        var mine = Task("mine") with { List = "work", MyDay = Today, Important = true };
        var yesterday = Task("yesterday's") with { MyDay = Today.AddDays(-1) };
        Assert.True(TaskRules.InView(mine, TaskViews.MyDay, Today));
        Assert.False(TaskRules.InView(yesterday, TaskViews.MyDay, Today));
        Assert.True(TaskRules.InView(mine, TaskViews.Important, Today));
        Assert.False(TaskRules.InView(mine, TaskViews.Planned, Today));
        Assert.True(TaskRules.InView(mine, TaskViews.Of("work"), Today));
        Assert.False(TaskRules.InView(mine, TaskViews.Of(TaskLists.Default), Today));
        Assert.True(TaskRules.InView(yesterday, TaskViews.All, Today));
    }

    [Fact]
    public void MyDaySuggestsWhatsDueAndWhatWasLeftFromBefore()
    {
        TaskItem[] tasks =
        [
            Task("due today", 0), Task("overdue", -1), Task("tomorrow", 1), Task("whenever"),
            Task("left yesterday") with { MyDay = Today.AddDays(-1) },
            Task("already on it", 0) with { MyDay = Today },
            Task("done", 0) with { Completed = DateTimeOffset.UnixEpoch }
        ];
        Assert.Equal(["overdue", "due today", "left yesterday"], TaskRules.Suggestions(tasks, Today).Select(t => t.Text));
    }

    [Fact]
    public void RemindersOfferedAreSensibleTimes()
    {
        Assert.Equal(new DateTime(2026, 12, 21, 17, 0, 0), TaskRules.LaterToday(Now));
        Assert.Null(TaskRules.LaterToday(new DateTime(2026, 12, 21, 20, 0, 0)));
        Assert.Equal(new DateTime(2026, 12, 22, 9, 0, 0), TaskRules.TomorrowMorning(Now));
        Assert.Equal(new DateTime(2026, 12, 28, 9, 0, 0), TaskRules.NextWeek(Now));
    }

    [Theory]
    [InlineData("Friday 3pm", "2026-12-25", "15:00")]
    [InlineData("tomorrow", "2026-12-22", null)]
    [InlineData("Jan 5", "2027-01-05", null)]
    [InlineData("Dec 30 9:30 AM", "2026-12-30", "09:30")]
    [InlineData("12/1/2026", "2026-12-01", null)]
    public void ADayIsTypedAnyWay(string typed, string day, string? at)
    {
        var when = TaskRules.ReadWhen(typed, Now, Us)!.Value;
        Assert.Equal(DateOnly.Parse(day, CultureInfo.InvariantCulture), when.Day);
        Assert.Equal(at == null ? null : TimeOnly.Parse(at, CultureInfo.InvariantCulture), when.At);
    }

    [Fact]
    public void NothingTypedIsNoDay()
    {
        Assert.Null(TaskRules.ReadWhen("  ", Now, Us));
        Assert.Null(TaskRules.ReadWhen("someday", Now, Us));
    }

    [Fact]
    public void TasksSavedBeforeListsAreOnTheFirstList()
    {
        var (tasks, _, _) = Service("""[{"Id":"1","Text":"Old","Created":"2026-12-20T10:00:00+00:00","Completed":null,"Due":null,"At":null}]""");
        var task = Assert.Single(tasks.Tasks);
        Assert.Equal(TaskLists.Default, task.List);
        Assert.Empty(task.Steps);
        Assert.Equal(TaskRepeat.Never, task.Repeat);
        Assert.Equal([TaskLists.Default], tasks.Lists.Select(l => l.Id));
    }

    [Fact]
    public void AddingOnAViewPutsTheTaskThere()
    {
        var (tasks, _, _) = Service();
        tasks.AddList("Work");
        var work = tasks.Lists[1].Id;
        Assert.Equal(TaskViews.Of(work), tasks.View);

        var onWork = tasks.Add("Report", TaskViews.Of(work))!;
        var myDay = tasks.Add("Walk", TaskViews.MyDay)!;
        var starred = tasks.Add("Taxes", TaskViews.Important)!;
        var planned = tasks.Add("Dentist", TaskViews.Planned)!;
        var typed = tasks.Add("Call Sam tomorrow 3pm", TaskViews.Planned)!;

        Assert.Equal(work, onWork.List);
        Assert.Equal(Today, myDay.MyDay);
        Assert.Equal(TaskLists.Default, myDay.List);
        Assert.True(starred.Important);
        Assert.Equal(Today, planned.Due);
        Assert.Equal(Today.AddDays(1), typed.Due);
        Assert.Equal(["Report"], tasks.ToDo(TaskViews.Of(work)).Select(t => t.Text));
    }

    [Fact]
    public void CheckingOffARepeatAddsTheNextOne()
    {
        var (tasks, _, _) = Service();
        var task = tasks.Add("Water the plants")!;
        tasks.SetRepeat(task.Id, TaskRepeat.Daily);
        Assert.Equal(Today, tasks.Find(task.Id)!.Due);

        tasks.Toggle(task.Id);
        Assert.True(tasks.Find(task.Id)!.IsDone);
        var next = Assert.Single(tasks.ToDo(TaskViews.All));
        Assert.Equal(Today.AddDays(1), next.Due);
        Assert.Equal(TaskRepeat.Daily, next.Repeat);
    }

    [Fact]
    public void TakingTheDayOffStopsTheRepeat()
    {
        var (tasks, _, _) = Service();
        var task = tasks.Add("Stretch")!;
        tasks.SetRepeat(task.Id, TaskRepeat.Weekdays);
        tasks.SetDue(task.Id, null, null);
        Assert.Equal(TaskRepeat.Never, tasks.Find(task.Id)!.Repeat);
    }

    [Fact]
    public void AReminderIsGivenOnceWhenItsTimeComes()
    {
        var (tasks, settings, clock) = Service();
        var task = tasks.Add("Call the bank")!;
        tasks.SetRemind(task.Id, Now.AddMinutes(5));
        var reminded = new List<string>();
        tasks.Reminding += (_, t) => reminded.Add(t.Id);

        tasks.RemindDue();
        Assert.Empty(reminded);

        clock.Now = Now.AddMinutes(6);
        tasks.RemindDue();
        tasks.RemindDue();
        Assert.Equal([task.Id], reminded);
        Assert.Equal(task.Id, tasks.Opened);
        Assert.Equal(TaskViews.Of(TaskLists.Default), settings.TasksView);
    }

    [Fact]
    public void StepsAreCheckedOffOnTheirOwn()
    {
        var (tasks, _, _) = Service();
        var task = tasks.Add("Move house")!;
        tasks.AddStep(task.Id, "Boxes");
        tasks.AddStep(task.Id, "Van");
        tasks.AddStep(task.Id, "  ");
        var steps = tasks.Find(task.Id)!.Steps;
        Assert.Equal(["Boxes", "Van"], steps.Select(s => s.Text));

        tasks.ToggleStep(task.Id, steps[0].Id);
        tasks.DeleteStep(task.Id, steps[1].Id);
        Assert.True(Assert.Single(tasks.Find(task.Id)!.Steps).Done);
    }

    [Fact]
    public void DeletingAListDeletesItsTasksButNeverTheFirst()
    {
        var (tasks, _, _) = Service();
        tasks.AddList("Shopping");
        var shopping = tasks.Lists[1].Id;
        tasks.Add("Milk", TaskViews.Of(shopping));
        tasks.Add("Keep");

        tasks.DeleteList(TaskLists.Default);
        tasks.DeleteList(shopping);
        Assert.Equal([TaskLists.Default], tasks.Lists.Select(l => l.Id));
        Assert.Equal(["Keep"], tasks.Tasks.Select(t => t.Text));
        Assert.Equal(TaskViews.Of(TaskLists.Default), tasks.View);
    }

    [Fact]
    public void CheckedOffTasksStayAsLongAsSettingsSay()
    {
        var (tasks, settings, clock) = Service();
        var task = tasks.Add("Done thing")!;
        tasks.Toggle(task.Id);

        clock.Now = Now.AddDays(2);
        settings.TasksKeepDone = 7;
        tasks.Prune();
        Assert.Single(tasks.Done(TaskViews.All));

        settings.TasksKeepDone = 0;
        clock.Now = Now.AddDays(400);
        tasks.Prune();
        Assert.Single(tasks.Done(TaskViews.All));

        settings.TasksKeepDone = 1;
        Assert.Empty(tasks.Done(TaskViews.All));
    }

    [Fact]
    public void ASmartListTurnedOffIsntShown()
    {
        var (tasks, settings, _) = Service();
        settings.TasksView = TaskViews.MyDay;
        Assert.Equal(TaskViews.MyDay, tasks.View);
        settings.TasksHidden = [TaskViews.MyDay];
        Assert.Equal(TaskViews.Of(TaskLists.Default), tasks.View);
        Assert.DoesNotContain(TaskViews.MyDay, tasks.SmartViews);
    }

    [Fact]
    public void SearchFindsTextStepsAndNotes()
    {
        var (tasks, _, _) = Service();
        var a = tasks.Add("Buy paint")!;
        var b = tasks.Add("Garden")!;
        tasks.AddStep(b.Id, "Paint the fence");
        var c = tasks.Add("Call")!;
        tasks.SetNotes(c.Id, "about the painter");
        tasks.Add("Nothing here");

        tasks.SetSearch("PAINT");
        Assert.Equivalent(new[] { a.Id, b.Id, c.Id }, tasks.Found.Select(t => t.Id).ToArray());
        tasks.SetSearch(" ");
        Assert.Null(tasks.Search);
    }

    /// <summary>What Settings sync does as one computer's tasks arrive at another: merged into what's there, the chip told.</summary>
    static void Arrive(TasksSettings from, TasksSettings to)
    {
        var tasks = to.Merge(nameof(TasksSettings.Tasks), System.Text.Json.Nodes.JsonValue.Create(to.Tasks ?? ""), System.Text.Json.Nodes.JsonValue.Create(from.Tasks ?? ""));
        var lists = to.Merge(nameof(TasksSettings.TasksLists), System.Text.Json.Nodes.JsonValue.Create(to.TasksLists ?? ""), System.Text.Json.Nodes.JsonValue.Create(from.TasksLists ?? ""));
        to.Tasks = tasks?.GetValue<string>();
        to.TasksLists = lists?.GetValue<string>();
        to.RaiseChanged(nameof(TasksSettings.Tasks));
    }

    [Fact]
    public void MergingIsTheSameEitherWayAndAgain()
    {
        var at = new DateTimeOffset(Now, TimeSpan.Zero);
        List<TaskItem> here = [Task("a") with { Changed = at.AddMinutes(5), Text = "a here" }, Task("b"), Task("c") with { Deleted = true, Changed = at.AddMinutes(9) }];
        List<TaskItem> there = [Task("a") with { Changed = at.AddMinutes(1), Text = "a there" }, Task("c") with { Changed = at.AddMinutes(2), Text = "c edited" }, Task("d", createdAgo: 30)];

        var one = TaskMerge.Tasks(here, there);
        var other = TaskMerge.Tasks(there, here);
        Assert.Equal(one, other);
        Assert.Equal(one, TaskMerge.Tasks(one, there));
        Assert.Equal(["d", "a here", "b", "c"], one.Select(t => t.Text));
        Assert.True(one.Single(t => t.Id == "c").Deleted);

        // A tie is settled by what's written, the same way on both.
        List<TaskItem> x = [Task("e") with { Text = "x" }];
        List<TaskItem> y = [Task("e") with { Text = "y" }];
        Assert.Equal(TaskMerge.Tasks(x, y), TaskMerge.Tasks(y, x));
    }

    [Fact]
    public void TwoComputersKeepWhatEachDid()
    {
        var (a, aSettings, clock) = Service();
        var bSettings = new TasksSettings();
        bSettings.Bind(new DrawTests.MemorySettings());
        var b = new TasksService(bSettings, clock);

        var shared = a.Add("Shared")!;
        var gone = a.Add("Goes")!;
        Arrive(aSettings, bSettings);
        Assert.Equal(2, b.Tasks.Count);

        // Each changes something of its own, and B deletes one A has.
        clock.Now = Now.AddMinutes(1);
        a.ToggleImportant(shared.Id);
        a.Add("From A");
        b.Delete(gone.Id);
        b.AddStep(shared.Id, "Hmm");
        clock.Now = Now.AddMinutes(2);
        b.Rename(shared.Id, "Shared, renamed on B");
        b.AddList("From B");

        Arrive(bSettings, aSettings);
        Arrive(aSettings, bSettings);

        foreach (var tasks in new[] { a, b })
        {
            Assert.Equivalent(new[] { "Shared, renamed on B", "From A" }, tasks.Tasks.Select(t => t.Text).ToArray());
            Assert.Equal(["tasks", "From B"], tasks.Lists.Select(l => l.Name ?? l.Id));
        }
        Assert.Equal(aSettings.Tasks, bSettings.Tasks);
        Assert.Equal(aSettings.TasksLists, bSettings.TasksLists);
    }

    [Fact]
    public void ADeletedTaskIsForgottenLongAfter()
    {
        var (tasks, settings, clock) = Service();
        var task = tasks.Add("Old")!;
        tasks.Delete(task.Id);
        Assert.Contains("\"Deleted\":true", settings.Tasks);
        Assert.Empty(tasks.Tasks);

        clock.Now = Now + TaskMerge.KeepDeleted + TimeSpan.FromDays(1);
        tasks.Prune();
        Assert.Equal("[]", settings.Tasks);
    }

    [Fact]
    public void TypingHoldsThePanelOnlyWhileABoxHasTheKeyboard()
    {
        var (tasks, _, _) = Service();
        var focused = true;
        var box = new object();
        tasks.StartTyping(box, () => focused);
        Assert.True(tasks.IsTyping);

        // The box lost the keyboard without saying so: nothing holds the panel.
        focused = false;
        Assert.False(tasks.IsTyping);

        // Another box saying it stopped changes nothing; this one does.
        focused = true;
        tasks.StopTyping(new object());
        Assert.True(tasks.IsTyping);
        tasks.StopTyping(box);
        Assert.False(tasks.IsTyping);
    }

    [Fact]
    public void TheKeyboardIsHandedOverOnceAndNotLate()
    {
        var (tasks, _, clock) = Service();
        tasks.HandOver("add");
        Assert.False(tasks.TakesOver("step:1"));
        Assert.True(tasks.TakesOver("add"));
        Assert.False(tasks.TakesOver("add"));

        tasks.Ask("list.new");
        clock.Now = Now.AddSeconds(5);
        Assert.False(tasks.TakesOver("list.new"));
    }

    sealed class Clock(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => new(this.Now, TimeSpan.Zero);
    }
}
