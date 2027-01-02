#if DEBUG
using System.ComponentModel;
using Microsoft.Maui.DevFlow.Agent.Core;
using Notcho.Services.Deck;
using Notcho.Views;
using PostRules = Notcho.Services.PostText;

namespace Notcho;

/// <summary>
/// Shortcuts for DevFlow automation in debug builds: the notch opens on hover, which automation can't do,
/// and pairing a phone needs the code the notch shows. Compiled into every head (the Windows and Linux projects link
/// this file), so each can be driven the same way; what reads a Mac's own windows or screens says so where it can't.
/// </summary>
public static class DevFlowActions
{
    static IServiceProvider Services => IPlatformApplication.Current!.Services;

    /// <summary>The app's clock, as the features under test read it.</summary>
    static TimeProvider Clock => Services.GetRequiredService<TimeProvider>();

    [DevFlowAction("open-notch-tab", Description = "Opens the notch's panel on a tab, pinned open")]
    public static Task OpenNotchTab([Description("The tab's name, e.g. Deck, Media, Timer")] string tab = "Deck")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var notches = Services.GetRequiredService<Notcho.Chips.INotches>();
            var which = notches.AvailableTabs.FirstOrDefault(t => String.Equals(t.Id, tab, StringComparison.OrdinalIgnoreCase));
            if (which != null)
                notches.OpenPinned(which.Id);
        });

    /// <summary>What the sample tasks start with, so <see cref="TasksSampleRemove"/> takes away only them.</summary>
    /// <summary>The sample tasks' ids, so only they are taken away again, whatever they're called.</summary>
    static readonly HashSet<string> TasksSample = [];

    /// <summary>The sample list's view, so only it is taken away again.</summary>
    static string? TasksSampleList;

    [DevFlowAction("tasks-sample", Description = "Adds sample tasks (steps, a note, a star, days, a reminder, a repeat, My Day) and a sample list, to see the Tasks tab")]
    public static Task TasksSampleAdd()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var tasks = Services.GetRequiredService<Notcho.Services.TasksService>();
            var view = tasks.View;
            Notcho.Services.TaskItem Sample(string text, string? view = null)
            {
                var task = tasks.Add(text, view)!;
                TasksSample.Add(task.Id);
                return task;
            }
            var report = Sample("Send the quarterly report tomorrow 3pm", Notcho.Services.TaskViews.MyDay);
            tasks.AddStep(report.Id, "Figures from finance");
            tasks.AddStep(report.Id, "Summary");
            tasks.ToggleStep(report.Id, tasks.Find(report.Id)!.Steps[0].Id);
            tasks.SetNotes(report.Id, "The numbers are in the shared folder.");
            tasks.ToggleImportant(report.Id);
            tasks.SetRemind(report.Id, Clock.GetLocalNow().Date.AddDays(1).AddHours(9));
            var bins = Sample("Bins out", Notcho.Services.TaskViews.MyDay);
            tasks.SetRepeat(bins.Id, Notcho.Services.TaskRepeat.Weekly);
            Sample("Call Sam back 4pm", Notcho.Services.TaskViews.MyDay);
            Sample("Water the plants Friday");
            var done = Sample("Book the dentist", Notcho.Services.TaskViews.MyDay);
            tasks.Toggle(done.Id);
            tasks.AddList("Groceries");
            TasksSampleList = tasks.View;
            Sample("Milk", tasks.View);
            tasks.SetView(view);
            tasks.Open(report.Id);
        });

    [DevFlowAction("tasks-sample-remove", Description = "Takes away the sample tasks and list")]
    public static Task TasksSampleRemove()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var tasks = Services.GetRequiredService<Notcho.Services.TasksService>();
            foreach (var id in TasksSample)
                tasks.Delete(id);
            TasksSample.Clear();
            foreach (var list in tasks.Lists.Where(l => Notcho.Services.TaskViews.Of(l.Id) == TasksSampleList).ToList())
                tasks.DeleteList(list.Id);
            TasksSampleList = null;
        });

    [DevFlowAction("tasks-view", Description = "Shows a view on the Tasks tab: myday, important, planned, all, or list:<id>")]
    public static Task TasksView(string view = "myday")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notcho.Services.TasksService>().SetView(view));

    [DevFlowAction("notch-menu", Description = "Opens the panel on the last tab, pinned open; its search doesn't take the keyboard")]
    public static Task NotchMenu()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned(Notcho.Chips.NotchTabInfo.AllTabsId));

    [DevFlowAction("notch-menu-favourites", Description = "Shows the open panel's list with this many favourites, made up and never saved, to see a long list")]
    public static Task NotchMenuFavourites(int count = 30)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notches>().PreviewFavourites(count));

    [DevFlowAction("panel-holds", Description = "What keeps the panel open: the pin, the pointer, typing, a feature by name")]
    public static Task<string> PanelHolds()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notches>().DescribeHolds());

    [DevFlowAction("panel-pin", Description = "Presses the panel's pin, and says what keeps it open after")]
    public static Task<string> PanelPin()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            Services.GetRequiredService<Notches>().PressPin();
            return Services.GetRequiredService<Notches>().DescribeHolds();
        });

    [DevFlowAction("panel-settings", Description = "Opens the panel on a page of Settings, where it can be there, else the Settings window")]
    public static Task PanelSettings([Description("The page's id")] string page = "Weather")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notches>().ShowPanelSettings(page));

    [DevFlowAction("panel-settings-all", Description = "Goes through every page of Settings that shows in the panel, one after another, and says their order")]
    public static Task<string> PanelSettingsAll([Description("How long each stays, in milliseconds")] int each = 1500)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var registry = Services.GetRequiredService<Notcho.Chips.ChipRegistry>();
            var pages = new[] { "General", "Notch", "Tabs", "Plate", "More", "Licenses" }
                .Concat(registry.SettingsPages().Where(p => p.IsShown && p.ShowsInPanel).Select(p => p.Id))
                .ToList();
            var dispatcher = Services.GetRequiredService<IDispatcher>();
            foreach (var (page, i) in pages.Select((p, i) => (p, i)))
                dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(each * i), () => Services.GetRequiredService<Notches>().ShowPanelSettings(page));
            return String.Join(",", pages);
        });

    [DevFlowAction("panel-tabs-all", Description = "Goes through every tab in the open panel, one after another, and says their order")]
    public static Task<string> PanelTabsAll([Description("How long each stays, in milliseconds")] int each = 1500)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var notches = Services.GetRequiredService<Notcho.Chips.INotches>();
            var tabs = notches.AvailableTabs.Select(t => t.Id).ToList();
            var dispatcher = Services.GetRequiredService<IDispatcher>();
            foreach (var (tab, i) in tabs.Select((t, i) => (t, i)))
                dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(each * i), () => notches.OpenPinned(tab));
            return String.Join(",", tabs);
        });

    [DevFlowAction("panel-list", Description = "Presses the open panel's list button: folds the list away, or slides it out over the tab; keep presses Keep the list here")]
    public static Task PanelList(bool keep = false)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notches>().PressPanelList(keep));

    [DevFlowAction("panel-bar", Description = "Puts the open panel's bar (the search, the pin and Settings) along its bottom or its top, as Settings does, and says whether it was at the bottom")]
    public static Task<bool> PanelBar(bool bottom = true)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.AppSettings>();
            var was = settings.PanelBarAtBottom;
            settings.PanelBarAtBottom = bottom;
            return was;
        });

    [DevFlowAction("open-setup", Description = "Opens the setup window: Welcome, Goals or WhatsNew")]
    public static Task OpenSetup(string mode = "Welcome")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
            Services.GetRequiredService<Services.GuideService>().ShowSetup(Enum.Parse<Services.SetupMode>(mode, ignoreCase: true)));

    [DevFlowAction("open-setup-on", Description = "Opens the setup window on goals' pages, picking them: comma separated (assistant,dictation)")]
    public static Task OpenSetupOn(string goals = "assistant")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
            ((App)Application.Current!).ShowSetupOn(goals.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));

    [DevFlowAction("guide-reset", Description = "Get started back to nothing picked (what's been tried is kept)")]
    public static Task GuideReset()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.GuideService>().PickAgain());

    [DevFlowAction("guide-state", Description = "Get started: the goals picked, and each step this computer has, whether it can be done here and whether it's done")]
    public static Task<string> GuideState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var guide = Services.GetRequiredService<Services.GuideService>();
            var registry = Services.GetRequiredService<Notcho.Chips.ChipRegistry>();
            var lines = new List<string>
            {
                $"goals={(guide.Goals == null ? "(not picked)" : String.Join(",", guide.Goals))} pickable={String.Join(",", guide.PickableGoals)}",
                $"firstSetup={Services.GetRequiredService<Services.AppSettings>().GuideFirstSetup} settled={guide.FirstSetupSettled.IsCompleted}",
                $"running={String.Join(",", registry.Running.Select(c => c.Id))}",
                $"failed={String.Join(" | ", registry.Failures.Select(f => $"{f.ChipId}: {f.Error}"))}"
            };
            lines.AddRange(registry.Running.SelectMany(c => c.GuideSteps).Select(s =>
            {
                string available;
                try
                {
                    available = s.IsAvailable(Services).ToString();
                }
                catch (Exception ex)
                {
                    available = $"threw {ex.GetType().Name}: {ex.Message}";
                }
                var done = guide.Steps.FirstOrDefault(x => x.Step.Id == s.Id)?.Done;
                return $"{s.GoalId}/{s.Id} available={available} done={done?.ToString() ?? "-"}";
            }));
            return String.Join("\n", lines);
        });

    [DevFlowAction("edge-light", Description = "Turns the edge light on or off as presentation mode does, without the rest of presentation mode, and says whether it's showing or stepped aside for the Mac's own")]
    public static Task<string> EdgeLight(bool on = true)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var light = Services.GetRequiredService<Services.EdgeLightService>();
            light.Set(on);
            var system = Services.GetServices<Platform.ISystemEdgeLight>().FirstOrDefault();
            return $"on={light.IsOn} steppedAside={light.SteppedAside} macLight={(system == null ? "none" : $"supported={system.IsSupported} enabled={system.IsEnabled} active={system.IsActive}")}";
        });

    [DevFlowAction("tour-run", Description = "Runs a tour as Settings' Show does, by id (first-run, tray, deck, clipboard), or whats-new for every what's-new step up to the running version")]
    public static Task<string> TourRun([Description("The tour's id")] string id = "first-run")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var tours = Services.GetRequiredService<Notcho.Services.TourService>();
            var tour = id == "whats-new"
                ? tours.WhatsNew("0.0", "99.0")
                : tours.All.FirstOrDefault(t => String.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
            if (tour == null)
                return $"No tour '{id}'. Tours: {String.Join(", ", tours.All.Select(t => t.Id))}";
            if (!tours.IsSupported)
                return "Tours aren't supported here";
            _ = tours.RunAsync(tour);
            return $"Started {tour.RunKey} ({tour.Steps.Count} steps)";
        });

    [DevFlowAction("tidy-history", Description = "Shows Tidy's history on its tab, or its rows again, opening the tab")]
    public static Task TidyHistory(bool show = true)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            Services.GetRequiredService<Notches>().OpenPinned(Notcho.Services.TidyService.TabId);
            Services.GetRequiredService<Notcho.Services.TidyService>().ShowHistory(show);
        });

    [DevFlowAction("calculator-history", Description = "Opens or closes the Calculator's history, as its History button does, and says whether it was open")]
    public static Task<bool> CalculatorHistory(bool show = true)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Notcho.Services.CalculatorSettings>();
            var was = settings.CalculatorShowTape;
            settings.CalculatorShowTape = show;
            return was;
        });

    [DevFlowAction("tour-next", Description = "Moves the running tour to its next step, as its Next button does; the last one ends it")]
    public static Task TourNext()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notcho.Services.TourService>().Next());

    [DevFlowAction("tour-state", Description = "Whether a tour is running, every tour with its steps' targets, and every view named for tours that's on screen now")]
    public static Task<string> TourState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var tours = Services.GetRequiredService<Notcho.Services.TourService>();
            var settings = Services.GetRequiredService<Notcho.Services.AppSettings>();
            var named = Notcho.Services.TourService.Named()
                .Select(v => $"  {Notcho.Chips.Tours.GetName(v)}: {v.GetType().Name} {v.Width:0}x{v.Height:0} in '{v.Window?.Title}'");
            var defined = tours.All.Select(t => $"  {t.RunKey} ({t.Trigger.GetType().Name}): {String.Join(", ", t.Steps.Select(st => st.Target ?? "(centred)"))}");
            return $"running={tours.IsRunning} supported={tours.IsSupported} automatic={settings.ToursAutomatic} version={settings.ToursVersion}\nseen: {String.Join(", ", settings.ToursSeen)}\ntours:\n{String.Join("\n", defined)}\non screen:\n{String.Join("\n", named)}";
        });

    [DevFlowAction("update-preview", Description = "Opens the update window for a made-up 4.0.0, with the notes in release-notes/; missed adds the releases before it, as someone a few versions behind sees")]
    public static Task UpdatePreview([Description("Also show 3.0.1 and 3.0.2, as missed releases")] bool missed = true)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var folder = Path.Combine(Path.GetDirectoryName(SourceFile())!, "..", "..", "release-notes");
            Services.ReleaseNotes Notes(string version, int daysAgo)
            {
                var lines = File.ReadAllLines(Path.Combine(folder, $"{version}.md"));
                var headline = lines[0].StartsWith("# ") ? lines[0][2..] : "";
                var body = String.Join('\n', headline.Length > 0 ? lines.Skip(1) : lines).Trim();
                return new Services.ReleaseNotes(version, headline, body, Clock.GetLocalNow().AddDays(-daysAgo));
            }

            var newest = Notes("4.0.0", 0);
            var release = new Services.AppRelease("4.0.0", $"Notcho 4.0.0: {newest.Headline}", newest.Notes, newest.PublishedAt, false,
                new Uri("https://github.com/ShinySoftware/Notcho/releases"), new Uri("https://github.com/ShinySoftware/Notcho/releases"))
            {
                Missed = missed ? [newest, Notes("3.0.2", 3), Notes("3.0.1", 4)] : [newest]
            };
            ((App)Application.Current!).ShowUpdate(release);
        });

    [DevFlowAction("plate-on", Description = "Turns the Notcho Plate on or off, as Settings ▸ Plate does, and says where it is")]
    public static async Task<string> PlateOn(bool on = true)
    {
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.AppSettings>().PlateOn = on);
        await Task.Delay(1200);
        return await PlateState();
    }

    [DevFlowAction("menubar-look", Description = "Uses one of Settings ▸ Menu Bar's look presets by id (Clear, Glass, Black, Midnight...), or Off to turn the look off, and returns the fill and on/off it had")]
    public static Task<string> MenuBarLook([Description("A preset id, or Off")] string preset)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Notcho.Services.MenuBarSettings>();
            var was = $"{settings.MenuBarLookFill}|{(settings.MenuBarLookOn ? "on" : "off")}";
            var chosen = Notcho.Services.MenuBarLookService.Presets.FirstOrDefault(p => String.Equals(p.Id, preset, StringComparison.OrdinalIgnoreCase));
            if (chosen != null)
                Services.GetRequiredService<Notcho.Services.MenuBarLookService>().Use(chosen);
            else
                settings.MenuBarLookOn = false;
            return was;
        });

    [DevFlowAction("notch-fill", Description = "Sets the closed notch's fill as Settings ▸ Notch does, as kind|#from|#to (LiquidGlass|#FF000000|#FF000000, Black|#FF000000|#FF000000), or empty for the default, and returns what it was")]
    public static Task<string> NotchFill(string fill, [Description("True for the open panel's fill rather than the closed notch's")] bool open = false)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.AppSettings>();
            if (open)
            {
                var wasOpen = settings.OpenNotchFill.Serialize();
                settings.OpenNotchFill = fill.Length == 0 ? Notcho.Services.NotchFill.Frosted : Notcho.Services.NotchFill.Parse(fill);
                return wasOpen;
            }
            var was = settings.ClosedNotchFill.Serialize();
            if (fill.Length == 0)
                settings.ResetClosedNotchFill();
            else
                settings.ClosedNotchFill = Notcho.Services.NotchFill.Parse(fill);
            return was;
        });

    [DevFlowAction("plate-state", Description = "The plate: on or off, its frame, its display, the window mode in effect and the tiles it shows")]
    public static Task<string> PlateState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.NotchoPlate>().Describe());

    [DevFlowAction("plate-set", Description = "Sets the plate's position (AboveDock, Reveal, Floating), window mode (KeepClear, OnTop, Behind), size (Small, Medium, Large) and edge (Bottom, Top, Left, Right); empty leaves one as it is")]
    public static async Task<string> PlateSet(string position = "", string mode = "", string size = "", string edge = "")
    {
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.AppSettings>();
            if (Enum.TryParse<Services.PlatePosition>(position, true, out var p))
                settings.PlatePosition = p;
            if (Enum.TryParse<Services.PlateWindowMode>(mode, true, out var m))
                settings.PlateWindowMode = m;
            if (Enum.TryParse<Services.PlateSize>(size, true, out var z))
                settings.PlateSize = z;
            if (Enum.TryParse<Services.PlateEdge>(edge, true, out var e))
                settings.PlateEdge = e;
        });
        await Task.Delay(800);
        return await PlateState();
    }

    [DevFlowAction("plate-items", Description = "Sets the plate's tiles, in order, by name (comma separated: Music,Weather,Cpu,KeepAwake,Timer,Clock,Launchers...)")]
    public static async Task<string> PlateItems(string items)
    {
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
            Services.GetRequiredService<Services.AppSettings>().PlateItems = items.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        await Task.Delay(800);
        return await PlateState();
    }

    [DevFlowAction("quick-tools", Description = "Puts quick buttons under every tab (bar) and on the closed notch (notch), by action id, each with a parameter after a colon (comma separated: capture.area,draw.tool:tool=pen,timer.toggle), in place of those there, as Settings ▸ Notch does (the closed notch's need Click to open on); returns every button and where it is, lit or not. A place's list left out keeps it")]
    public static async Task<string> QuickTools(string? bar = null, string? notch = null, bool? clickToOpen = null)
    {
        var state = await Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.AppSettings>();
            var quick = Services.GetRequiredService<Services.QuickToolsService>();
            if (clickToOpen is { } click)
                settings.ClickToOpen = click;
            void Put(string? list, string trigger)
            {
                if (list == null)
                    return;
                foreach (var old in quick.All.Where(b => b.Trigger == trigger))
                    quick.Remove(old.Id);
                foreach (var item in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = item.Split(':', 2);
                    var parameter = parts.Length == 2 ? parts[1].Split('=', 2) : null;
                    var parameters = parameter is { Length: 2 } ? new Dictionary<string, string> { [parameter[0]] = parameter[1] } : null;
                    quick.Add(trigger, parts[0], parameters);
                }
            }
            Put(bar, Notcho.Services.Deck.PressTriggers.ButtonBar);
            Put(notch, Notcho.Services.Deck.PressTriggers.ButtonNotch);
            var shown = quick.Bar.Concat(quick.Notch).ToDictionary(b => b.BindingId);
            return String.Join('\n', quick.All.Select(b => $"{b.Id} {b.ActionId} {b.Place}{(shown.TryGetValue(b.Id, out var look) ? look.IsOn ? " on" : " shown" : " hidden")}"));
        });
        await Task.Delay(800);
        return state;
    }

    [DevFlowAction("peek-items", Description = "Sets the closed notch's items, in order, by name (comma separated: Music,Weather,Cpu,NetworkIn,Battery,KeepAwake...), as Settings ▸ Notch does, and returns what they were; empty only returns them")]
    public static async Task<string> PeekItems(string items = "")
    {
        var was = await Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.AppSettings>();
            var before = String.Join(',', settings.PeekItems);
            if (items.Length > 0)
                settings.PeekItems = items.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return before;
        });
        await Task.Delay(800);
        return was;
    }

    [DevFlowAction("plate-open-tile", Description = "Clicks a plate tile by its item name (opens its tab's widget above it, or toggles it)")]
    public static Task<string> PlateOpenTile(string item = "Weather")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var window = Services.GetRequiredService<Services.NotchoPlate>().Window;
            var tile = window?.Page is ContentPage { Content: View root } ? Find(root, $"Plate-{item}") : null;
            if (tile is not Border { Content: var content })
                return $"no tile Plate-{item}";
            // The part of the tile that's clicked: its face, the first pressable border inside.
            var face = content as Border ?? (content as Layout)?.Children.OfType<Border>().FirstOrDefault();
            var tap = face?.GestureRecognizers.OfType<TapGestureRecognizer>().FirstOrDefault();
            if (tap?.Command == null)
                return "tile has no tap";
            tap.Command.Execute(tap.CommandParameter);
            return "clicked";
        });

    [DevFlowAction("dictation-state", Description = "Dictation: on or off, watching for its key or not (Accessibility), the key, the engine and whether its model is ready, where it is now, and the recent dictations")]
    public static Task<string> DictationState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var d = Services.GetRequiredService<Services.VoiceTypingService>();
            var speech = Services.GetRequiredService<Services.SpeechToText>();
            var settings = Services.GetRequiredService<Services.DictationSettings>();
            return $"on {settings.VoiceTypingOn} | watching {d.IsWatching} | trusted {d.IsTrusted} | key {d.KeyLabel ?? "none"} | engine {speech.Engine} (needs model {speech.NeedsModel}) | state {d.State} {d.Message} | recent: {String.Join(" / ", d.Recent.Take(3))}";
        });

    [DevFlowAction("dictation-toggle", Description = "Starts hands-free dictation, or types what was said if it's listening, as the Deck's Dictate key does")]
    public static async Task<string> DictationToggle()
    {
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.VoiceTypingService>().ToggleHandsFreeAsync());
        return await DictationState();
    }

    [DevFlowAction("dictation-cancel", Description = "Calls off listening without typing anything, as Esc does")]
    public static async Task<string> DictationCancel()
    {
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.VoiceTypingService>().Cancel());
        return await DictationState();
    }

    [DevFlowAction("dictation-on", Description = "Turns Dictation on or off as Settings ▸ Dictation's switch does, and says how it stands after a moment")]
    public static async Task<string> DictationOn(bool on = true)
    {
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.DictationSettings>().VoiceTypingOn = on);
        await Task.Delay(1500);
        return await DictationState();
    }

    [DevFlowAction("dictation-key", Description = "Sets Dictation's key by its name (a key held on its own, or a shortcut such as Control+Option+D), as Settings ▸ Dictation's list does")]
    public static async Task<string> DictationKey(string key)
    {
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Chips.KeysRow.Pick(Services.GetRequiredService<Notcho.Services.Deck.IPressBindings>(), Notcho.Services.VoiceTypingService.TalkId, null, null, key));
        await Task.Delay(1500);
        return await DictationState();
    }

    [DevFlowAction("dictation-insert", Description = "Puts text where the cursor is in the app in front, as Dictation does when it's done (Paste or Type)")]
    public static async Task<string> DictationInsert(string text, string method = "Paste")
    {
        var inserter = Services.GetServices<Platform.ITextInserter>().FirstOrDefault();
        if (inserter == null)
            return "no text inserter on this head";
        var how = Enum.Parse<Platform.InsertMethod>(method, true);
        var result = await inserter.InsertAsync(text, how, restoreClipboard: true);
        return $"trusted {inserter.IsTrusted} | {result}";
    }

    [DevFlowAction("dictation-overlay", Description = "Shows Dictation's overlay as it looks in a mode (Listening, Working, Done, Problem) with some words, without the microphone; Hide takes it away")]
    public static Task<string> DictationOverlay(string mode = "Listening", string text = "This is what you said, written out as you say it")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var overlay = Services.GetRequiredService<Platform.IDictationOverlay>();
            if (Enum.TryParse<Platform.DictationOverlayMode>(mode, true, out var shown))
            {
                overlay.Show(shown, text, false);
                overlay.Level(0.4);
                return $"showing {shown}";
            }
            overlay.Hide();
            return "hidden";
        });

    [DevFlowAction("dictation-transcribe-file",Description = "Transcribes a WAV file with the speech engine in use and tidies it as Dictation would, without typing it")]
    public static async Task<string> DictationTranscribeFile(string path)
    {
        var speech = Services.GetRequiredService<Services.SpeechToText>();
        var settings = Services.GetRequiredService<Services.DictationSettings>();
        var started = Clock.GetTimestamp();
        var text = await speech.TranscribeFileAsync(path, CancellationToken.None);
        var tidy = Notcho.Services.VoiceTypingText.Tidy(text, settings.VoiceTypingFillers, Notcho.Services.VoiceTypingText.ParseReplacements(settings.VoiceTypingReplacements), false);
        return $"{speech.Engine} in {Clock.GetElapsedTime(started).TotalMilliseconds:0} ms: {tidy}";
    }

    static View? Find(View view, string id)
    {
        if (view.AutomationId == id)
            return view;
        var children = view switch
        {
            Layout layout => layout.Children.OfType<View>(),
            ContentView { Content: { } inner } => [inner],
            Border { Content: { } inner } => [inner],
            ScrollView { Content: { } inner } => [inner],
            _ => []
        };
        return children.Select(c => Find(c, id)).FirstOrDefault(found => found != null);
    }

    static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    [DevFlowAction("display-state", Description = "Each monitor the Display tab shows: how its brightness and contrast are reached and read, and the resolutions it offers")]
    public static Task<string> DisplayState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => String.Join(" | ", Services.GetRequiredService<Services.DisplayService>().Monitors.Select(DescribeMonitor)));

    [DevFlowAction("virtual-display-add", Description = "Adds a virtual display at a size the Display tab offers (in points), HiDPI or not, as its chips do")]
    public static async Task<string> VirtualDisplayAdd(int width = 1920, int height = 1080, bool hiDpi = false)
    {
        var service = Services.GetRequiredService<Services.VirtualDisplayService>();
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => service.AddAsync(width, height, hiDpi));
        return await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => DescribeVirtual(service));
    }

    [DevFlowAction("virtual-display-remove", Description = "Removes a virtual display by its serial, as its card's Remove does")]
    public static async Task<string> VirtualDisplayRemove(int serial)
    {
        var service = Services.GetRequiredService<Services.VirtualDisplayService>();
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => service.RemoveAsync((uint)serial));
        return await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => DescribeVirtual(service));
    }

    [DevFlowAction("virtual-display-resize", Description = "Changes a virtual display's size by its serial, as its card's size chips do (it's made again at the new size)")]
    public static async Task<string> VirtualDisplayResize(int serial, int width, int height, bool hiDpi = false)
    {
        var service = Services.GetRequiredService<Services.VirtualDisplayService>();
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => service.ResizeAsync((uint)serial, width, height, hiDpi));
        return await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => DescribeVirtual(service));
    }

    [DevFlowAction("virtual-display-window", Description = "Shows or hides a virtual display's window by its serial")]
    public static async Task<string> VirtualDisplayWindow(int serial, bool show = true)
    {
        var service = Services.GetRequiredService<Services.VirtualDisplayService>();
        if (show)
            await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => service.ShowWindow((uint)serial));
        else
            await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => service.HideWindowAsync((uint)serial));
        return await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => DescribeVirtual(service));
    }

    [DevFlowAction("virtual-display-state", Description = "The virtual displays there now: serial, size, window and its problem, and the last problem")]
    public static Task<string> VirtualDisplayState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => DescribeVirtual(Services.GetRequiredService<Services.VirtualDisplayService>()));

    static string DescribeVirtual(Services.VirtualDisplayService service)
    {
        var displays = service.Displays.Select(d => $"#{d.Serial} {Notcho.Services.VirtualDisplayPlan.Describe(d)} window={service.HasWindow(d.Serial)} problem={service.WindowProblem(d.Serial)}");
        return $"supported={service.IsSupported} setup={service.Setup?.Reason} bringBack={service.BringBack} problem={service.Problem} | {String.Join(" | ", displays)}";
    }

    static string DescribeMonitor(Services.MonitorState m)
    {
        static string Mode(Platform.DisplayMode x)
        {
            var flags = (x.IsHiDpi ? " hidpi" : "") + (x.IsCurrent ? " current" : "") + (x.IsNative ? " native" : "") + (x.IsDefault ? " default" : "");
            return $"{x.Width}x{x.Height} ({x.PixelWidth}x{x.PixelHeight}) {x.RefreshRate}Hz{flags}";
        }

        var brightness = m.Brightness?.ToString("0.00") ?? m.Info.BrightnessNote;
        var contrast = m.Contrast?.ToString("0.00") ?? m.Info.ContrastNote;
        return $"{m.Name} [{m.Info.Id}] builtIn={m.Info.IsBuiltIn} brightness={m.Info.Brightness}:{brightness} contrast={contrast} " +
            $"modes={m.Info.Modes.Count} shown=[{String.Join(", ", m.Modes.Select(Mode))}]";
    }

    [DevFlowAction("fold-notch", Description = "Folds the notch's panel away")]
    public static Task FoldNotch()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notches>().FoldAway());

    [DevFlowAction("deck-remote", Description = "Turns the deck's Remote on or off, and returns the pairing code and address")]
    public static async Task<string> DeckRemote([Description("True to turn Remote on, false to turn it off")] bool on = true)
    {
        var remote = Services.GetRequiredService<Services.Deck.DeckRemote>();
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => on ? remote.TurnOnAsync() : remote.TurnOffAsync());
        return $"{remote.Status} {remote.Url} code {remote.PairingCode}";
    }

    [DevFlowAction("kvm-input", Description = "Drives this computer's pointer and keyboard through IRemoteInput, as a computer driving it or a phone would: steps split by ';' (moveto X Y, move DX DY, click, rclick, button N down|up, key CODE [mods,...], press CODE down|up, text WORDS, scroll DX DY [lines], wait MS, trust); returns what the head says it can do")]
    public static async Task<string> KvmInput([Description("e.g. \"moveto 900 500; click; text hello; key KeyA ctrl\"")] string steps)
    {
        var input = Services.GetServices<Platform.IRemoteInput>().FirstOrDefault();
        if (input == null)
            return "no IRemoteInput";
        foreach (var step in steps.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var w = step.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double N(int i) => Double.Parse(w[i], System.Globalization.CultureInfo.InvariantCulture);
            switch (w[0])
            {
                case "moveto": input.MoveTo(N(1), N(2)); break;
                case "move": input.Move(N(1), N(2)); break;
                case "click": input.Button(0, true, 1); input.Button(0, false, 1); break;
                case "rclick": input.Button(1, true, 1); input.Button(1, false, 1); break;
                case "button": input.Button((int)N(1), w[2] == "down", 1); break;
                case "key" when Deck.InputKeys.Find(w[1]) is { } key: input.Key(key, w.Length > 2 ? w[2].Split(',') : []); break;
                case "press" when Deck.InputKeys.Find(w[1]) is { } key: input.Press(key, w[2] == "down"); break;
                case "text": input.Text(step[5..]); break;
                case "scroll": input.Scroll(N(1), N(2), w.Length > 3); break;
                case "wait": await Task.Delay((int)N(1)); break;
                case "trust": input.RequestTrust(); break;
            }
        }
        return $"available={input.IsAvailable} trusted={input.IsTrusted}";
    }

    /// <summary>What <see cref="KvmCapture"/> saw, for <see cref="KvmCaptureState"/>.</summary>
    static readonly List<string> KvmSeen = [];

    [DevFlowAction("kvm-capture", Description = "Tries this head's IInputCapture without another computer: watches a whole edge of every display as if a computer were beyond it, starts capturing on the first push and keeps it for the seconds given, recording what's captured (kvm-capture-state reads it)")]
    public static string KvmCapture([Description("Left, Right, Top or Bottom")] string edge = "Right", [Description("How long to keep what's captured")] int seconds = 5)
    {
        var capture = Services.GetServices<Platform.IInputCapture>().FirstOrDefault(c => c.IsSupported);
        if (capture == null)
            return "no IInputCapture";
        var side = Enum.Parse<Platform.KvmEdge>(edge, ignoreCase: true);
        var displays = Services.GetServices<Platform.IWindowSnapper>().Select(s => s.Displays()).FirstOrDefault()
            ?? Services.GetServices<Platform.IDisplayLayout>().Select(l => l.Displays()).FirstOrDefault() ?? [];
        var home = new Platform.KvmScreens(displays.Select(d => d.Frame).ToList());
        var beyond = new Platform.KvmScreens([new Rect(-100000, -100000, 200000, 200000)]);
        var barriers = Platform.KvmLayout.Barriers(home, [(new Platform.KvmPlacement("devflow", side, -100000), beyond)]);
        lock (KvmSeen)
            KvmSeen.Clear();
        void Note(string what)
        {
            lock (KvmSeen)
                KvmSeen.Add(what);
        }
        void Moved(Platform.PointerMove move)
        {
            Note($"pushed {move.At.X:0},{move.At.Y:0} by {move.Dx:0.#},{move.Dy:0.#}");
            if (!capture.IsCapturing && capture.Start(TimeSpan.FromSeconds(seconds)))
                Note("started");
        }
        void Took(Platform.CapturedInput taken) => Note($"{taken.Kind} {taken.X:0.#},{taken.Y:0.#} b{taken.Button} {(taken.Down ? "down" : "up")} {taken.Key?.Code}");
        void Over(object? sender, EventArgs e)
        {
            Note("ended");
            capture.PointerMoved -= Moved;
            capture.Captured -= Took;
            capture.Ended -= Over;
            capture.WatchPointer(false);
            capture.WatchEdges([]);
        }
        capture.PointerMoved += Moved;
        capture.Captured += Took;
        capture.Ended += Over;
        capture.WatchEdges(barriers);
        capture.WatchPointer(true);
        return $"watching {barriers.Count} edges: " + String.Join(" ", barriers.Select(b => $"{b.Edge} {b.From.X:0},{b.From.Y:0}-{b.To.X:0},{b.To.Y:0}"));
    }

    [DevFlowAction("kvm-capture-state", Description = "What kvm-capture has seen so far")]
    public static string KvmCaptureState()
    {
        lock (KvmSeen)
            return String.Join(" | ", KvmSeen);
    }

    [DevFlowAction("assistant-screen-look", Description = "Looks at the screen as the Assistant's screen_look does, writes the picture to a path, and lists the window and its controls")]
    public static async Task<string> AssistantScreenLook(string path)
    {
        var feed = Services.GetServices<Notcho.Platform.IScreenFeed>().FirstOrDefault();
        if (feed == null)
            return "no screen feed on this head";
        var frame = await feed.LookAsync([], CancellationToken.None);
        await File.WriteAllBytesAsync(path, frame.Jpeg);
        var window = frame.Window is { } w ? $"{w.App} ({w.ProcessId}) '{w.Title}' {w.Frame}" : "no window";
        var reader = Services.GetServices<Notcho.Platform.IScreenElements>().FirstOrDefault();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var front = frame.Window is { } shown ? (shown.App, shown.ProcessId) : reader == null ? null : await Task.Run(reader.FrontApp);
        var controls = front != null && reader != null
            ? await Task.Run(() => reader.Read(front.Value.ProcessId, 60))
            : [];
        return $"{frame.Width}x{frame.Height} of {frame.Display.Id} {frame.Display.Frame} at {frame.Display.Scale} | {window} | front {front} | controls in {clock.ElapsedMilliseconds} ms | pointer {frame.Pointer} | "
            + String.Join(" | ", controls.Select(c => $"{c.Id} {c.Role} '{c.Label}' = '{c.Value}' {c.Frame}{(c.Enabled ? "" : " (off)")}"));
    }

    [DevFlowAction("assistant-screen-act", Description = "Acts on the controls the last assistant-screen-look read, as screen_act's steps do but without the gate or the model: one step a line (press e4, type e2 \"hi\", pick e5 \"Large\", scroll down 2, increase e9). Uses apps' controls through Accessibility only, never the mouse or the keyboard")]
    public static async Task<string> AssistantScreenAct([Description("The steps, one a line")] string steps)
    {
        var reader = Services.GetServices<Notcho.Platform.IScreenElements>().FirstOrDefault();
        if (reader is not { CanAct: true })
            return "this head can't act";
        var (parsed, problem) = Notcho.Screen.ScreenSteps.Parse(steps.Split('\n'));
        if (problem != null)
            return problem;
        var said = new List<string>();
        foreach (var step in parsed)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (step.Action is { } action)
                said.Add($"{step.Line}: {await Task.Run(() => reader.Act(step.Element, action)) ?? "done"} ({clock.ElapsedMilliseconds} ms)");
            else
                await Task.Delay(step.Wait);
        }
        return String.Join(" | ", said);
    }

    [DevFlowAction("assistant-screen-drive", Description = "Reads a Drive batch as screen_act does with the mouse and keyboard on (click 812,340 \"Send\", drag, hover, key cmd+b, write \"hi\") against the last assistant-screen-look, and dry-runs it: each place is shown with a ring and each key as Draw shows keys, with the app under each place and the control that has the keyboard. Never posts a click or a key")]
    public static async Task<string> AssistantScreenDrive([Description("The steps, one a line")] string steps, [Description("A picture from assistant-screen-look's display to map places by")] string path = "")
    {
        var feed = Services.GetServices<Notcho.Platform.IScreenFeed>().FirstOrDefault();
        var reader = Services.GetServices<Notcho.Platform.IScreenElements>().FirstOrDefault();
        var drawing = Services.GetServices<Notcho.Platform.IScreenDrawing>().FirstOrDefault();
        if (feed == null)
            return "no screen feed on this head";
        var (parsed, problem) = Notcho.Screen.ScreenSteps.Parse(steps.Split('\n'), new Notcho.Screen.ScreenStepRules(true, OperatingSystem.IsMacOS()));
        if (problem != null)
            return problem;
        var frame = await feed.LookAsync([], CancellationToken.None);
        if (path.Length > 0)
            await File.WriteAllBytesAsync(path, frame.Jpeg);
        var said = new List<string>();
        foreach (var step in parsed)
        {
            var line = step.Line;
            if (step.At is { } pixel)
            {
                var at = Notcho.Platform.ScreenMap.ToDesktop(frame, pixel.X, pixel.Y);
                drawing?.PointAt(Notcho.Platform.DrawTool.Laser, new Notcho.Platform.DrawStyle(Colors.Purple, 12), at);
                line += $" -> {at.X:0},{at.Y:0} over {reader?.AppAt(at)?.App ?? "?"}";
            }
            if (step.Combo is { } combo)
            {
                drawing?.ShowKeys(combo.Format(OperatingSystem.IsMacOS()));
                var focus = reader == null ? null : await Task.Run(reader.Focused);
                line += $" -> {combo.Format(OperatingSystem.IsMacOS())} into {focus?.App ?? "?"} {focus?.Role} '{focus?.Label}'{(focus?.Secure == true ? " (password: refused)" : "")}";
            }
            said.Add(line);
            await Task.Delay(700);
        }
        drawing?.PointAt(null, Notcho.Platform.DrawStyle.Default, default);
        return $"dry run, nothing posted | {frame.Width}x{frame.Height} of {frame.Display.Id} | " + String.Join(" | ", said);
    }

    [DevFlowAction("assistant-screen-bench", Description = "Times a request for the Assistant's Screen through the service answering now, with its screen tools (and Claude's computer actions where that service takes them) and dry run forced on, so nothing is clicked or typed: the time, each round with the model and the tools it called. Calls the real service, so it costs what a message costs")]
    public static async Task<string> AssistantScreenBench([Description("What to ask, such as: make the second column bold")] string request, [Description("How many times")] int runs = 1)
    {
        var settings = Services.GetRequiredService<Services.AssistantSettings>();
        var tools = Services.GetServices<Chips.IAiToolSource>().FirstOrDefault(t => t.Id == "screen");
        if (tools == null)
            return "no screen tools on this head";
        var dryRun = settings.AssistantScreenDryRun;
        settings.AssistantScreenDryRun = true;
        try
        {
            var provider = Services.GetRequiredService<Shiny.AiConversation.IChatClientProvider>();
            var given = tools.GetTools(write: true).ToList();
            var said = new List<string> { $"{settings.CurrentProvider()?.Name} {settings.CurrentProvider()?.Model} | tools {String.Join(", ", given.Select(t => t.Name))}" };
            for (var run = 0; run < Math.Clamp(runs, 1, 5); run++)
            {
                var calls = new List<string>();
                using var client = new Microsoft.Extensions.AI.FunctionInvokingChatClient(await provider.GetChatClient())
                {
                    FunctionInvoker = async (context, ct) =>
                    {
                        calls.Add(context.Function.Name + (context.Arguments.TryGetValue(Notcho.Screen.ComputerUseSteps.ActionArgument, out var action) ? $":{action}" : ""));
                        return await context.Function.InvokeAsync(context.Arguments, ct);
                    }
                };
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var options = new Microsoft.Extensions.AI.ChatOptions { Tools = [.. given], Instructions = tools.Instructions };
                var reply = await client.GetResponseAsync([new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.User, request)], options);
                said.Add($"run {run + 1}: {clock.Elapsed.TotalSeconds:0.0} s, {reply.Messages.Count} messages, {calls.Count} calls ({String.Join(", ", calls)}), {reply.Usage?.InputTokenCount} in / {reply.Usage?.OutputTokenCount} out");
            }
            return String.Join(" | ", said);
        }
        finally
        {
            settings.AssistantScreenDryRun = dryRun;
        }
    }

    [DevFlowAction("lights-samples", Description = "Adds made-up lights in three rooms (with a scene each) to the Lights chip for this session, never saved, to see the phone's Lights page and the light keys without real lights; returns the lights and their states")]
    public static async Task<string> LightsSamples()
    {
        var lights = Services.GetRequiredService<Services.LightsService>();
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(lights.ShowSamplesAsync);
        return String.Join(" | ", lights.Lights.Select(l => $"{l.Key} {l.Name} ({l.Room}) on={lights.StateOf(l)?.On} {lights.StateOf(l)?.Color?.ToHex() ?? lights.StateOf(l)?.ColorTemperatureKelvin?.ToString()}"))
            + $" | scenes: {String.Join(", ", lights.Scenes.Select(s => s.Name))}";
    }

    [DevFlowAction("web-unpair", Description = "Removes a paired phone or browser by its device id, as Settings ▸ Paired Devices' Remove does, and lists the ones left")]
    public static Task<string> WebUnpair([Description("The device id to remove")] string deviceId)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var pairing = Services.GetRequiredService<Chips.IWebPairing>();
            pairing.Remove(deviceId);
            return String.Join(", ", pairing.Phones.Select(p => $"{p.Name} ({p.Id})"));
        });

    [DevFlowAction("open-deck-settings", Description = "Opens Settings on the Deck category, with a key slot picked")]
    public static Task OpenDeckSettings([Description("The root folder's slot to pick, or -1 for none")] int slot = 0)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            Notcho.Pages.DeckPage.StartOnDeck(slot < 0 ? null : slot);
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenSettings(Notcho.Pages.DeckPage.PageId);
        });

    [DevFlowAction("widget-sizes", Description = "Each desktop widget window's MAUI size, native frame and card size")]
    public static Task<string> WidgetSizes()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => String.Join(" | ", Application.Current!.Windows
            .Where(w => w.Title?.StartsWith("Notcho ", StringComparison.Ordinal) == true)
            .Select(w =>
            {
                var card = (w.Page as ContentPage)?.Content is Layout { Children: [View first, ..] } ? first : null;
#if MACOS
                var native = w.Handler?.PlatformView as AppKit.NSWindow;
                return $"{w.Title}: maui {w.Width}x{w.Height} frame {native?.Frame.Height} layout {native?.ContentLayoutRect.Height} card y={card?.Y} h={card?.Height}";
#else
                return $"{w.Title}: maui {w.Width}x{w.Height} card y={card?.Y} h={card?.Height}";
#endif
            })));

    [DevFlowAction("convert-files", Description = "Adds files to the Converter tab, as a drop on the notch would, and opens it")]
    public static Task<string> ConvertFiles([Description("Full paths of the files to add")] string[] paths)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var converter = Services.GetRequiredService<Services.ConverterService>();
            converter.Add(paths);
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Converter");
            return String.Join(" | ", converter.Items.Select(i => $"{i.Name}: {i.State} {i.Format} -> {String.Join(",", i.Targets.Select(t => t.Name))}"));
        });

    [DevFlowAction("episode-files", Description = "Adds recordings to the Episode queue, as a drop on the notch would, and opens the tab")]
    public static Task<string> EpisodeFiles([Description("Full paths of the recordings to add")] string[] paths)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var added = Services.GetRequiredService<Services.EpisodeService>().AddFiles(paths);
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Episode");
            return $"added {added}";
        });

    [DevFlowAction("episode-links", Description = "Adds links to the Episode queue, as the Links popup's Add does, and opens the tab")]
    public static Task<string> EpisodeLinks([Description("Links, a line each")] string text)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var added = Services.GetRequiredService<Services.EpisodeService>().AddLinks(text);
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Episode");
            return $"added {added}";
        });

    [DevFlowAction("episode-show", Description = "Shows an episode in full on the Episode tab by its id, as its row's chevron does; empty goes back to the list")]
    public static Task<string> EpisodeShow(string id = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            Services.GetRequiredService<Services.EpisodeService>().Show(String.IsNullOrEmpty(id) ? null : id);
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Episode");
            return id;
        });

    [DevFlowAction("code-view", Description = "Shows the Code tab on a view (Inbox, Issues, PullRequests, Builds), and the inbox on a filter (All, Unread, ReviewRequested...), as their chips do, and opens the tab")]
    public static Task<string> CodeView(string view = "Inbox", string filter = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var code = Services.GetRequiredService<Notcho.Services.CodeService>();
            var picked = Enum.TryParse<Notcho.Services.CodeView>(view, true, out var v) ? v : Notcho.Services.CodeView.Inbox;
            code.SetView(picked);
            if (Enum.TryParse<Notcho.Services.InboxFilter>(filter, true, out var f))
                code.SetInboxFilter(f);
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Code");
            return $"{picked} {code.InboxFilter}";
        });

    [DevFlowAction("calendar-view", Description = "Shows the Calendar tab as List, Day or ThreeDays, as its switch does, on a day (yyyy-MM-dd, or a number of days from today; empty is today), with the month open or not (month=true), and opens the tab; returns the view, the day and its events (time, title, Join)")]
    public static async Task<string> CalendarView(string view = "Day", string day = "", bool month = false)
    {
        var dispatcher = Services.GetRequiredService<IDispatcher>();
        var calendar = Services.GetRequiredService<Notcho.Services.CalendarService>();
        var today = DateTime.Today;
        var picked = Int32.TryParse(day, out var offset) ? today.AddDays(offset) : DateTime.TryParse(day, out var date) ? date.Date : today;
        var shown = Enum.TryParse<Notcho.Services.CalendarTabView>(view, true, out var v) ? v : Notcho.Services.CalendarTabView.Day;
        await dispatcher.DispatchAsync(() =>
        {
            Services.GetRequiredService<Notcho.Services.CalendarSettings>().CalendarView = shown;
            // Opening the tab goes back to today's week, so the day is picked after.
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Calendar");
        });
        await dispatcher.DispatchAsync(() => calendar.SelectAsync(picked));
        if (month)
            await dispatcher.DispatchAsync(() => calendar.ShowMonth(true));
        var events = calendar.EventsBetween(picked, picked.AddDays(Notcho.Services.AgendaPlan.Days(shown)));
        return $"{shown} {picked:yyyy-MM-dd} month={calendar.MonthShown}\n" + String.Join("\n", events.Select(e =>
            $"{(e.AllDay ? "all day" : $"{e.Start:ddd HH:mm}-{e.End:HH:mm}")} {e.Title}{(e.Join != null ? $" [Join {e.Join.ServiceName}]" : "")}"));
    }

    [DevFlowAction("calendar-samples", Description = "Adds made-up events to the Calendar tab's agenda for this session, never saved to the calendar: a day of meetings (some at the same time, some with Zoom, Teams or Meet links), an all-day event and one running past midnight, on a day (yyyy-MM-dd or days from today; empty is today); 'clear' takes them away")]
    public static Task<string> CalendarSamples(string day = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(async () =>
        {
            var calendar = Services.GetRequiredService<Notcho.Services.CalendarService>();
            if (day == "clear")
            {
                await calendar.UseSamplesAsync([]);
                return "cleared";
            }
            var on = Int32.TryParse(day, out var offset) ? DateTime.Today.AddDays(offset) : DateTime.TryParse(day, out var date) ? date.Date : DateTime.Today;
            var zoom = Notcho.Services.MeetingLinks.Find("https://us02web.zoom.us/j/81234567890?pwd=abc");
            var teams = Notcho.Services.MeetingLinks.Find("https://teams.microsoft.com/l/meetup-join/19%3ameeting_abc%40thread.v2/0");
            var meet = Notcho.Services.MeetingLinks.Find("https://meet.google.com/abc-defg-hij");
            Notcho.Services.CalendarItem At(string title, double from, double to, string colour, string? where = null, Notcho.Services.MeetingLink? link = null, string? who = null)
                => new(title, on.AddHours(from), on.AddHours(to), false, Color.FromArgb(colour), where, link, who);
            Notcho.Services.CalendarItem[] items =
            [
                new("Company holiday party", on, on.AddDays(1), true, Color.FromArgb("#FF9F0A"), null),
                At("Stand-up", 9, 9.25, "#0A84FF", "Microsoft Teams", teams),
                At("Design review: agenda view", 10, 11, "#BF5AF2", "Room 4.12", who: "Ada Lovelace"),
                At("1:1 with Grace", 10.5, 11, "#30D158", "Zoom", zoom),
                At("Customer call", 10.5, 11.5, "#FF453A", "Google Meet", meet),
                At("Lunch", 12, 13, "#64D2FF", "Café"),
                At("Sprint planning", 14, 15.5, "#0A84FF", "Microsoft Teams", teams, "Alan Turing"),
                At("Focus time", 16, 17, "#5E5CE6"),
                At("Release night", 23, 26, "#FF375F", "Ops room")
            ];
            await calendar.UseSamplesAsync(items);
            return $"{items.Length} on {on:yyyy-MM-dd}";
        });

    [DevFlowAction("episode-state", Description = "Each episode: id, name, state, progress, error, length, lines, titles, chapters and who wrote them")]
    public static Task<string> EpisodeState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var episodes = Services.GetRequiredService<Services.EpisodeService>();
            return $"whisper={episodes.CanTranscribe} ({episodes.WhisperModel}) extract={episodes.CanExtract} writer={episodes.Writer?.ServiceName} | " +
                   String.Join(" | ", episodes.Items.Select(i => $"{i.Id} {i.Name}: {i.State} {i.Progress:0.00} err={i.Error} len={i.Duration:0} lang={i.Language} lines={i.Lines.Count} titles={i.Titles.Count} chapters={i.Chapters.Count} by={i.WrittenBy} problem={i.WriteProblem}"));
        });

    [DevFlowAction("assistant-attach", Description = "Attaches files to the Assistant's next message, as a drop on the notch would (opening a conversation if none is), opens its tab, and lists what waits; empty only lists it")]
    public static async Task<string> AssistantAttach([Description("Full paths of the files to attach")] string[] paths)
    {
        var assistant = Services.GetRequiredService<Services.AssistantService>();
        var attachments = Services.GetRequiredService<Services.AssistantAttachments>();
        if (paths.Length > 0)
        {
            await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => assistant.EnsureOpenAsync());
            await attachments.AddAsync(paths);
            await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Assistant"));
        }
        var problem = attachments.LastProblem is { } last ? $" problem={last.Name}: {last.Problem}" : "";
        return String.Join(" | ", attachments.Waiting.Select(a => $"{a.Name} {a.MediaType} {a.Data.Length}b")) + problem;
    }

    [DevFlowAction("converter-state", Description = "Each file on the Converter tab: its state, format, targets and output")]
    public static Task<string> ConverterState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => String.Join(" | ", Services.GetRequiredService<Services.ConverterService>().Items
            .Select(i => $"{i.Name}: {i.State} {i.Format} [{i.Details}] -> {String.Join(",", i.Targets.Select(t => t.Name))} target={i.Target?.Name} out={i.OutputPath} err={i.Error}")));

    [DevFlowAction("password-exclude", Description = "Sets the characters the Passwords tab leaves out, as the popup would, and returns the password and what's excluded")]
    public static Task<string> PasswordExclude([Description("Characters to leave out; empty to stop excluding")] string characters = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var passwords = Services.GetRequiredService<Services.PasswordService>();
            passwords.SetExcluded(characters);
            var exhausted = String.Join(",", passwords.Rules.Where(r => passwords.IsExhausted(r.Class)).Select(r => r.Class));
            return $"excluded={passwords.Excluded} password={passwords.Password} length={passwords.Length} exhausted={exhausted}";
        });

    [DevFlowAction("translate-text", Description = "Sets the Translation tab's text, as the popup would, translates it at once and opens the tab")]
    public static Task TranslateText([Description("The text to translate")] string text)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            Services.GetRequiredService<Services.TranslationService>().SetText(text, now: true);
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Translation");
        });

    [DevFlowAction("post-text", Description = "Sets the Post tab's post, as typing would, and opens the tab on a network")]
    public static Task PostText([Description("The post, with @Alias mentions")] string text, [Description("X, Bluesky, LinkedIn, Facebook or Discord")] string platform = "X")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var post = Services.GetRequiredService<Services.PostService>();
            post.SetText(text);
            if (Enum.TryParse<Services.PostPlatform>(platform, true, out var which))
                post.Choose(which);
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Post");
        });

    [DevFlowAction("post-state", Description = "The Post tab's people, and the post as each network gets it with its length")]
    public static Task<string> PostState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var post = Services.GetRequiredService<Services.PostService>();
            var people = String.Join(", ", post.People.Select(p => $"@{p.Alias}={p.Name}"));
            var renders = Enum.GetValues<Services.PostPlatform>().Select(p =>
            {
                var text = PostRules.Render(post.Text, post.People, p);
                return $"{p} ({PostRules.Count(text, p)}/{PostRules.Limit(p)}): {text}";
            });
            return $"people=[{people}] showing={post.Platform} picking={post.Picking} | " + String.Join(" | ", renders);
        });

    [DevFlowAction("open-post-settings", Description = "Opens Settings on the Post category")]
    public static Task OpenPostSettings()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenSettings("Post");
        });

    [DevFlowAction("open-settings", Description = "Opens Settings on a page by its id (General, Notch, Deck, Post...)")]
    public static Task OpenSettings([Description("The page's id, e.g. About")] string category = "General")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notcho.Chips.INotches>().OpenSettings(category));

    [DevFlowAction("settings-toast", Description = "Shows a toast at the foot of the settings in the panel (Info, Success or Error), as a page's result does; false when none are open")]
    public static Task<bool> SettingsToast(string text = "Paired with Example", string kind = "Success")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
            Notcho.Views.PanelSettings.Toast(text, Enum.TryParse<Notcho.Chips.SettingsToastKind>(kind, true, out var parsed) ? parsed : Notcho.Chips.SettingsToastKind.Info));

    [DevFlowAction("drop-state", Description = "Notcho Drop: receiving or not and as what, the offer waiting, the picker and the Notchos it sees, and each transfer")]
    public static Task<string> DropState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var drop = Services.GetRequiredService<Services.DropService>();
            var peers = String.Join(", ", drop.Peers.Select(p => $"{p.Name} ({p.Os}, {String.Join("/", p.Addresses)}:{p.Port}{(p.Compatible ? "" : ", incompatible")})"));
            var transfers = String.Join(" | ", drop.Transfers.Select(t => $"{t.Direction} {t.PeerName} {t.State} {t.BytesDone}/{t.TotalBytes} {t.Reason}"));
            var pending = drop.Pending is { } o ? $"{o.SenderName}: {String.Join(", ", o.Files.Select(f => f.Name))}" : "none";
            return $"receiving={drop.IsReceiving} as={drop.AdvertisedName} error={drop.Error} | pending={pending} | picking={drop.Picking?.Count} peers=[{peers}] | transfers=[{transfers}] | trusted={drop.Trusted.Count}";
        });

    [DevFlowAction("drop-answer", Description = "Answers the Notcho Drop offer waiting, as its Accept / Always accept / Decline do")]
    public static Task DropAnswer(bool accept = true, bool trust = false)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.DropService>().Answer(accept, trust));

    [DevFlowAction("drop-pick", Description = "Opens the tray's Send to… picker for files (comma separated paths), as the chip does")]
    public static Task DropPick(string paths)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            Services.GetRequiredService<Services.DropService>().Pick(paths.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned("Tray");
        });

    [DevFlowAction("panel-height", Description = "Sets the open panel's height on every display, as dragging its handle does, and opens the panel on a tab at it; 'set:id|h;id|h' puts back the list returned; returns the list as it was (id|height;...)")]
    public static Task<string> PanelHeight(string height = "", string tab = "Tray")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.AppSettings>();
            var was = settings.PanelHeights.ToList();
            if (height.StartsWith("set:", StringComparison.Ordinal))
                settings.PanelHeights = height[4..].Split(';', StringSplitOptions.RemoveEmptyEntries);
            else if (Double.TryParse(height, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h))
            {
                foreach (var key in was.Select(p => p.Split('|')[0]).Append("").Distinct().ToList())
                    settings.SetPanelHeight(key, h);
            }
            var notches = Services.GetRequiredService<Notcho.Chips.INotches>();
            notches.FoldAway();
            notches.OpenPinned(tab);
            return String.Join(";", was);
        });

    [DevFlowAction("tray-state", Description = "The tray: its files, whether it's selecting, and the files picked")]
    public static Task<string> TrayState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var tray = Services.GetRequiredService<Services.FileTrayService>();
            var selection = Services.GetRequiredService<Services.TraySelection>();
            return $"files={String.Join("|", tray.Files)} selecting={selection.IsSelecting} picked={String.Join("|", selection.Of(tray.Files))}";
        });

    [DevFlowAction("tray-files", Description = "Puts these files (| separated paths; folder/* for what's in a folder) in the tray in place of what's there, as dropping them would; empty empties it")]
    public static Task<string> TrayFiles(string paths = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var tray = Services.GetRequiredService<Services.FileTrayService>();
            tray.Clear();
            tray.Add(paths.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .SelectMany<string, string>(p => p.EndsWith("/*", StringComparison.Ordinal) ? Directory.EnumerateFileSystemEntries(p[..^2]).Order() : [p]));
            return $"{tray.Files.Count} files";
        });

    [DevFlowAction("tray-select", Description = "Starts selecting in the tray and picks the files with these names (| separated), as clicking them does; 'stop' stops selecting")]
    public static Task<string> TraySelect(string names = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var tray = Services.GetRequiredService<Services.FileTrayService>();
            var selection = Services.GetRequiredService<Services.TraySelection>();
            if (names == "stop")
            {
                selection.Stop();
                return "stopped";
            }
            selection.Start();
            var wanted = names.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var path in tray.Files.Where(f => wanted.Contains(Path.GetFileName(f))))
                selection.Toggle(path);
            return String.Join("|", selection.Of(tray.Files));
        });

    [DevFlowAction("share-files", Description = "Shares the files picked in the tray (or these | separated paths) with a link, as the tray's Share link does, and opens the Share tab")]
    public static Task<string> ShareFiles(string paths = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var tray = Services.GetRequiredService<Services.FileTrayService>();
            var selection = Services.GetRequiredService<Services.TraySelection>();
            var share = Services.GetRequiredService<Notcho.Chips.IFileShare>();
            IReadOnlyList<string> chosen = paths.Length > 0 ? paths.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : selection.Targets(tray.Files);
            _ = share.ShareAsync(chosen);
            selection.Stop();
            Services.GetRequiredService<Notcho.Chips.INotches>().OpenPinned(share.Tab);
            return String.Join("|", chosen);
        });

    [DevFlowAction("share-state", Description = "Share: running, the address, the folder or the files (with their ids), and whether the QR code shows")]
    public static Task<string> ShareState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var share = Services.GetRequiredService<Services.ShareService>();
            return $"running={share.IsRunning} url={share.Address?.Url ?? "none"} files={share.SharesFiles} folder={share.Folder} " +
                $"set={String.Join("|", share.Files.Select(f => $"{f.Id}:{f.Path}"))} code={share.ShowingCode} useCode={share.UseCode} error={share.Error ?? "none"}";
        });

    [DevFlowAction("share-use", Description = "Share: folder or files (which to share, as the tab's chips do), stop, start, code (show or hide the QR code), or remove:<path> (take a file off the set)")]
    public static Task<string> ShareUse(string what = "folder")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(async () =>
        {
            var share = Services.GetRequiredService<Services.ShareService>();
            if (what == "folder")
                await share.ShareFolderAsync();
            else if (what == "files")
                await share.ShareFilesAsync();
            else if (what == "stop")
                await share.StopAsync();
            else if (what == "start")
                await share.StartAsync();
            else if (what == "code")
                share.ToggleCodeShown();
            else if (what.StartsWith("remove:", StringComparison.Ordinal))
                share.RemoveFile(what["remove:".Length..]);
            return $"running={share.IsRunning} files={share.SharesFiles} set={share.Files.Count}";
        });

    [DevFlowAction("share-start", Description = "Share: shares this folder (stopping any share first), as choosing it on the tab and pressing Share does. Returns what was shared before, to put back with share-folder")]
    public static Task<string> ShareStart([Description("The folder's full path")] string folder)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(async () =>
        {
            if (!Directory.Exists(folder))
                return "no such folder";
            var share = Services.GetRequiredService<Services.ShareService>();
            var settings = Services.GetRequiredService<Services.ShareSettings>();
            var before = $"before={settings.ShareFolder} files={settings.ShareFilesOn}";
            await share.StopAsync();
            settings.ShareFolder = folder;
            await share.ShareFolderAsync();
            await share.StartAsync();
            return $"{before} running={share.IsRunning} url={share.LocalUrl ?? "none"} error={share.Error ?? "none"}";
        });

    [DevFlowAction("share-folder", Description = "Share: stops sharing and sets the folder the tab shares (and whether the set of files is shared instead) without sharing anything, to put back what share-start replaced")]
    public static Task<string> ShareFolder([Description("The folder's full path, or empty for none")] string folder, bool files = false)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(async () =>
        {
            var share = Services.GetRequiredService<Services.ShareService>();
            var settings = Services.GetRequiredService<Services.ShareSettings>();
            await share.StopAsync();
            settings.ShareFolder = folder;
            settings.ShareFilesOn = files;
            return $"running={share.IsRunning} folder={settings.ShareFolder} files={settings.ShareFilesOn}";
        });

    [DevFlowAction("drop-send", Description = "Sends what the picker is open for to the Notcho with this name, as clicking it does")]
    public static Task<string> DropSend(string name)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var drop = Services.GetRequiredService<Services.DropService>();
            var peer = drop.Peers.FirstOrDefault(p => p.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (peer == null)
                return "no such Notcho";
            drop.SendTo(peer);
            return "sending";
        });

    [DevFlowAction("translation-state", Description = "The Translation tab's languages, text, translation, engine and any problem")]
    public static Task<string> TranslationState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var t = Services.GetRequiredService<Services.TranslationService>();
            return $"from={t.From.Code} detected={t.Detected?.Code} to={t.To.Code} engine={t.EngineName} translating={t.IsTranslating} speak={t.CanSpeak} speaking={t.Speaking} text={t.Text} translation={t.Translation} problem={t.Problem}";
        });

    [DevFlowAction("capture-state", Description = "The Capture tab: its choice (Screenshot, Record, Text or Colour), whether it can read text and pick colours, the text last read, the colour format and the swatches")]
    public static Task<string> CaptureTabState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var c = Services.GetRequiredService<Services.CaptureService>();
            var choice = c.ColourChosen ? "Colour" : c.Mode.ToString();
            var swatches = String.Join(",", c.Colours.Select(s => s.Hex));
            return $"state={c.State} choice={choice} text={c.CanReadText} colour={c.CanPickColour} translate={c.CanTranslate} format={c.ColourFormat} swatches={swatches} message={c.Message} lastText={c.LastText}";
        });

    [DevFlowAction("capture-pick-colour", Description = "Opens Capture's colour picker over every display, as the Colour choice does; the colour clicked is copied and kept as a swatch")]
    public static Task CapturePickColour()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var capture = Services.GetRequiredService<Services.CaptureService>();
            capture.ChooseColour();
            _ = capture.PickColourAsync(Services.GetRequiredService<Notcho.Chips.INotches>().FoldAway);
        });

    [DevFlowAction("voice-note-test", Description ="Records a voice note for a few seconds, with or without listening alongside, and returns how loud the recording came out (a peak of 0 is no sound at all)")]
    public static async Task<string> VoiceNoteTest(
        [Description("Seconds to record")] int seconds = 3,
        [Description("Whether the speech recognizer listens alongside the recorder")] bool transcribe = false)
    {
        var settings = Services.GetRequiredService<Services.SpeechSettings>();
        var notes = Services.GetRequiredService<Services.VoiceNotesService>();
        var dispatcher = Services.GetRequiredService<IDispatcher>();
        var was = settings.VoiceNotesTranscribe;
        await dispatcher.DispatchAsync(() => settings.VoiceNotesTranscribe = transcribe);
        await dispatcher.DispatchAsync(notes.ToggleRecordingAsync);
        var listening = notes.IsListening;
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        await dispatcher.DispatchAsync(notes.ToggleRecordingAsync);
        await dispatcher.DispatchAsync(() => settings.VoiceNotesTranscribe = was);

        var note = notes.Notes.FirstOrDefault();
        if (note == null)
            return $"no note kept (denied={notes.IsDenied})";
        var bytes = await File.ReadAllBytesAsync(note.Path);
        var samples = (bytes.Length - 44) / 2;
        var peak = 0;
        double sum = 0;
        for (var i = 0; i < samples; i++)
        {
            var value = BitConverter.ToInt16(bytes, 44 + i * 2);
            peak = Math.Max(peak, Math.Abs((int)value));
            sum += value * (double)value;
        }
        return $"{Path.GetFileName(note.Path)} listening={listening} samples={samples} peak={peak} rms={Math.Sqrt(sum / Math.Max(1, samples)):0.0} denied={notes.IsDenied}";
    }

    [DevFlowAction("transcribe-note-test", Description = "Transcribes the newest voice note with the engine Settings has chosen (or Whisper with the model given), and returns the transcript or why not")]
    public static async Task<string> TranscribeNoteTest([Description("A Whisper model file to use, e.g. ggml-tiny.bin; empty keeps Settings' choice")] string model = "")
    {
        var settings = Services.GetRequiredService<Services.SpeechSettings>();
        var notes = Services.GetRequiredService<Services.VoiceNotesService>();
        var dispatcher = Services.GetRequiredService<IDispatcher>();
        if (model.Length > 0)
            await dispatcher.DispatchAsync(() =>
            {
                settings.SpeechEngine = Notcho.Services.SpeechEngine.Whisper;
                settings.WhisperModel = model;
            });
        var note = notes.Notes.FirstOrDefault();
        if (note == null)
            return "no note";
        var started = Clock.GetTimestamp();
        await dispatcher.DispatchAsync(() => notes.TranscribeAsync(note));
        return $"engine={settings.SpeechEngine} model={settings.WhisperModel} took={Clock.GetElapsedTime(started).TotalMilliseconds:0}ms transcript={notes.Transcript(note)} error={notes.TranscriptionError(note)}";
    }

