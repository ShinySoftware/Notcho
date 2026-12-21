using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// The Converter: images, documents and movies dragged onto it, converted, their details edited. A target for files dragged
/// over the notch, and while its tab shows, it takes every drop itself.
/// </summary>
public sealed class ConverterChip : NotchoChip
{
    public override string Id => "converter";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(ConvertLibrary.ChipId);
        chip.Requires(TrayLibrary.ChipId);
        chip.Services.AddConverterChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<ConverterTab>(t =>
        {
            t.Id = "Converter";
            t.Symbol = "arrow.triangle.2.circlepath";
            t.Name = sp => sp.GetRequiredService<ConverterChipLocalized>().Converter;
            t.Keywords = sp => sp.GetRequiredService<ConverterChipLocalized>().ConverterKeywords;
            t.About = sp => sp.GetRequiredService<ConverterChipLocalized>().ConverterAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 2;
            // Files are dropped on the notch: not a desktop widget.
            t.CanBeWidget = false;
        });
        chip.Notch<ConverterNotch>();
        chip.DropTarget<ConvertDropTarget>();
    }
}

/// <summary>
/// A movie's progress, a few times a second: the open tab moves its bar and time left in place rather than being built
/// again. Anything else about the files builds it again.
/// </summary>
sealed class ConverterNotch(ConverterService converter) : NotchBehaviour
{
    public override void Attach(INotch notch) => this.On(h => converter.Changed += h, h => converter.Changed -= h, () =>
    {
        if (notch.IsShowing("Converter") && notch.Body is ConverterTab open && open.Shape == ConverterTab.ShapeOf(converter))
        {
            open.ShowProgress();
            return;
        }
        notch.Rebuild("Converter");
    });
}

/// <summary>Into the Converter: offered while files are dragged over the notch, and every drop's while its tab shows.</summary>
sealed class ConvertDropTarget(ConverterService converter, ConverterChipLocalized l) : IFileDropTarget
{
    public string Id => "convert";
    public int Order => 1;
    public string Symbol => "arrow.triangle.2.circlepath";
    public Color Tint => Ui.Purple;
    public string Title => l.Convert;
    public string Detail => l.ConvertDetail;
    public string? TakesDropsOn => "Converter";
    public bool Offers(IReadOnlyList<string> paths) => true;

    public void Drop(IReadOnlyList<string> paths, INotch notch)
    {
        converter.Add(paths);
        notch.Open("Converter");
    }
}
