using System.Globalization;
using System.Text.Json;
using Notcho.Chips;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// The to-do lists: the person's own lists, and the smart ones over them (My Day, Important, Planned, All). A task can
/// have steps, a note, a day and time it's due, a reminder and a repeat, a star, and a place on today's My Day.
/// Checking a task off keeps it under Completed - struck through - for as long as Settings says, so a slip of the
/// pointer can be undone and the day's work stays in sight; after that it's deleted on its own. A repeating one checked
/// off comes back, due the next time. What's open on the tab (the task shown in full, the folds, the search) is kept
/// here, as the tab is built again on every change.
/// </summary>
/// <remarks>
/// Settings sync merges the tasks task by task (<see cref="TaskMerge"/>), so each change is timed
/// (<see cref="TaskItem.Changed"/>) and a deleted task or list is kept, without its words, for
/// <see cref="TaskMerge.KeepDeleted"/>: another computer's copy would bring it back otherwise.
/// </remarks>
[Singleton]
public sealed class TasksService
{
    readonly TasksSettings settings;
    readonly TimeProvider time;
    readonly Celebrations? celebrations;
    readonly List<TaskItem> tasks = [];
    readonly List<TaskList> lists = [];
    /// <summary>What's been deleted, kept for Settings sync.</summary>
    readonly List<TaskItem> goneTasks = [];
    readonly List<TaskList> goneLists = [];

    public TasksService(TasksSettings settings, TimeProvider time, Celebrations? celebrations = null)
    {
        this.settings = settings;
        this.time = time;
        this.celebrations = celebrations;
        this.Reload();
        this.Prune();
        settings.Changed += (_, key) =>
        {
            if (key is nameof(TasksSettings.TasksSort) or nameof(TasksSettings.TasksKeepDone) or nameof(TasksSettings.TasksHidden))
            {
                this.Prune();
                this.Raise();
            }
            // From another computer (a write here doesn't say so): what's shown is put together again.
            else if (key is nameof(TasksSettings.Tasks) or nameof(TasksSettings.TasksLists))
            {
                this.Reload();
                if (this.Opened != null && this.Find(this.Opened) == null)
                    this.Opened = null;
                this.Raise();
            }
        };
    }

    /// <summary>The tasks and lists as saved, the deleted ones apart; the first list is always there.</summary>
    void Reload()
    {
        var tasks = Load(this.settings.Tasks, TasksJson.Default.ListTaskItem);
        var lists = Load(this.settings.TasksLists, TasksJson.Default.ListTaskList);
        Split(tasks, this.tasks, this.goneTasks, t => t.Deleted);
        Split(lists, this.lists, this.goneLists, l => l.Deleted);
        if (!this.lists.Any(l => l.Id == TaskLists.Default))
            this.lists.Insert(0, new TaskList(TaskLists.Default, null));
    }

    static void Split<T>(List<T> saved, List<T> live, List<T> gone, Func<T, bool> deleted)
    {
        live.Clear();
        live.AddRange(saved.Where(x => !deleted(x)));
        gone.Clear();
        gone.AddRange(saved.Where(deleted));
    }

    DateTimeOffset Utc => this.time.GetUtcNow();

    /// <summary>A task deleted: kept for Settings sync, without its words.</summary>
    TaskItem Gone(TaskItem task) => task with { Deleted = true, Changed = this.Utc, Text = "", Notes = null, Steps = [], Remind = null };

    /// <summary>A task or a list was added, changed or deleted, or what the tab has open changed.</summary>
    public event EventHandler? Changed;

    /// <summary>A task's reminder time came (see <see cref="RemindDue"/>).</summary>
    public event EventHandler<TaskItem>? Reminding;

    DateTime Now => this.time.GetLocalNow().DateTime;

    DateOnly Today => DateOnly.FromDateTime(this.Now);

    CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>Every task: what's still to do by due date, then what's done, the latest first.</summary>
    public IReadOnlyList<TaskItem> Tasks => TaskRules.Sorted(this.tasks.Where(t => !t.IsDone), TaskSort.Due, this.Culture)
        .Concat(this.tasks.Where(t => t.IsDone).OrderByDescending(t => t.Completed))
        .ToList();

    public IReadOnlyList<TaskList> Lists => this.lists;

    public int Remaining => this.tasks.Count(t => !t.IsDone);

    public TaskSort Sort => this.settings.TasksSort;

    /// <summary>Days a checked-off task is kept; 0 keeps them.</summary>
    public double KeepDone => this.settings.TasksKeepDone;

