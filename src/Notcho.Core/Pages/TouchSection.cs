using Notcho.Chips;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Keys and gestures' trackpad (and, where it's read, the Magic Mouse): what each edge's slide moves (a dial,
/// or an action each way) and what each corner's double tap presses, set one at a time beneath it; then the feel. Only
/// where the head reads a trackpad. Corners are offered only while a tap doesn't click, and the section says why.
/// </summary>
sealed class TouchSection(TouchPresses touch, Presses presses, AppSettings settings, TouchSectionLocalized l)
{
    /// <summary>The pad kind being set (the Magic Mouse's or the trackpad's), the edge or corner open, and what's being picked for it.</summary>
    static Platform.TouchPadKind pad;
    static string? open;
    static string? slideKind;
    static string? way;
    static readonly ActionPicker picking = new();

    public IEnumerable<TableSection> Build(SettingsPageHost page)
    {
        if (!touch.IsSupported)
            yield break;

        void Changed(Action change)
        {
            change();
            page.RebuildPage();
        }

        var mouse = pad == Platform.TouchPadKind.MagicMouse;
        var section = Section(l.Title, touch.TapsClick && !mouse ? l.CornersNeedTapOff : l.Footer);
        if (touch.ReadsMagicMouse && settings.TouchMagicMouse)
        {
            section.Cells.Add(ChoiceCell(l.Pad, "slider.horizontal.3", Ui.Purple,
                [(Platform.TouchPadKind.Trackpad, l.Trackpad), (Platform.TouchPadKind.MagicMouse, l.MagicMouse)], pad, kind => Changed(() =>
                {
                    pad = kind;
                    Close();
                })));
        }
        var edgeTrigger = TouchPresses.TriggerOf(pad, corner: false);
        var cornerTrigger = TouchPresses.TriggerOf(pad, corner: true);
        var actions = presses.Actions().GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        var dials = touch.Dials();

        foreach (var edge in Enum.GetValues<TouchEdge>())
        {
            var place = TouchPresses.PlaceOf(edge);
            var bound = presses.All.Where(b => b.Trigger == edgeTrigger && b.Place == place).ToList();
            section.Cells.Add(new CommandCell
            {
                Title = this.EdgeName(edge),
                ValueText = bound.Count == 0 ? l.Nothing : String.Join(" · ", bound.Select(b => this.Words(b, actions, dials))),
                Command = new Command(() => Changed(() =>
                {
                    Breadcrumbs.Tapped("keys.touch.edge");
                    var was = open;
                    Close();
                    open = was == place ? null : place;
                }))
            });
            if (open == place)
                this.EditEdge(section, edgeTrigger, place, bound, actions.Values, dials, page, Changed);
        }

        if (!touch.TapsClick || mouse)
        {
            foreach (var corner in Enum.GetValues<TouchCorner>())
            {
                var place = TouchPresses.PlaceOf(corner);
                var bound = presses.All.FirstOrDefault(b => b.Trigger == cornerTrigger && b.Place == place);
                section.Cells.Add(new CommandCell
                {
                    Title = this.CornerName(corner),
                    ValueText = bound == null ? l.Nothing : this.Words(bound, actions, dials),
                    Command = new Command(() => Changed(() =>
                    {
                        Breadcrumbs.Tapped("keys.touch.corner");
                        var was = open;
                        Close();
                        open = was == place ? null : place;
                    }))
                });
                if (open == place)
                    this.EditCorner(section, cornerTrigger, place, bound, actions.Values, page, Changed);
            }
        }
        yield return section;

        var feel = Section(l.Feel, l.FeelFooter);
        var parts = new (string, string)[]
        {
            (nameof(EdgePart.Anywhere), l.Anywhere), (nameof(EdgePart.LowerHalf), l.LowerHalf), (nameof(EdgePart.UpperHalf), l.UpperHalf),
            (nameof(EdgePart.LowerThreeQuarters), l.LowerThreeQuarters), (nameof(EdgePart.UpperThreeQuarters), l.UpperThreeQuarters)
        };
        feel.Cells.Add(ChoiceCell(l.LeftPart, "slider.horizontal.3", Ui.Blue, parts, settings.TouchLeftPart, v => Changed(() => settings.TouchLeftPart = v)));
        feel.Cells.Add(ChoiceCell(l.RightPart, "slider.horizontal.3", Ui.Blue, parts, settings.TouchRightPart, v => Changed(() => settings.TouchRightPart = v)));
        var gated = Switch(l.Gated, "keyboard", Ui.Orange, settings.TouchGated, v => settings.TouchGated = v);
        gated.Description = l.GatedNote;
        feel.Cells.Add(gated);
        feel.Cells.Add(Switch(l.HoldsPointer, "slider.horizontal.3", Ui.Green, settings.TouchHoldsPointer, v => settings.TouchHoldsPointer = v));
        if (touch.ReadsMagicMouse)
        {
            var mouseOn = Switch(l.MagicMouseOn, "slider.horizontal.3", Ui.Pink, settings.TouchMagicMouse, v => Changed(() =>
            {
                settings.TouchMagicMouse = v;
                if (!v)
                    pad = Platform.TouchPadKind.Trackpad;
            }));
            mouseOn.Description = l.MagicMouseNote;
            feel.Cells.Add(mouseOn);
        }
        yield return feel;
    }

    static void Close()
    {
        open = null;
        slideKind = null;
        way = null;
        picking.Reset();
    }

