using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Hiding menu bar items: the head's <see cref="IMenuBarExtras"/> dividers put in and taken out as Settings says,
/// what they hide shown and hidden again after a while (never while a status item's menu is open), the key that shows
/// them, and any item opened from the notch, hidden or not.
/// </summary>
[Singleton]
public sealed class MenuBarService : IChipLifecycle, IRefreshable
{
    /// <summary>The tab's id, and Settings' page.</summary>
    public const string TabId = "MenuBar";
    /// <summary>Menu Bar's name for its key with <see cref="IGlobalKey"/>.</summary>
    public const string KeyOwner = "MenuBar";
    /// <summary>How long the items take to be laid out once the dividers move: then they're listed with their pictures.</summary>
    static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(700);
    static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(1);

    readonly IMenuBarExtras? bar;
    /// <summary>Says whether a top plate covers the menu bar, while the dividers come out.</summary>
    readonly IMenuBarLook? look;
    readonly IGlobalKey? key;
    readonly MenuBarSettings settings;
    readonly INotches notches;
    readonly ILogger logger;
    readonly IDispatcherTimer rehide;
    DateTimeOffset hideAt = DateTimeOffset.MaxValue;
    bool started;
    bool tapping;

    public MenuBarService(IEnumerable<IMenuBarExtras> bars, IEnumerable<IGlobalKey> keys, MenuBarSettings settings, INotches notches, IDispatcher dispatcher, ILogger<MenuBarService> logger, IEnumerable<IMenuBarLook>? looks = null)
    {
        this.look = looks?.FirstOrDefault();
        // Ticks on the main thread while shown items wait to hide again.
        this.rehide = dispatcher.CreateTimer();
        this.rehide.Interval = CheckEvery;
        this.rehide.Tick += (_, _) => this.CheckRehide();
        this.bar = bars.FirstOrDefault();
        this.key = keys.FirstOrDefault();
        this.settings = settings;
        this.notches = notches;
        this.logger = logger;
    }

    /// <summary>The head can hide status items (macOS).</summary>
    public bool IsSupported => this.bar != null;

    /// <summary>Accessibility allows Notcho to read and press other apps' items.</summary>
    public bool IsTrusted => this.bar?.IsTrusted == true;

    readonly HashSet<string> plates = [];

    /// <summary>
    /// The status items' widget is on a top plate, which covers the menu bar: the tab then lists them whether or not any are
    /// hidden behind dividers.
    /// </summary>
    public bool IsOnPlate => this.plates.Count > 0;

    public void SetOnPlate(string? displayId, bool on)
    {
        if (on)
            this.plates.Add(displayId ?? "");
        else
            this.plates.Remove(displayId ?? "");
    }

    /// <summary>
    /// A top plate covers the menu bar: the dividers come out, as an item macOS has dropped for want of room can't be read
    /// or pressed, and the items are the plate's widget's to show. Hiding comes back as the plate stops covering it.
    /// </summary>
    public bool IsCovered => this.look?.IsCovered == true;

    /// <summary><see cref="IsCovered"/> changed. On the main thread.</summary>
    public event EventHandler? CoveredChanged
    {
        add => this.look?.CoveredChanged += value;
        remove => this.look?.CoveredChanged -= value;
    }

    /// <summary>Settings ▸ Plate, where the top plate is set up (Core's page id, which is stored: never renamed).</summary>
    public void OpenPlateSettings() => this.notches.OpenSettings("Plate");

    /// <summary>The dividers are in the menu bar.</summary>
    public bool IsOn => this.bar?.IsEnabled == true;

    public MenuBarReveal Reveal => this.bar?.Reveal ?? MenuBarReveal.None;

    public IReadOnlyList<MenuBarExtra> Items => this.bar?.Items ?? [];

    /// <summary>The item last opened from the notch couldn't be found on screen, even shown: its id.</summary>
    public string? Missing { get; private set; }