#if AIRPLAY
    // AirPlay is added by the heads that can show mirrored screens (AIRPLAY in their projects).
    [DevFlowAction("airplay-on", Description = "AirPlay: turns the receiver on or off, as Settings' switch does, and asks the code or not (on, off, nocode)")]
    public static Task<string> AirPlayOn(string state)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Notcho.Services.AirPlaySettings>();
            settings.AirPlayEnabled = state != "off";
            if (state == "nocode")
                settings.AirPlayRequireCode = false;
            return $"enabled={settings.AirPlayEnabled} code={settings.AirPlayRequireCode}";
        });

    [DevFlowAction("airplay-state", Description = "AirPlay: whether it's advertised, the code asked for, and each mirrored device's picture size and recording")]
    public static Task<string> AirPlayState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var receiver = Services.GetRequiredService<Notcho.Services.AirPlayService>();
            var devices = receiver.Devices.Select(d => $"{d.Name} ({d.Model}) {d.Window?.PictureSize} recording={d.IsRecording} {d.RecordingElapsed:mm\\:ss} onTop={d.KeepOnTop} problem={d.Problem}");
            return $"running={receiver.IsRunning} name={receiver.AdvertisedName} port={receiver.Port} code={receiver.Code} error={receiver.Error} helperMissing={receiver.IsHelperMissing} missing={receiver.Missing} | {String.Join(" | ", devices)}";
        });

    [DevFlowAction("airplay-screenshot", Description = "Takes a screenshot of the latest mirrored device, as the AirPlay tab's button does")]
    public static async Task<string> AirPlayScreenshot()
    {
        var receiver = Services.GetRequiredService<Notcho.Services.AirPlayService>();
        var device = await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => receiver.Latest);
        return device == null ? "no device" : $"saved={await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => receiver.ScreenshotAsync(device))}";
    }

    [DevFlowAction("airplay-record", Description = "Starts or stops recording the latest mirrored device, as the AirPlay tab's button does")]
    public static async Task<string> AirPlayRecord()
    {
        var receiver = Services.GetRequiredService<Notcho.Services.AirPlayService>();
        var dispatcher = Services.GetRequiredService<IDispatcher>();
        var device = await dispatcher.DispatchAsync(() => receiver.Latest);
        if (device == null)
            return "no device";
        await dispatcher.DispatchAsync(() => receiver.ToggleRecordingAsync(device));
        return $"recording={device.IsRecording} problem={device.Problem}";
    }
