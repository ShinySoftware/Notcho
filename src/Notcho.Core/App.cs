using Microsoft.Extensions.Logging;
using Notcho.Platform;

namespace Notcho;

/// <summary>
/// An app with no Dock, taskbar or menu-bar presence of its own. MAUI insists on a first window, so that window is
/// Settings: created hidden, and shown from the notch's gear or by launching the app again. Everything
/// visible lives in the notch window the notch service opens.
/// </summary>
public sealed class App : Application
{
    readonly IServiceProvider services;
    readonly Notches notch;
    readonly IPlatformShell shell;
    readonly Services.UpdateService updates;
    readonly Services.DesktopWidgets widgets;
    readonly Services.NotchoPlate plate;
    /// <summary>The window titles, in the language Notcho shows.</summary>
    readonly AppLocalized l;
    readonly ILogger<App> logger;
    Window? settingsWindow;
    Window? updateWindow;
    Window? setupWindow;
    Views.SetupPage? setupPage;
    bool started;
    /// <summary>
    /// The launch window's page was made before the chips started, so it has none of their categories (or their items
    /// in Peek and Plate): the first time it's shown it gets a fresh one.
    /// </summary>
    bool pageBeforeChips;

    public App(IServiceProvider services, Notches notch, IPlatformShell shell, IPlatformUi ui, Services.UpdateService updates, Services.DesktopWidgets widgets, Services.NotchoPlate plate, Notcho.AppLocalized l, ILogger<App> logger)
    {
        this.l = l;
        this.logger = logger;
        this.widgets = widgets;
        this.plate = plate;
        this.plate.OpenSettings = this.ShowPlateSettings;
        this.services = services;
        this.notch = notch;
        this.shell = shell;
        this.updates = updates;
        this.updates.Found += (_, release) => this.ShowUpdate(release);
        this.updates.ShowRelease = this.ShowUpdate;
        Views.Ui.Platform = ui;
        Services.NotchFill.GlassOpacity = ui.CanFrost ? 0.3f : 0.8f;
        this.widgets.OpenSettings = this.ShowSettings;
        this.notch.OpenSettingsWindow = this.ShowSettingsWindow;
        this.services.GetRequiredService<Services.GuideService>().OpenSetup = this.ShowSetup;
        this.UserAppTheme = AppTheme.Dark;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        // Where every page of Settings shows in the notch's panel, the window MAUI insists on has nothing to show.
        var window = Views.Ui.Platform.CanTypeInPanel ? new Window(new ContentPage()) { Title = this.l.SettingsWindowTitle } : this.CreateSettingsWindow();
        this.pageBeforeChips = true;

        // Hidden as soon as it exists: the app starts in the notch, not in a window.
        window.HandlerChanged += (_, _) =>
        {
            if (window.Handler?.PlatformView != null && !this.started)
                this.shell.Hide(window);
        };
        window.Created += async (_, _) =>
        {
            if (this.started)
                return;
            this.started = true;
            // GTK shows every window it makes, after its handler is set: hidden again here, before it's ever drawn.
            if (OperatingSystem.IsLinux())
                this.shell.Hide(window);
            // Each on its own: one that fails is logged, and the rest still start. An exception let out of this
            // handler would take the app down at launch.
            try
            {
                await this.notch.StartAsync();
            }
            catch (Exception ex)
            {
                this.logger.LogError(ex, "The notch couldn't start");
            }
            this.Start("desktop widgets", () => this.widgets.Start(this.notch.AvailableTabs));
            this.Start("the plate", () => this.plate.Start(this.notch.AvailableTabs));
            _ = this.SetUpLoginItemOnceAsync();
#if DEBUG
            // No update check on startup: a debug build is always out of date, so it would offer to replace
            // itself with the latest release every launch. Settings can still check by hand.
            // --open <Tab>: start with the panel pinned open on a tab, for driving the UI without a mouse.
            var args = Environment.GetCommandLineArgs();
            var i = Array.IndexOf(args, "--open");
            var asked = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            var known = this.notch.AvailableTabs.Select(t => t.Id).Append(Chips.NotchTabInfo.AllTabsId);
            if (known.FirstOrDefault(t => String.Equals(t, asked, StringComparison.OrdinalIgnoreCase)) is { } tab)
                this.notch.OpenPinned(tab);
#else
            _ = this.StartUpdatesAsync();
#endif
        };
        return window;
    }

    /// <summary>
    /// The update check, once the first-run setup has been finished or cancelled: an update offered over a first setup
    /// would be the first thing someone new saw. Someone with nothing to set up starts it at once.
    /// </summary>
    async Task StartUpdatesAsync()
    {
        var guide = this.services.GetRequiredService<Services.GuideService>();
        if (guide.IsStarted)
            await guide.FirstSetupSettled;
        else
            this.logger.LogWarning("The guide didn't start; checking for updates without waiting for setup");
        this.Dispatcher.Dispatch(() => this.Start("the update check", this.updates.Start));
    }

    /// <summary>Starts one thing at launch; if it fails, says so and lets the rest start.</summary>
    void Start(string what, Action start)
    {
        try
        {
            start();
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Couldn't start {What}", what);
        }
    }