    /// <summary>The items, what's shown, or whether the dividers are in changed.</summary>
    public event EventHandler? Changed;

    public void RequestTrust() => this.bar?.RequestTrust();

    public Task StartAsync(CancellationToken ct)
    {
        if (this.started || this.bar == null)
            return Task.CompletedTask;
        this.started = true;
        this.bar.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.bar.RevealRequested += (_, reveal) => this.Show(reveal);
        this.bar.OpenRequested += (_, settings) =>
        {
            if (settings)
                this.notches.OpenSettings(TabId);
            else
                this.notches.OpenPinned(TabId);
        };
        this.key?.Changed += (_, e) => this.OnKey(e);
        this.settings.Changed += (_, name) => this.SettingChanged(name);
        this.look?.CoveredChanged += (_, _) => this.Follow();
        this.ApplySpacing();
        this.Follow();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.key?.Stop(KeyOwner);
        this.rehide.Stop();
        // Quitting with items hidden would leave them hidden until Notcho runs again: the dividers go with it.
        this.bar?.SetEnabled(false, false);
        return Task.CompletedTask;
    }

    /// <summary>Lists the items again with their pictures: the tab is showing them.</summary>
    public Task RefreshAsync(CancellationToken ct) => this.bar?.RefreshAsync(pictures: true) ?? Task.CompletedTask;

    void SettingChanged(string name)
    {
        switch (name)
        {
            case nameof(MenuBarSettings.MenuBarEnabled):
            case nameof(MenuBarSettings.MenuBarShowArrow):
            case nameof(MenuBarSettings.MenuBarKey):
                this.Follow();
                break;
            case nameof(MenuBarSettings.MenuBarSpacing):
                this.ApplySpacing();
                break;
        }
    }