#endif

    [DevFlowAction("deck-folders", Description = "Lists the deck's folders and the actions of the keys in each, in slot order (empty slots as -)")]
    public static Task<string> DeckFolders()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var layout = Services.GetRequiredService<Services.Deck.DeckService>().Layout;
            return String.Join("\n", layout.Folders.Select(f => $"{(f.Name.Length > 0 ? f.Name : f.Id)}: {String.Join(" ", f.Keys.Select(k => k == null ? "-" : k.ActionId + (k.Parameter("layout") is { } l ? "(" + l + ")" : "")))}"));
        });

    [DevFlowAction("deck-press", Description = "Presses the first deck key with an action (decor.nachos, slides.next), anywhere in the deck, as the notch or a phone does through DeckService.PressAsync, and says how it went")]
    public static Task<string> DeckPress(string action)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => PressDeckKey(action));

    [DevFlowAction("deck-run", Description = "Runs a Deck action by its id (capture.screen, slides.next) on no key, as the Assistant's run_action does, and says how it went")]
    public static Task<string> DeckRun(string action)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(async () =>
        {
            var found = Services.GetRequiredService<Services.Deck.DeckCatalog>().Action(action);
            if (found == null)
                return $"No action {action}";
            var result = await Services.GetRequiredService<Services.Deck.DeckService>().RunActionAsync(found, new Dictionary<string, string>(), "devflow");
            return $"{action}: {result.Status} {result.Message}";
        });

    static async Task<string> PressDeckKey(string action)
    {
        var deck = Services.GetRequiredService<Services.Deck.DeckService>();
        var key = deck.Layout.Folders.SelectMany(f => f.Keys).FirstOrDefault(k => k?.ActionId == action);
        if (key == null)
            return $"No key for {action} in the deck";
        var result = await deck.PressAsync(key.Id);
        return $"{action}: {result.Status} {result.Message}";
    }

    [DevFlowAction("deck-reset", Description = "Resets the deck to the starting deck as Settings ▸ Deck's Reset does (undo with deck-undo-reset)")]
    public static Task<bool> DeckReset()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var deck = Services.GetRequiredService<Services.Deck.DeckService>();
            deck.Reset();
            return deck.CanUndoReset;
        });

    [DevFlowAction("deck-undo-reset", Description = "Puts back the deck from before the last reset, as Settings ▸ Deck's Undo the reset does")]
    public static Task DeckUndoReset()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.Deck.DeckService>().UndoReset());

    [DevFlowAction("deck-open-folder", Description = "Opens a deck folder on the notch by its name (More, Presentation), or the first page for an empty name")]
    public static Task<bool> DeckOpenFolder([Description("The folder's name, or empty for the first page")] string name = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var deck = Services.GetRequiredService<Services.Deck.DeckService>();
            var folder = deck.Layout.Folders.FirstOrDefault(f => !f.IsRoot && String.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
            deck.OpenNotchFolder(folder?.Id);
            return folder != null;
        });

    [DevFlowAction("in-use-look", Description = "Looks for the programs holding a file or folder open, as dropping it on the notch does; open the InUse tab to see them")]
    public static Task InUseLook([Description("The file's or folder's full path")] string path)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.InUseService>().Look([path]));

    [DevFlowAction("deck-edit", Description = "Puts the notch's Deck tab in or out of edit mode")]
    public static Task DeckEdit([Description("True for edit mode")] bool editing = true)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<DeckService>().SetNotchEditing(editing));

    [DevFlowAction("draw", Description = "Draw on the screen as the Draw tab's buttons do: start a tool by id (arrow, arrow-2, laser-1, ruler-1) or kind (the first of it that's on, pointer tools too), stop, clear, pin or unpin the magnifier showing, or turn showing keys and clicks on (keys) or off (keys-off); says what's drawing, whether it's pinned, whether anything's drawn, the tools, and whether keys are shown")]
    public static Task<string> Draw([Description("A tool's id or kind (Arrow, Pen, Circle, Rectangle, Spotlight, Magnifier, Laser, Ruler) to start drawing; stop; clear; pin; unpin; keys; or keys-off")] string what = "Arrow")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var draw = Services.GetRequiredService<Services.DrawService>();
            if (String.Equals(what, "stop", StringComparison.OrdinalIgnoreCase))
                draw.Stop();
            else if (String.Equals(what, "clear", StringComparison.OrdinalIgnoreCase))
                draw.Clear();
            else if (String.Equals(what, "pin", StringComparison.OrdinalIgnoreCase))
                draw.Pin(true);
            else if (String.Equals(what, "unpin", StringComparison.OrdinalIgnoreCase))
                draw.Pin(false);
            else if (String.Equals(what, "keys", StringComparison.OrdinalIgnoreCase))
                draw.SetShowInput(true);
            else if (String.Equals(what, "keys-off", StringComparison.OrdinalIgnoreCase))
                draw.SetShowInput(false);
            else if ((draw.Find(what) ?? draw.ToolsOn.FirstOrDefault(t => String.Equals(t.Type.ToString(), what, StringComparison.OrdinalIgnoreCase))) is { } tool)
                draw.Start(tool.Id);
            return $"supported={draw.IsSupported} active={draw.Active ?? "none"} pinned={draw.IsPinned} drawn={draw.HasDrawing} tools={String.Join(",", draw.Tools.Select(t => $"{t.Id}:{(t.On ? "on" : "off")}"))} clear={draw.ClearOn} " +
                $"showInput={draw.ShowInputOn} keysShown={draw.IsShowingKeys} canMagnify={draw.CanMagnify}";
        });

    /// <summary>The speed test history put aside by <c>speed-history fake</c>, for <c>restore</c>.</summary>
    static (string[]? History, string? Last)? keptSpeedTests;

    [DevFlowAction("speed-history", Description = "The System tab's speed test history: 'fake' puts twelve made-up tests in its place (yours kept aside), 'restore' puts yours back")]
    public static Task<string> SpeedHistory(string mode = "fake")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Notcho.Services.StatsSettings>();
            if (mode == "restore")
            {
                if (keptSpeedTests is { } kept)
                {
                    settings.SpeedTestHistory = kept.History;
                    settings.SpeedTestLast = kept.Last;
                    keptSpeedTests = null;
                }
            }
            else
            {
                keptSpeedTests ??= (settings.SpeedTestHistory, settings.SpeedTestLast);
                var now = Clock.GetLocalNow();
                double[] downs = [412, 438, 445, 391, 420, 452, 160, 401, 433, 447, 428, 440];
                var fake = downs.Select((d, i) => new Notcho.Services.SpeedTestResult(d, d * 0.42, 30 + i % 4, 4, now.AddDays(i - downs.Length))).ToList();
                settings.SpeedTestHistory = fake.Select(r => r.Serialize()).ToArray();
                settings.SpeedTestLast = fake[^1].Serialize();
            }
            Services.GetRequiredService<Notches>().OpenPinned("Stats");
            return $"{mode}: {settings.SpeedTestHistory?.Length ?? 0} kept";
        });

    [DevFlowAction("today-samples", Description = "Puts made-up tasks (overdue, due today at a time and at none, tomorrow), a running timer and a site that's down on Today, for this session and never in the real lists; 'clear' takes them away. Calendar's own made-up events are calendar-samples")]
    public static Task<string> TodaySamples(string mode = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var samples = Services.GetServices<Notcho.Chips.ITodaySource>().OfType<TodaySampleSource>().Single();
            samples.Show(mode != "clear");
            Services.GetRequiredService<Notches>().OpenPinned("Today");
            return mode == "clear" ? "cleared" : "shown";
        });

    [DevFlowAction("currency", Description = "Sets the Currency tab, each part left as it is when empty: days back (0 for live), the chart's range (Day, Week, Month, Year, FiveYears, All), the currency charted, keys typed (space between), and the picker (None, From, List); opens the tab and says what's set")]
    public static Task<string> Currency(string daysBack = "", string range = "", string charted = "", string keys = "", string picking = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var currency = Services.GetRequiredService<Notcho.Services.CurrencyService>();
            Services.GetRequiredService<Notches>().OpenPinned(Notcho.Services.CurrencyService.TabId);
            if (Int32.TryParse(daysBack, out var back))
                currency.On(back == 0 ? null : currency.Today.AddDays(-back));
            if (Enum.TryParse<Notcho.Services.ChartRange>(range, out var chartRange))
                currency.ChartOver(chartRange);
            if (charted.Length > 0)
                currency.ChartOf(charted);
            foreach (var key in keys.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                currency.Press(key);
            if (Enum.TryParse<Notcho.Services.CurrencyPicking>(picking, out var pick))
                currency.Pick(pick);
            return $"from={currency.From} listed={String.Join(",", currency.Listed)} day={currency.Day} range={currency.Range} charted={currency.Charted} amount={currency.Input} picking={currency.Picking}";
        });

    [DevFlowAction("pixels-tell", Description = "Has a Pixel Pal in each scene mention something: Timer, NewYear, Song, BatteryLow, PluggedIn, Trouble or TroubleOver")]
    public static Task<bool> PixelsTell(string news = "Timer")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Services.PixelWorlds>().Tell(news));

    [DevFlowAction("pixels", Description = "Sets Pixel Pals' theme (notcho, room, town, camp, christmas), where it sits on the desktop (off, widget, strip, panel) and its size (small, medium, large), each left as it is when empty, and says what's set")]
    public static Task<string> Pixels(string theme = "", string placement = "", string size = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.PixelsSettings>();
            if (Enum.TryParse<Notcho.Pixels.PixelTheme>(theme, true, out var newTheme))
                settings.PixelsTheme = newTheme;
            if (Enum.TryParse<Services.PixelPlacement>(placement, true, out var newPlacement))
                settings.PixelsPlacement = newPlacement;
            if (Enum.TryParse<Services.PixelSize>(size, true, out var newSize))
                settings.PixelsSize = newSize;
            var worlds = Services.GetRequiredService<Services.PixelWorlds>();
            return $"theme={settings.PixelsTheme} placement={settings.PixelsPlacement} size={settings.PixelsSize} widgetAt={settings.PixelsWidgetAt} panelAt={settings.PixelsPanelAt} {worlds.Describe()}";
        });

    [DevFlowAction("decor", Description = "Sets the decorations' schedule (off, seasons, always), theme (holiday, notcho, newyear, spooky, winter, hearts, party), edges (top, bottom, topandbottom, allaround), motion (twinkle, chase, steady) and style (smooth, eightbit), each left as it is when empty; inShares (true, false, empty to leave) shows them in screenshots; falling (true, false, empty to leave) lets things fall; confetti=true throws some; says what's up")]
    public static Task<string> Decor(string schedule = "", string theme = "", string edges = "", string motion = "", string style = "", bool confetti = false, string inShares = "", string falling = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.DecorSettings>();
            if (Enum.TryParse<Services.DecorSchedule>(schedule, true, out var newSchedule))
                settings.DecorSchedule = newSchedule;
            if (Enum.TryParse<Services.DecorTheme>(theme, true, out var newTheme))
                settings.DecorTheme = newTheme;
            if (Enum.TryParse<Notcho.Platform.DecorEdges>(edges, true, out var newEdges))
                settings.DecorEdges = newEdges;
            if (Enum.TryParse<Notcho.Platform.DecorBlinkKind>(motion, true, out var newMotion))
                settings.DecorMotion = newMotion;
            if (Enum.TryParse<Services.DecorStyle>(style, true, out var newStyle))
                settings.DecorStyle = newStyle;
            if (bool.TryParse(inShares, out var newInShares))
                settings.DecorInShares = newInShares;
            if (bool.TryParse(falling, out var newFalling))
                settings.DecorFalling = newFalling;
            var decor = Services.GetRequiredService<Services.DecorService>();
            if (confetti)
                decor.Play(Notcho.Services.DecorCelebrationKind.Confetti);
            return $"schedule={settings.DecorSchedule} theme={decor.Theme?.ToString() ?? "none"} showing={decor.IsShowing} still={decor.IsStill} steppedAside={decor.SteppedAside} " +
                $"edges={settings.DecorEdges} motion={settings.DecorMotion} style={settings.DecorStyle} size={settings.DecorSize} inShares={settings.DecorInShares} falling={settings.DecorFalling} supported={decor.IsSupported} canFall={decor.CanFall}";
        });

    [DevFlowAction("prompter-script", Description = "Sets the teleprompter's script, as Save in Settings does: sample (a few sentences over two pages), or the text given (\\n for a new line, --- on a line of its own for a page)")]
    public static Task<string> PrompterScript([Description("sample, or the script's text")] string text = "sample")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.PrompterSettings>();
            settings.TeleprompterScript = text == "sample"
                ? "Good morning, everyone. Thanks for coming along today.\nThis talk is about reading a script without looking like it. The words roll right under the camera, so your eyes stay on the lens.\n---\nPage two starts here. Press the right arrow for the next sentence! Hold shift for a single word.\nAnd that is the end of the sample."
                : text.Replace("\\n", "\n");
            return PrompterStateText();
        });

    [DevFlowAction("prompter-play", Description = "Plays or pauses the teleprompter as its play button does (play, pause or toggle), in the way picked (prompter-mode)")]
    public static Task<string> PrompterPlay([Description("play, pause or toggle")] string what = "toggle")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(async () =>
        {
            var prompter = Services.GetRequiredService<Services.TeleprompterService>();
            if (String.Equals(what, "play", StringComparison.OrdinalIgnoreCase))
                await prompter.PlayAsync();
            else if (String.Equals(what, "pause", StringComparison.OrdinalIgnoreCase))
                prompter.Pause();
            else
                prompter.Toggle();
            return PrompterStateText();
        });

    [DevFlowAction("prompter-mode", Description = "Sets how the teleprompter moves (scroll, words, voice), and optionally its font (sans, serif, mono), highlight colour (yellow, white, green, blue, pink, orange), the screen's flip (none, horizontal, vertical, both) and hiding from screen shares (on, off: off to take screenshots of it); empty leaves one as it is")]
    public static Task<string> PrompterMode(string guidance = "", string font = "", string highlight = "", string flip = "", string hide = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var settings = Services.GetRequiredService<Services.PrompterSettings>();
            if (Enum.TryParse<Services.PrompterGuidance>(guidance, true, out var g))
                settings.TeleprompterGuidance = g;
            if (Enum.TryParse<Services.PrompterFont>(font, true, out var f))
                settings.TeleprompterFont = f;
            if (Enum.TryParse<Services.PrompterHighlight>(highlight, true, out var h))
                settings.TeleprompterHighlight = h;
            if (Enum.TryParse<Services.PrompterFlip>(flip, true, out var turned))
                settings.TeleprompterScreenFlip = turned;
            if (hide is "on" or "off")
                settings.TeleprompterHideFromShare = hide == "on";
            return PrompterStateText();
        });

    [DevFlowAction("prompter-move", Description = "Moves the teleprompter as a key while reading does: a key's name (Space, Left, Right, Shift+Left, Shift+Right, Up, Down, Primary+Up, Primary+Left, Primary+Right, Escape), word:<n> to jump to a word as a tap does, or heard:<text> to feed the voice follower as speech would")]
    public static Task<string> PrompterMove([Description("A key's name, word:<n>, or heard:<text>")] string key = "Right")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var prompter = Services.GetRequiredService<Services.TeleprompterService>();
            if (key.StartsWith("word:", StringComparison.OrdinalIgnoreCase) && Int32.TryParse(key[5..], out var word))
                prompter.JumpTo(word);
            else if (key.StartsWith("heard:", StringComparison.OrdinalIgnoreCase))
                prompter.Hear(key[6..]);
            else
                prompter.Move(Notcho.Services.PrompterKeys.Move(key));
            return PrompterStateText();
        });

    [DevFlowAction("prompter-screen", Description = "Shows or puts away the teleprompter screen (show, hide or toggle) on the display picked in Settings (or the first that isn't built in), and says which displays there are")]
    public static Task<string> PrompterScreen([Description("show, hide or toggle")] string what = "toggle", [Description("A display's id to put it on; empty leaves it as it is")] string display = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var screens = Services.GetRequiredService<Services.PrompterScreens>();
            if (display.Length > 0)
                Services.GetRequiredService<Services.PrompterSettings>().TeleprompterScreenDisplay = display;
            if (String.Equals(what, "show", StringComparison.OrdinalIgnoreCase))
                screens.Show();
            else if (String.Equals(what, "hide", StringComparison.OrdinalIgnoreCase))
                screens.Hide();
            else
                screens.Toggle();
            return $"available={screens.IsAvailable} on={screens.IsOn} display={screens.Display?.Id ?? "none"} displays={String.Join(",", screens.Displays.Select(d => $"{d.Id}:{d.Name}{(d.IsBuiltIn ? "(built-in)" : "")}"))} " + PrompterStateText();
        });

    [DevFlowAction("prompter-state", Description = "Says what the teleprompter is doing: the mode, playing, listening, speaking, the place, the word and the page")]
    public static Task<string> PrompterState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(PrompterStateText);

    static string PrompterStateText()
    {
        var prompter = Services.GetRequiredService<Services.TeleprompterService>();
        var follower = prompter.Follower;
        var current = follower.Current;
        var word = current >= 0 && current < follower.Words.Count ? follower.Words[current] : null;
        var text = word == null ? "none" : follower.Paragraphs[word.Paragraph].Substring(word.Start, word.Length);
        var (page, pages) = prompter.Pages;
        return $"guidance={prompter.Guidance} canListen={prompter.CanListen} running={prompter.IsRunning} listening={prompter.IsListening} speaking={prompter.IsSpeaking} " +
            $"offset={prompter.Offset:0} height={prompter.ScriptHeight:0} progress={prompter.Progress:0.000} word={current}:{text} page={page + 1}/{pages} words={follower.Words.Count}" +
            (prompter.ListenProblem is { } problem ? $" problem={problem}" : "");
    }

    [DevFlowAction("decor-celebrate", Description = "Plays a celebration (confetti, nachos, fireworks) now, as its button does; still (true, false, empty for what the system asks) shows the held-still version; stop=true takes one playing away. Says what's playing")]
    public static Task<string> DecorCelebrate(string kind = "confetti", string still = "", bool stop = false)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var decor = Services.GetRequiredService<Services.DecorService>();
            if (stop)
                decor.StopCelebrating();
            else if (Enum.TryParse<Notcho.Services.DecorCelebrationKind>(kind, true, out var picked))
                decor.Play(picked, bool.TryParse(still, out var held) ? (bool?)held : null);
            return DescribeCelebration(decor);
        });

    [DevFlowAction("decor-celebration", Description = "Says what celebration is playing or last played: its kind, how far in, whether held still, the displays and their pieces, the keys and Settings' choices")]
    public static Task<string> DecorCelebration()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => DescribeCelebration(Services.GetRequiredService<Services.DecorService>()));

    static string DescribeCelebration(Services.DecorService decor)
    {
        var settings = Services.GetRequiredService<Services.DecorSettings>();
        var head = $"canCelebrate={decor.CanCelebrate} length={settings.DecorCelebrationLength} amount={settings.DecorCelebrationAmount} " +
            $"features={settings.DecorCelebrate}:{settings.DecorCelebrateWith} displays={(decor.CelebrationDisplays() is { } ids ? String.Join(",", ids) : "*")}";
        if (decor.LastPlayed is not { } last)
            return $"{head} last=none";
        var seconds = (Clock.GetUtcNow() - last.At).TotalSeconds;
        var playing = !last.Celebration.IsOver(seconds);
#if MACOS
        var screens = AppKit.NSScreen.Screens.Select(s => $"{s.LocalizedName}:{last.Celebration.CountFor(s.Frame.Width, s.Frame.Height)}");
#else
        string[] screens = ["(the Mac's only)"];
#endif
        return $"{head} last={last.Kind} playing={playing} at={seconds:0.0}s of {last.Celebration.Length.TotalSeconds:0}s still={last.Celebration.Still} fps={last.Celebration.FramesPerSecond} piecesPerScreen={String.Join(",", screens)}";
    }
}