    /// <summary>The smart lists Settings shows.</summary>
    public IReadOnlyList<string> SmartViews => TaskViews.Smart.Where(v => !this.settings.TasksHidden.Contains(v)).ToList();

    /// <summary>The list the tab shows: the one it was left on, or the first list if that's gone or turned off.</summary>
    public string View
    {
        get
        {
            var view = this.settings.TasksView;
            var list = TaskViews.ListOf(view);
            var there = list == null ? this.SmartViews.Contains(view) : this.lists.Any(l => l.Id == list);
            return there ? view : TaskViews.Of(TaskLists.Default);
        }
    }

    public TaskList? ListNamed(string id) => this.lists.FirstOrDefault(l => l.Id == id);

    public TaskItem? Find(string id) => this.tasks.FirstOrDefault(t => t.Id == id);

    /// <summary>What's still to do on a view, in the order it's sorted.</summary>
    public IReadOnlyList<TaskItem> ToDo(string view)
    {
        var today = this.Today;
        return TaskRules.Sorted(this.tasks.Where(t => !t.IsDone && TaskRules.InView(t, view, today)), this.Sort, this.Culture);
    }

    /// <summary>What's checked off on a view, the latest first.</summary>
    public IReadOnlyList<TaskItem> Done(string view)
    {
        var today = this.Today;
        return this.tasks.Where(t => t.IsDone && TaskRules.InView(t, view, today)).OrderByDescending(t => t.Completed).ToList();
    }

    public int Count(string view) => this.ToDo(view).Count;

    /// <summary>What My Day suggests putting on it.</summary>
    public IReadOnlyList<TaskItem> Suggestions => TaskRules.Suggestions(this.tasks, this.Today);

