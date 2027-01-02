using Notcho.Deck;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Chips;

/// <summary>
/// Quick edits: a key with files picked in the Finder or Explorer offers what Notcho can do to them, at the pointer. Through
/// the head's <see cref="Platform.IFileSelection"/>: a Mac and Windows; none on Linux, whose file managers don't say what's
/// picked in them.
/// </summary>
public sealed class QuickEditsChip : NotchoChip
{
    public override string Id => "quickedits";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Services.AddSingleton<QuickEditsService>();
        chip.SettingsPage<QuickEditsPage>();
        chip.DeckActions<QuickEditsDeckActions>();
    }
}

/// <summary>Quick edits' key: offer what can be done to the files picked. Its id is saved in deck layouts and key bindings: never renamed.</summary>
sealed class QuickEditsDeckActions(QuickEditsService edits, QuickEditsChipLocalized l) : IDeckActionSource
{
    public string Name => l.QuickEdits;

    public int Order => 47;

    public event EventHandler? Changed { add { } remove { } }

    public IEnumerable<DeckAction> Actions =>
    [
        new DeckAction
        {
            Id = QuickEditsService.OfferId, Name = l.Offer, Group = l.QuickEdits, Look = DeckKit.Look("edit", null, DeckKit.Orange),
            Available = () => edits.IsSupported,
            Run = (_, ct) => edits.OfferAsync("key", ct),
            Describe = _ => l.Offer
        }
    ];

    public IEnumerable<DeckDialAction> Dials => [];
}
