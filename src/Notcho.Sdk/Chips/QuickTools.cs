using System.Diagnostics.CodeAnalysis;

namespace Notcho.Chips;

/// <summary>Where a quick tool shows, as Settings ▸ Notch picks it for each.</summary>
[Flags]
public enum QuickToolPlace
{
    Off = 0,

    /// <summary>In the bar under every tab, beside the volume and brightness.</summary>
    Bar = 1,

    /// <summary>On the closed notch's left wing, while it opens on a click.</summary>
    Notch = 2
}

/// <summary>
/// A button a chip offers for the bar under every tab and the closed notch: take a screenshot, draw with a pen. It shows only
/// where the person put it in Settings ▸ Notch.
/// </summary>
/// <param name="Id">
/// <c>&lt;source&gt;.&lt;what&gt;</c>, unique and never renamed: it's saved in the person's settings (<c>capture.area</c>,
/// <c>draw.pen</c>).
/// </param>
/// <param name="Name">What it does, in Settings and as the button's hint.</param>
/// <param name="Run">
/// What a press does. Its argument folds the panel away first, for a tool that wants the screen clear (a screenshot); from
/// the closed notch it does nothing.
/// </param>
public sealed record QuickTool(string Id, string Name, string Symbol, Color Tint, Action<Action> Run)
{
    /// <summary>It's going now (the pen drawing, a recording): the button is lit, and a press stops it.</summary>
    public bool IsOn { get; init; }
}

/// <summary>
/// A chip's quick tools (see <see cref="QuickTool"/>). Registered with <c>chip.QuickTools&lt;T&gt;()</c>; Core lists every
/// source's in Settings ▸ Notch and shows those picked, knowing none of the chips.
/// </summary>
public interface IQuickToolSource
{
    /// <summary>Lower case, unique, never renamed: the chip's id, and the start of each of its tools' ids.</summary>
    string Id { get; }

    /// <summary>Its tools' heading in Settings ▸ Notch ("Capture", "Draw").</summary>
    string Name { get; }

    /// <summary>Where its tools come, in Settings and along the bar: lower first.</summary>
    int Order => 100;

    /// <summary>The tools it has now: only those the head can do, and as they are (one lit while it's going).</summary>
    IReadOnlyList<QuickTool> Tools { get; }

    /// <summary>A tool came or went, or one was lit or put out. On the main thread.</summary>
    event EventHandler? Changed;
}

public static class QuickToolsChipBuilderExtensions
{
    /// <summary>Buttons this chip offers for the bar under every tab and the closed notch (see <see cref="IQuickToolSource"/>).</summary>
    public static ChipBuilder QuickTools<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, IQuickToolSource
    {
        chip.Services.AddSingleton<IQuickToolSource, T>();
        return chip;
    }
}