    /// <summary>The tasks whose text, steps or note have what was searched for, to do first.</summary>
    public IReadOnlyList<TaskItem> Found
    {
        get
        {
            if (this.Search is not { } search)
                return [];
            var compare = this.Culture.CompareInfo;
            bool Has(string? text) => text != null && compare.IndexOf(text, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
            return this.Tasks.Where(t => Has(t.Text) || Has(t.Notes) || t.Steps.Any(s => Has(s.Text))).ToList();
        }
    }

    #region What the tab has open

    /// <summary>The task shown in full on the tab, if any.</summary>
    public string? Opened { get; private set; }

    /// <summary>A task or list whose Delete was pressed once and waits for the second press.</summary>
    public string? Confirming { get; private set; }

    /// <summary>What's been searched for, while the tab shows what's found.</summary>
    public string? Search { get; private set; }

    public bool ShowingDone { get; private set; }

    public bool ShowingSuggestions { get; private set; }

    public bool ShowingSort { get; private set; }

    /// <summary>The list's own options (its name, colour, deleting it) are open.</summary>
    public bool EditingList { get; private set; }

    /// <summary>How long a box handed the keyboard (see <see cref="HandOver"/>) waits for the tab built again to make it.</summary>
    static readonly TimeSpan HandOverFor = TimeSpan.FromSeconds(2);

    /// <summary>The box typed in on the tab, and how to ask it whether it still has the keyboard.</summary>
    object? typingBox;
    Func<bool>? hasKeyboard;

    /// <summary>The box the tab built next takes the keyboard in, and since when.</summary>
    string? handOver;
    DateTimeOffset handOverAt;

    /// <summary>What's typed in each box and not yet sent: the tab is built again on every change, the boxes with it.</summary>
    readonly Dictionary<string, string> drafts = [];

    /// <summary>Typing on the tab started or stopped. Not <see cref="Changed"/>, which would build the tab again under it.</summary>
    public event EventHandler? TypingChanged;

    /// <summary>
    /// A box on the tab has the keyboard now, which holds the panel open. Asked of the box each time, never remembered:
    /// a box can lose the keyboard without saying so (thrown away as the tab's built again, another app clicked), and a
    /// remembered answer then held the panel open for good.
    /// </summary>
    public bool IsTyping => this.hasKeyboard?.Invoke() == true;

    /// <summary>A box shown only when asked for (a new list's name, a day typed), by its key.</summary>
    public string? Asking { get; private set; }

    /// <summary>Shows a box asked for, which takes the keyboard, or hides it when it's asked for again.</summary>
    public void Ask(string? key)
    {
        this.Asking = this.Asking == key ? null : key;
        if (this.Asking != null)
            this.HandOver(this.Asking);
        this.Raise();
    }

    /// <summary>The box of this key in the tab built next takes the keyboard: the next task after Return, a box just asked for.</summary>
    public void HandOver(string key)
    {
        this.handOver = key;
        this.handOverAt = this.time.GetUtcNow();
    }

    /// <summary>Whether a box just made is the one handed the keyboard, lately: once only.</summary>
    public bool TakesOver(string key)
    {
        if (this.handOver != key || this.time.GetUtcNow() - this.handOverAt > HandOverFor)
            return false;
        this.handOver = null;
        return true;
    }

    /// <summary>A box was clicked in, or took the keyboard handed it.</summary>
    public void StartTyping(object box, Func<bool> hasKeyboard)
    {
        this.typingBox = box;
        this.hasKeyboard = hasKeyboard;
        this.TypingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The box typed in lost the keyboard; only it stops the typing, not one the tab's rebuilding threw away.</summary>
    public void StopTyping(object box)
    {
        if (this.typingBox != box)
            return;
        this.typingBox = null;
        this.hasKeyboard = null;
        this.drafts.Clear();
        this.TypingChanged?.Invoke(this, EventArgs.Empty);
    }

    public string? Draft(string key) => this.drafts.GetValueOrDefault(key);

    public void SetDraft(string key, string text) => this.drafts[key] = text;

    /// <summary>A box's answer sent: what was typed in it is gone, and a box shown only when asked goes.</summary>
    public void Answered(string key)
    {
        this.drafts.Remove(key);
        if (this.Asking == key)
            this.Asking = null;
    }

    public void SetView(string view)
    {
        this.settings.TasksView = view;
        this.Search = null;
        this.Opened = null;
        this.Confirming = null;
        this.EditingList = false;
        this.Asking = null;
        this.Raise();
    }

    /// <summary>Shows a task in full, or folds it away again.</summary>
    public void Open(string? id)
    {
        this.Opened = this.Opened == id ? null : id;
        this.Confirming = null;
        this.Asking = null;
        this.Raise();
    }

    public void SetSearch(string? text)
    {
        text = text?.Trim();
        this.Search = String.IsNullOrEmpty(text) ? null : text;
        this.Opened = null;
        if (this.Search != null)
            Usage.Action("tasks.search");
        this.Raise();
    }

    public void ShowDone() => this.Flip(() => this.ShowingDone = !this.ShowingDone);

    public void ShowSuggestions() => this.Flip(() => this.ShowingSuggestions = !this.ShowingSuggestions);

    public void ShowSort() => this.Flip(() => this.ShowingSort = !this.ShowingSort);

    public void EditList() => this.Flip(() =>
    {
        this.EditingList = !this.EditingList;
        this.Confirming = null;
    });

    void Flip(Action change)
    {
        change();
        this.Raise();
    }

    public void SetSort(TaskSort sort)
    {
        this.ShowingSort = false;
        Usage.Action("tasks.sort", ("by", sort.ToString()));
        if (sort == this.settings.TasksSort)
            this.Raise();
        else
            this.settings.TasksSort = sort;
    }

    /// <summary>The first press of a Delete asks again; the second (on the same thing) says to go ahead.</summary>
    public bool Confirm(string id)
    {
        if (this.Confirming == id)
        {
            this.Confirming = null;
            return true;
        }
        this.Confirming = id;
        this.Raise();
        return false;
    }

    #endregion

    #region Tasks

    /// <summary>
    /// Adds a task, due when its last words say ("Call Sam tomorrow 3pm"; see <see cref="TaskDue.Read"/>), to the list
    /// <paramref name="view"/> is, or the first one; on My Day, starred or due today when added there.
    /// </summary>
    public TaskItem? Add(string text, string? view = null)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;

        var today = this.Today;
        var typed = TaskDue.Read(text, this.Now);
        var list = view == null ? null : TaskViews.ListOf(view);
        var task = new TaskItem(Guid.NewGuid().ToString("N"), typed.Text, this.time.GetUtcNow(), null, typed.Due, typed.At)
        {
            List = list != null && this.lists.Any(l => l.Id == list) ? list : TaskLists.Default,
            MyDay = view == TaskViews.MyDay ? today : null,
            Important = view == TaskViews.Important
        };
        if (view == TaskViews.Planned && task.Due == null)
            task = task with { Due = today };
        this.tasks.Add(task);
        Usage.Action("tasks.add");
        this.Save();
        return task;
    }

    /// <summary>Checks a task off, or puts a checked one back. A repeating one checked off comes back, due the next time.</summary>
    public void Toggle(string id)
    {
        var i = this.tasks.FindIndex(t => t.Id == id);
        if (i < 0)
            return;

        var task = this.tasks[i];
        var today = this.Today;
        this.tasks[i] = task with { Completed = task.IsDone ? null : this.Utc, Changed = this.Utc };
        if (!task.IsDone)
        {
            Usage.Action("tasks.done");
            if (TaskRules.Repeated(task, today, Guid.NewGuid().ToString("N"), this.time.GetUtcNow()) is { } next)
                this.tasks.Add(next);
            if (this.Opened == id)
                this.Opened = null;
            // The last of today's My Day: a little celebration, if decorations are up and say so.
            if (task.MyDay == today && !this.tasks.Any(t => !t.IsDone && t.MyDay == today))
                this.celebrations?.Celebrate("tasks");
        }
        this.Save();
    }

    public void Delete(string id)
    {
        var i = this.tasks.FindIndex(t => t.Id == id);
        if (i < 0)
            return;
        this.goneTasks.Add(this.Gone(this.tasks[i]));
        this.tasks.RemoveAt(i);
        if (this.Opened == id)
            this.Opened = null;
        this.Save();
    }

    public void Rename(string id, string text)
    {
        text = text.Trim();
        if (text.Length > 0)
            this.Change(id, t => t with { Text = text });
    }

    public void SetNotes(string id, string? notes)
        => this.Change(id, t => t with { Notes = String.IsNullOrWhiteSpace(notes) ? null : notes.Trim() });

    public void ToggleImportant(string id)
    {
        Usage.Action("tasks.important");
        this.Change(id, t => t with { Important = !t.Important });
    }

    /// <summary>Puts a task on today's My Day, or takes it off.</summary>
    public void ToggleMyDay(string id)
    {
        var today = this.Today;
        Usage.Action("tasks.myday");
        this.Change(id, t => t with { MyDay = t.MyDay == today ? null : today });
    }

    /// <summary>When a task is due: a day, perhaps a time on it. Without a day it can't repeat.</summary>
    public void SetDue(string id, DateOnly? due, TimeOnly? at)
        => this.Change(id, t => t with { Due = due, At = due == null ? null : at, Repeat = due == null ? TaskRepeat.Never : t.Repeat });

    /// <summary>
    /// Moves tasks still to do on to <paramref name="day"/>, each keeping its time: the end of the day's wrap-up putting
    /// what's left off till tomorrow. Saved once for them all, each stamped as changed for Settings sync.
    /// </summary>
    public void PutOff(IReadOnlyCollection<string> ids, DateOnly day)
    {
        var moving = this.tasks.Select((t, i) => (t, i)).Where(x => !x.t.IsDone && ids.Contains(x.t.Id)).ToList();
        if (moving.Count == 0)
            return;
        foreach (var (task, i) in moving)
            this.tasks[i] = task with { Due = day, Changed = this.Utc };
        this.Save();
    }

    /// <summary>How often it comes back; one with no day is due today, so it has a day to come back after.</summary>
    public void SetRepeat(string id, TaskRepeat repeat)
    {
        Usage.Action("tasks.repeat", ("every", repeat.ToString()));
        this.Change(id, t => t with { Repeat = repeat, Due = repeat == TaskRepeat.Never ? t.Due : t.Due ?? this.Today });
    }

    public void SetRemind(string id, DateTime? at)
    {
        if (at != null)
            Usage.Action("tasks.remind");
        this.Change(id, t => t with { Remind = at, Reminded = false });
    }

    public void Move(string id, string list)
    {
        if (this.lists.Any(l => l.Id == list))
            this.Change(id, t => t with { List = list });
    }

    public void AddStep(string id, string text)
    {
        text = text.Trim();
        if (text.Length > 0)
            this.Change(id, t => t with { Steps = [.. t.Steps, new TaskStep(Guid.NewGuid().ToString("N"), text)] });
    }

    public void ToggleStep(string id, string step)
        => this.Change(id, t => t with { Steps = t.Steps.Select(s => s.Id == step ? s with { Done = !s.Done } : s).ToList() });

    public void DeleteStep(string id, string step)
        => this.Change(id, t => t with { Steps = t.Steps.Where(s => s.Id != step).ToList() });

    void Change(string id, Func<TaskItem, TaskItem> change)
    {
        var i = this.tasks.FindIndex(t => t.Id == id);
        if (i < 0)
            return;
        this.tasks[i] = change(this.tasks[i]) with { Changed = this.Utc };
        this.Save();
    }

    /// <summary>
    /// Deletes tasks checked off longer ago than Settings keeps them, and forgets what was deleted longer ago than
    /// <see cref="TaskMerge.KeepDeleted"/>. Cheap; called on the notch's clock.
    /// </summary>
    public void Prune()
    {
        var changed = false;
        var days = this.settings.TasksKeepDone;
        if (days > 0)
        {
            var cutoff = this.Utc - TimeSpan.FromDays(days);
            var old = this.tasks.Where(t => t.Completed < cutoff).ToList();
            this.goneTasks.AddRange(old.Select(this.Gone));
            changed = this.tasks.RemoveAll(t => t.Completed < cutoff) > 0;
        }

        var forget = this.Utc - TaskMerge.KeepDeleted;
        changed |= this.goneTasks.RemoveAll(t => t.Touched < forget) > 0;
        if (this.goneLists.RemoveAll(l => (l.Changed ?? l.Created) < forget) > 0)
            this.SaveLists();
        if (changed)
            this.Save();
    }

    /// <summary>
    /// Gives the reminders whose time has come, once each: each is marked as given and raised as <see cref="Reminding"/>,
    /// the last of them opened on the tab when Settings says a reminder opens the notch.
    /// </summary>
    public void RemindDue()
    {
        var due = TaskRules.ToRemind(this.tasks, this.Now).ToList();
        if (due.Count == 0)
            return;

        foreach (var task in due)
        {
            var i = this.tasks.FindIndex(t => t.Id == task.Id);
            this.tasks[i] = task with { Reminded = true, Changed = this.Utc };
        }
        if (this.settings.TasksRemindOpen)
        {
            var last = due[^1];
            if (!TaskRules.InView(last, this.View, this.Today))
                this.settings.TasksView = TaskViews.Of(last.List);
            this.Search = null;
            this.Opened = last.Id;
        }
        this.Save();
        foreach (var task in due)
            this.Reminding?.Invoke(this, task);
    }

    #endregion

    #region Lists

    /// <summary>A list's name: the first one's is Tasks, in Notcho's language, until it's renamed.</summary>
    public string NameOf(TaskList list, string firstName) => list.Name ?? firstName;

    /// <summary>Adds a list in the next colour, and shows it.</summary>
    public void AddList(string name)
    {
        name = name.Trim();
        if (name.Length == 0)
            return;
        var list = new TaskList(Guid.NewGuid().ToString("N"), name, this.lists.Count % TaskLists.Colours.Length) { Created = this.Utc };
        this.lists.Add(list);
        Usage.Action("tasks.list.add");
        this.SaveLists();
        this.SetView(TaskViews.Of(list.Id));
    }

    public void RenameList(string id, string name)
    {
        name = name.Trim();
        if (name.Length > 0)
            this.ChangeList(id, l => l with { Name = name });
    }

    public void SetListColour(string id, int colour) => this.ChangeList(id, l => l with { Colour = colour });

    void ChangeList(string id, Func<TaskList, TaskList> change)
    {
        var i = this.lists.FindIndex(l => l.Id == id);
        if (i < 0)
            return;
        this.lists[i] = change(this.lists[i]) with { Changed = this.Utc };
        this.SaveLists();
        this.Raise();
    }

    /// <summary>Deletes a list and every task on it. The first list stays.</summary>
    public void DeleteList(string id)
    {
        var i = this.lists.FindIndex(l => l.Id == id);
        if (id == TaskLists.Default || i < 0)
            return;
        this.goneLists.Add(this.lists[i] with { Deleted = true, Changed = this.Utc, Name = null });
        this.lists.RemoveAt(i);
        this.goneTasks.AddRange(this.tasks.Where(t => t.List == id).Select(this.Gone));
        this.tasks.RemoveAll(t => t.List == id);
        this.EditingList = false;
        this.SaveLists();
        this.Save();
    }

    #endregion

    /// <summary>Saved in one order on every computer (see <see cref="TaskMerge.Order(IEnumerable{TaskItem})"/>), the deleted with the rest.</summary>
    void Save()
    {
        this.settings.Tasks = JsonSerializer.Serialize(TaskMerge.Order(this.tasks.Concat(this.goneTasks)), TasksJson.Default.ListTaskItem);
        this.Raise();
    }

    void SaveLists() => this.settings.TasksLists = JsonSerializer.Serialize(TaskMerge.Order(this.lists.Concat(this.goneLists)), TasksJson.Default.ListTaskList);

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);

    static List<T> Load<T>(string? json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<List<T>> info)
    {
        if (String.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize(json, info) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