/// <summary>
/// Made-up things for Today, from the <c>today-samples</c> action: what the real chips would offer, so automation can see a
/// full day without adding to anyone's tasks (which sync) or starting their timer.
/// </summary>
sealed class TodaySampleSource : Notcho.Chips.ITodaySource
{
    bool shown;

    public string Id => "samples";

    public int Order => 25;

    public event EventHandler? Changed;

    public void Show(bool on)
    {
        this.shown = on;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public IEnumerable<Notcho.Chips.TodayEntry> Entries(DateOnly today, DateTime now)
    {
        if (!this.shown)
            return [];
        Notcho.Chips.TodayAction Done() => new("Check off", "circle", () => { });
        var tomorrow = today.AddDays(1);
        return
        [
            new("s:taxes", Notcho.Chips.TodayKind.Task, "Send the VAT return", today.AddDays(-2), "checklist", Ui.Orange) { Urgent = true, Action = Done(), Tab = "Tasks" },
            new("s:deck", Notcho.Chips.TodayKind.Task, "Finish the Q1 deck", today, "checklist", Ui.Orange) { Action = Done(), Tab = "Tasks" },
            new("s:call", Notcho.Chips.TodayKind.Task, "Call the landlord", today, "checklist", Ui.Orange) { Start = today.ToDateTime(new TimeOnly(16, 30)), Action = Done(), Tab = "Tasks" },
            new("s:pack", Notcho.Chips.TodayKind.Task, "Pack for the trip", tomorrow, "checklist", Ui.Orange) { Action = Done(), Tab = "Tasks" },
            new("s:sam", Notcho.Chips.TodayKind.Birthday, "Sam Taylor's birthday", today, "gift.fill", Ui.Pink) { Detail = "Turns 40", Tab = "Contacts" },
            new("s:timer", Notcho.Chips.TodayKind.Running, "Timer", today, "timer", Ui.Orange) { End = now.AddMinutes(18), Detail = "Ends at " + now.AddMinutes(18).ToShortTimeString(), Action = new("Pause", "pause.fill", () => { }), Tab = "Timer" },
            new("s:down", Notcho.Chips.TodayKind.Alert, "status.example.com down", today, "exclamationmark.triangle.fill", Ui.Red) { Urgent = true, Tab = "Uptime" }
        ];
    }
}
#endif