    void EditEdge(TableSection section, string trigger, string place, IReadOnlyList<PressBinding> bound, IEnumerable<DeckAction> actions, IReadOnlyList<DeckDialAction> dials, SettingsPageHost page, Action<Action> changed)
    {
        section.Cells.Add(Captioned(l.Moves, ChipRows(
        [
            Chip(l.ADial, () => changed(() => slideKind = TouchPresses.SlideDial), slideKind == TouchPresses.SlideDial, Ui.Blue),
            Chip(l.TwoActions, () => changed(() => slideKind = "actions"), slideKind == "actions", Ui.Blue)
        ])));
        if (slideKind == TouchPresses.SlideDial)
        {
            section.Cells.Add(Captioned(l.Dial, ChipRows(dials.Select(d => Chip(d.Name, () => changed(() =>
            {
                this.Replace(trigger, place, [new MovedBinding(trigger, place, d.Id, new Dictionary<string, string> { [TouchPresses.SlideParameter] = TouchPresses.SlideDial })]);
                Close();
            }), tint: Ui.Blue)))));
        }
        if (slideKind == "actions")
        {
            var side = place is "left" or "right";
            section.Cells.Add(Captioned(l.Way, ChipRows(
            [
                Chip(side ? l.Up : l.Right, () => changed(() => { way = TouchPresses.SlideMore; picking.Reset(); picking.IsOpen = true; }), way == TouchPresses.SlideMore, Ui.Blue),
                Chip(side ? l.Down : l.Left, () => changed(() => { way = TouchPresses.SlideLess; picking.Reset(); picking.IsOpen = true; }), way == TouchPresses.SlideLess, Ui.Blue)
            ])));
            if (way != null && picking.AddRows(section, actions, l.Group, l.Action, page.RebuildPage) is var (action, parameters))
            {
                section.Cells.Add(Button(l.Use, () => changed(() =>
                {
                    var values = new Dictionary<string, string>(parameters ?? new Dictionary<string, string>()) { [TouchPresses.SlideParameter] = way };
                    // The other way's action stays; a dial doesn't, as a slide moves one or the other.
                    var kept = bound.Where(b => b.Parameter(TouchPresses.SlideParameter) is { } s && s != TouchPresses.SlideDial && s != way)
                        .Select(b => new MovedBinding(b.Trigger, b.Place, b.ActionId, b.Parameters, b.On)).ToList();
                    this.Replace(trigger, place, [.. kept, new MovedBinding(trigger, place, action.Id, values)]);
                    Usage.Action("keys.touch.add", ("action", action.Id), ("trigger", trigger));
                    Close();
                })));
            }
        }
        if (bound.Count > 0)
            section.Cells.Add(Button(l.Remove, () => changed(() =>
            {
                this.Replace(trigger, place, []);
                Close();
            })));
    }

    void EditCorner(TableSection section, string trigger, string place, PressBinding? bound, IEnumerable<DeckAction> actions, SettingsPageHost page, Action<Action> changed)
    {
        picking.IsOpen = true;
        if (picking.AddRows(section, actions, l.Group, l.Action, page.RebuildPage) is var (action, parameters))
        {
            section.Cells.Add(Button(l.Use, () => changed(() =>
            {
                this.Replace(trigger, place, [new MovedBinding(trigger, place, action.Id, parameters)]);
                Usage.Action("keys.touch.add", ("action", action.Id), ("trigger", trigger));
                Close();
            })));
        }
        if (bound != null)
            section.Cells.Add(Button(l.Remove, () => changed(() =>
            {
                this.Replace(trigger, place, []);
                Close();
            })));
    }

    /// <summary>Puts <paramref name="with"/> where the edge's or corner's bindings were.</summary>
    void Replace(string trigger, string place, IReadOnlyList<MovedBinding> with)
    {
        foreach (var old in presses.All.Where(b => b.Trigger == trigger && b.Place == place).ToList())
            presses.Remove(old.Id);
        foreach (var moved in with)
            presses.Add(moved);
    }

    string Words(PressBinding binding, IReadOnlyDictionary<string, DeckAction> actions, IReadOnlyList<DeckDialAction> dials)
    {
        var slide = binding.Parameter(TouchPresses.SlideParameter);
        if (slide == TouchPresses.SlideDial)
            return dials.FirstOrDefault(d => d.Id == binding.ActionId)?.Name ?? l.NotHere;
        var name = actions.GetValueOrDefault(binding.ActionId) is { } action ? Presses.DescriptionOf(action, binding) : l.NotHere;
        var side = binding.Place is "left" or "right";
        return slide switch
        {
            TouchPresses.SlideMore => $"{(side ? "↑" : "→")} {name}",
            TouchPresses.SlideLess => $"{(side ? "↓" : "←")} {name}",
            _ => name
        };
    }

    string EdgeName(TouchEdge edge) => edge switch
    {
        TouchEdge.Left => l.LeftEdge,
        TouchEdge.Right => l.RightEdge,
        TouchEdge.Top => l.TopEdge,
        _ => l.BottomEdge
    };

    string CornerName(TouchCorner corner) => corner switch
    {
        TouchCorner.TopLeft => l.TopLeft,
        TouchCorner.TopRight => l.TopRight,
        TouchCorner.BottomLeft => l.BottomLeft,
        _ => l.BottomRight
    };
}