    /// <summary>
    /// Settings' window, at the size it last had (see <see cref="Services.SettingsLayout.Restore"/>), and never smaller than
    /// its sidebar and a page need. A resize is saved once it settles, not at every step of the drag.
    /// </summary>
    Window CreateSettingsWindow()
    {
        var settings = this.services.GetRequiredService<Services.AppSettings>();
        var size = Services.SettingsLayout.Restore(settings.SettingsWindowSize);
        var window = new Window(this.services.GetRequiredService<SettingsPage>())
        {
            Title = this.l.SettingsWindowTitle,
            Width = size.Width,
            Height = size.Height,
            MinimumWidth = Services.SettingsLayout.MinWidth,
            MinimumHeight = Services.SettingsLayout.MinHeight
        };
        var resized = 0;
        window.SizeChanged += (_, _) =>
        {
            var mine = ++resized;
            window.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(600), () =>
            {
                // Only the size it settled on, and only a real one: a window being made or taken down reports none. Restore
                // keeps whatever's saved within the window's bounds.
                if (mine == resized && window.Width > 0 && window.Height > 0)
                    settings.SettingsWindowSize = Services.SettingsLayout.Save(window.Width, window.Height);
            });
        };
        window.Destroying += (_, _) =>
        {
            if (this.settingsWindow == window)
                this.settingsWindow = null;
        };
        this.settingsWindow = window;
        return window;
    }

    /// <summary>Notcho's settings, wherever this head shows them: opened again from the Dock or Finder, or from a widget's gear.</summary>
    public void ShowSettings() => ((Chips.INotches)this.notch).OpenSettings();

    /// <summary>Settings at Plate: from the plate's gear.</summary>
    public void ShowPlateSettings() => ((Chips.INotches)this.notch).OpenSettings(CorePages.Plate);

    /// <summary>
    /// The Settings window, for a page the notch's panel can't show: one typed in, on Linux on Wayland itself. A window already
    /// open on another page shows this one instead.
    /// </summary>
    /// <param name="page">The page's id, or null for the one it was last on.</param>
    void ShowSettingsWindow(string? page)
    {
        // The open panel sits over the top of the screen, where Settings would be read. Where Settings can be put over it
        // the panel stays as it is, kept open or not; elsewhere it folds away, pinned or not, and opens again on hover.
        if (!this.shell.PresentsAboveNotch)
            this.notch.FoldAway();

        if (page != null)
            SettingsPage.StartOn(page);
        // Closing Settings destroys its window; the next open makes a fresh one.
        if (this.settingsWindow == null)
            this.OpenWindow(this.CreateSettingsWindow());
        else if (this.pageBeforeChips || page != null)
            this.settingsWindow.Page = this.services.GetRequiredService<SettingsPage>();
        this.pageBeforeChips = false;
        SettingsPage.Viewed();

        if (this.settingsWindow != null)
            this.shell.Present(this.settingsWindow);
    }

    /// <summary>
    /// The release notes and Install, in a window of their own: found by a check, or asked for from
    /// Settings. One at a time - a newer release replaces the one showing.
    /// </summary>
    public void ShowUpdate(Services.AppRelease release)
    {
        if (!this.shell.PresentsAboveNotch)
            this.notch.FoldAway();
        if (this.updateWindow != null)
            this.CloseWindow(this.updateWindow);

        var page = new UpdatePage(this.updates, release, this.services.GetRequiredService<UpdatePageLocalized>(), this.services.GetRequiredService<ILauncher>());
        var window = new Window(page)
        {
            Title = page.Title,
            Width = 600,
            Height = 700
        };
        window.Destroying += (_, _) =>
        {
            if (this.updateWindow == window)
                this.updateWindow = null;
        };
        this.updateWindow = window;
        this.OpenWindow(window);
        this.shell.Present(window);
    }

    /// <summary>
    /// The setup window (see <see cref="Views.SetupPage"/>), one at a time: asked for again while open, it starts over where
    /// it's asked to.
    /// </summary>
    public void ShowSetup(Services.SetupMode mode)
    {
        if (!this.shell.PresentsAboveNotch)
            this.notch.FoldAway();
        if (this.setupWindow == null || this.setupPage == null)
        {
            Window? window = null;
            var page = new Views.SetupPage(
                this.services.GetRequiredService<Services.GuideService>(),
                this.services.GetRequiredService<Chips.SettingsBackup>(),
                this.services.GetServices<Platform.IFileDialogs>(),
                this.services.GetRequiredService<Views.GuideTabLocalized>(),
                this.services.GetRequiredService<Views.SetupPageLocalized>(),
                this.services.GetRequiredService<Notcho.SettingsPageLocalized>(),
                () =>
                {
                    if (window != null)
                        this.CloseWindow(window);
                });
            window = new Window(page) { Title = page.Title, Width = 680, Height = 640 };
            window.Destroying += (_, _) =>
            {
                if (this.setupWindow == window)
                {
                    this.setupWindow = null;
                    this.setupPage = null;
                }
                this.services.GetRequiredService<Services.GuideService>().SetupClosed();
            };
            this.setupWindow = window;
            this.setupPage = page;
            this.OpenWindow(window);
        }
        this.setupPage.Start(mode);
        this.shell.Present(this.setupWindow);
    }

    /// <summary>The setup window on these goals' pages (DevFlow).</summary>
    public void ShowSetupOn(IReadOnlyList<string> goals)
    {
        this.ShowSetup(Services.SetupMode.Goals);
        this.setupPage?.StartOn(goals);
    }

    /// <summary>
    /// The first launch turns on open at login, once. After that it's the user's call (Settings, or
    /// the system's login items), and turning it off has to stick, so this never runs again.
    /// </summary>
    async Task SetUpLoginItemOnceAsync()
    {
        var settings = this.services.GetRequiredService<Services.AppSettings>();
        var startup = this.services.GetRequiredService<Shiny.IAppStartupInstaller>();
        if (settings.LoginItemSetUp || !startup.IsSupported)
            return;
        settings.LoginItemSetUp = true;

        try
        {
            // Only from nothing: a login item the user turned off, or one already there, is left alone.
            if (await startup.GetState() == Shiny.AppStartupState.NotRegistered)
                await startup.Register();
        }
        catch
        {
            // Not fatal: Settings shows the real state and offers the switch.
        }
    }
}