    /// <summary>
    /// The dividers and the key as Settings has them, once Accessibility allows. Public so the tab and Settings can try again
    /// once it may have been allowed: the system says nothing when it is.
    /// </summary>
    public void Follow()
    {
        if (this.bar == null || !this.started)
            return;
        this.FollowKey();
        var wanted = this.settings.MenuBarEnabled && this.bar.IsTrusted && !this.IsCovered;
        if (!wanted)
        {
            if (this.bar.IsEnabled)
                this.bar.SetEnabled(false, false);
            this.Changed?.Invoke(this, EventArgs.Empty);
            return;
        }
        var first = !this.bar.IsEnabled;
        this.bar.SetEnabled(true, this.settings.MenuBarShowArrow);
        if (first)
            _ = this.SurveyAsync();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Everything shown for a moment and listed, then hidden: an item that's hidden isn't in Accessibility, so what's
    /// behind the dividers is only known once it's been on screen.
    /// </summary>
    async Task SurveyAsync()
    {
        if (this.bar == null)
            return;
        this.bar.SetReveal(MenuBarReveal.All);
        await Task.Delay(SettleTime);
        // The only time the hidden items are on screen to be pictured unless they're opened: so pictured now.
        await this.bar.RefreshAsync(pictures: true);
        this.bar.SetReveal(MenuBarReveal.None);
        this.logger.LogInformation("Menu bar: {Count} items, {Hidden} hidden", this.bar.Items.Count, this.bar.Items.Count(i => i.Section != MenuBarSection.Shown));
    }

    /// <summary>Shows hidden items, or hides them again.</summary>
    public void Toggle() => this.Show(this.Reveal == MenuBarReveal.None ? MenuBarReveal.Hidden : MenuBarReveal.None);

    /// <summary>Shows everything, the always hidden items too, or hides them again.</summary>
    public void ToggleAll() => this.Show(this.Reveal == MenuBarReveal.All ? MenuBarReveal.None : MenuBarReveal.All);

    /// <summary>Shows what's asked, hiding it again after Settings' delay.</summary>
    public void Show(MenuBarReveal reveal)
    {
        if (this.bar is not { IsEnabled: true })
            return;
        this.bar.SetReveal(reveal, animate: true);
        this.HideLater();
    }

    /// <summary>
    /// Opens an item as a click on it would, from the notch: the notch folds away first, as the item's menu opens in the menu
    /// bar, and a hidden item is shown for it and hidden again later.
    /// </summary>
    public async Task<bool> OpenAsync(string id)
    {
        if (this.bar == null)
            return false;
        this.notches.FoldAway();
        var before = this.bar.Reveal;
        var pressed = await this.bar.PressAsync(id);
        if (this.bar.Reveal != before)
            this.HideLater();
        this.Missing = pressed ? null : id;
        if (!pressed)
        {
            this.logger.LogInformation("Menu bar: {Id} wasn't on screen to open", id);
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
        return pressed;
    }

    void HideLater()
    {
        var seconds = this.settings.MenuBarRehideSeconds;
        if (this.Reveal == MenuBarReveal.None || seconds <= 0)
        {
            this.hideAt = DateTimeOffset.MaxValue;
            this.rehide.Stop();
            return;
        }
        this.hideAt = DateTimeOffset.Now.AddSeconds(seconds);
        if (!this.rehide.IsRunning)
            this.rehide.Start();
    }

    void CheckRehide()
    {
        if (this.bar == null || DateTimeOffset.Now < this.hideAt)
            return;
        // A menu open, or the pointer in the menu bar: not yet, it'd close or jump from under the pointer.
        if (this.bar.IsInUse)
            return;
        this.hideAt = DateTimeOffset.MaxValue;
        this.rehide.Stop();
        this.bar.SetReveal(MenuBarReveal.None, animate: true);
    }

    void ApplySpacing()
    {
        if (this.bar == null)
            return;
        var spacing = this.settings.MenuBarSpacing;
        int? wanted = spacing < 0 ? null : (int)spacing;
        if (this.bar.Spacing != wanted)
            this.bar.Spacing = wanted;
    }

    /// <summary>The head can watch a key in other apps.</summary>
    public bool HasKey => this.key != null;

    /// <summary>The keys the head offers.</summary>
    public IReadOnlyList<KeyBinding> Bindings => (this.key?.Bindings ?? []).Select(KeyBinding.Find).OfType<KeyBinding>().ToList();

    /// <summary>The keys other owners (Dictation, Capture) watch now: left to them.</summary>
    public IReadOnlySet<string> Taken => (this.key?.Watched ?? new Dictionary<string, string>())
        .Where(w => w.Key != KeyOwner)
        .Select(w => w.Value)
        .ToHashSet();

    KeyBinding? Binding
    {
        get
        {
            var found = KeyBinding.Find(this.settings.MenuBarKey);
            return found != null && this.key?.Bindings.Contains(found.Name) == true ? found : null;
        }
    }

    void FollowKey()
    {
        if (this.key == null)
            return;
        this.tapping = false;
        if (this.Binding is not { } binding || !this.settings.MenuBarEnabled)
        {
            this.key.Stop(KeyOwner);
            return;
        }
        this.key.Watch(KeyOwner, binding.Name);
    }

    void OnKey(GlobalKeyEventArgs e)
    {
        if (e.Owner != KeyOwner)
            return;
        switch (e.Event)
        {
            case GlobalKeyEvent.Down:
                this.tapping = true;
                break;
            case GlobalKeyEvent.Up when this.tapping:
                this.tapping = false;
                // Another chip has this key too: it's left to that one.
                if (this.Binding is { } binding && !this.Taken.Contains(binding.Name))
                {
                    // Nothing's hidden in a covered bar: the key shows the items in the notch instead.
                    if (this.IsCovered)
                        this.notches.OpenPinned(TabId);
                    else
                        this.Toggle();
                }
                break;
            default:
                this.tapping = false;
                break;
        }
    }
}
