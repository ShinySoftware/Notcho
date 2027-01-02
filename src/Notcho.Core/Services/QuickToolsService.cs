using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Services.Deck;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// One quick button as it's drawn: its binding, its action, and how it looks now (lit while the action's state is on).
/// </summary>
/// <param name="Symbol">The action's SF Symbol (<see cref="DeckAction.Button"/>), or null to draw its Deck icon.</param>
/// <param name="Icon">The Deck's icon for it, for a button without a symbol: its lit one while it's on.</param>
public sealed record QuickButton(string BindingId, string ActionId, string Name, string? Symbol, string Icon, Color Tint, bool IsOn);

/// <summary>
/// The quick buttons: any action, with its parameters, under every tab (<see cref="PressTriggers.ButtonBar"/>) and on the
/// closed notch's left wing (<see cref="PressTriggers.ButtonNotch"/>), kept as bindings in <see cref="Presses"/>' one store, in
/// its order. It knows no chip: a button shows while its action is here, available and pressable, and looks as the action
/// says. A press is the action's tap, as a Deck key's is.
/// </summary>
[Singleton]
public sealed class QuickToolsService
{
    readonly Presses presses;
    readonly AppSettings settings;
    readonly ILogger logger;

    public QuickToolsService(Presses presses, AppSettings settings, IChipHost chips, ILogger<QuickToolsService> logger)
    {
        this.presses = presses;
        this.settings = settings;
        this.logger = logger;
        presses.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        // An action's state may have changed (lit, or gone): the deck's signal, which every source raises.
        chips.DeckChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        settings.Changed += (_, key) =>
        {
            if (key is nameof(AppSettings.ClickToOpen))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>A button came, went or was lit, or where they show changed. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>The buttons in the bar under every tab, in the store's order.</summary>
    public IReadOnlyList<QuickButton> Bar => this.Shown(PressTriggers.ButtonBar);

    /// <summary>
    /// The buttons on the closed notch: only while it opens on a click, as hovering would open it before one could be
    /// pressed.
    /// </summary>
    public IReadOnlyList<QuickButton> Notch => this.settings.ClickToOpen ? this.Shown(PressTriggers.ButtonNotch) : [];

    /// <summary>Every button binding, shown or not, for Settings.</summary>
    public IReadOnlyList<PressBinding> All => this.presses.All.Where(b => PressTriggers.IsButton(b.Trigger)).ToList();

    IReadOnlyList<QuickButton> Shown(string trigger)
    {
        var actions = this.presses.Actions().GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        return this.presses.All
            .Where(b => b.Trigger == trigger && b.On)
            .Select(b => (Binding: b, Action: actions.GetValueOrDefault(b.ActionId)))
            .Where(x => x.Action is { IsAvailable: true } && x.Action.Pressable(x.Binding.Key))
            .Select(x => Look(x.Binding, x.Action!))
            .ToList();
    }

    /// <summary>How a binding's button looks now.</summary>
    public static QuickButton Look(PressBinding binding, DeckAction action)
    {
        var key = binding.Key;
        var on = action.Look.Stateful && action.State(key).IsActive;
        var button = action.Button(key);
        var tint = button?.Tint ?? (Color.TryParse(action.Look.Accent, out var accent) ? accent : Colors.White);
        var icon = on && action.Look.ActiveIcon is { } lit ? lit : action.Look.Icon;
        return new QuickButton(binding.Id, action.Id, Presses.DescriptionOf(action, binding), button?.Symbol, icon, tint, on);
    }

    /// <summary>
    /// A button pressed: its action as it is now, not as it was when the button was drawn (a press on a lit one stops it),
    /// tapped as a Deck key is. An action that wants the screen clear has the panel folded away first, when it starts.
    /// </summary>
    /// <param name="from"><c>bar</c> or <c>notch</c>, for <see cref="Usage"/>.</param>
    public void Press(string bindingId, string from, Action? foldAway)
    {
        var binding = this.presses.All.FirstOrDefault(b => b.Id == bindingId);
        var action = binding == null ? null : this.presses.Find(binding.ActionId);
        if (binding == null || action is not { IsAvailable: true })
            return;
        var key = binding.Key;
        Usage.Action("deck/" + action.Id, ("from", from));
        var on = action.Look.Stateful && action.State(key).IsActive;
        if (action.FoldsPanel && !on)
            foldAway?.Invoke();
        _ = this.RunAsync(action, key);
    }

    async Task RunAsync(DeckAction action, DeckKey key)
    {
        try
        {
            await action.Run(key, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Quick button {Action}", action.Id);
        }
    }

    /// <summary>Puts a button for an action where asked (the end of the bar's or the notch's).</summary>
    public PressBinding? Add(string trigger, string actionId, IReadOnlyDictionary<string, string>? parameters = null)
        => this.presses.Add(MovedBinding.ForButton(trigger, actionId, parameters));

    /// <summary>Moves a button to the bar or the notch, keeping its place among the others.</summary>
    public void MoveTo(string bindingId, string trigger)
        => this.presses.Update(bindingId, b => b with { Trigger = trigger, Place = PressTriggers.PlaceOf(trigger) });

    /// <summary>Moves a button one place earlier (-1) or later (1) among those in the same place.</summary>
    public void Shift(string bindingId, int by) => this.presses.Shift(bindingId, by, b => PressTriggers.IsButton(b.Trigger));

    public void Remove(string bindingId) => this.presses.Remove(bindingId);

    /// <summary>
    /// What the buttons for a place look like now, so a bar or a notch is built again only when a button would look
    /// different (one lit, one gone).
    /// </summary>
    public static string KeyOf(IReadOnlyList<QuickButton> buttons) => String.Join('|', buttons.Select(b => $"{b.BindingId}:{b.IsOn}:{b.Symbol}:{b.Icon}:{b.Tint.ToArgbHex()}"));
}
