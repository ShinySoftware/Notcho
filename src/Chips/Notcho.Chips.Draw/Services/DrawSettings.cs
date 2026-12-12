using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>How long what's drawn stays on the screen.</summary>
public enum DrawKeep
{
    /// <summary>Until the tool's key is let go (or drawing started from the notch is stopped): a pointer, not a note.</summary>
    UntilReleased,
    /// <summary>Until it's cleared: the clear key, the notch's Clear, or Esc once drawing has stopped.</summary>
    UntilCleared
}

/// <summary>
/// One drawing tool: what it draws, in what colour and line, the key held to draw with it, how long what it draws stays,
/// and whether it's on (in the tab, its key watched). There can be several of a kind (a red arrow and a blue one, each
/// with its own key).
/// </summary>
/// <param name="Id">Never changes: the tool's key owner is named by it. The four first tools' ids are their kinds'.</param>
/// <param name="Key">A <see cref="KeyBinding"/> name, or empty for none.</param>
public sealed record DrawToolEntry(string Id, DrawTool Type, Color Colour, double Width, string Key, DrawKeep Keep, bool On)
{
    /// <summary>The tools every Notcho starts with, off until they're turned on: Draw, Circle, Arrow and Rectangle.</summary>
    public static readonly IReadOnlyList<DrawToolEntry> Defaults =
    [
        .. new[] { DrawTool.Pen, DrawTool.Circle, DrawTool.Arrow, DrawTool.Rectangle }
            .Select(t => new DrawToolEntry(t.ToString().ToLowerInvariant(), t, DrawStyle.Default.Colour, DrawStyle.Default.Width, "", DrawKeep.UntilReleased, false))
    ];

    /// <summary>One of the four first tools, which can be turned off but not removed.</summary>
    public bool IsDefault => Defaults.Any(d => d.Id == this.Id);

    /// <summary>
    /// A spotlight, magnifier or laser: it follows the pointer while it's on and leaves nothing behind, so how long its
    /// drawings stay doesn't apply (it's stored as <see cref="DrawKeep.UntilReleased"/>), and <see cref="Width"/> is its
    /// one size (<see cref="PointerTools.Size"/>).
    /// </summary>
    public bool FollowsPointer => this.Type.FollowsPointer();

    public DrawStyle Style => new DrawStyle(this.Colour, this.Width).Clamped(this.Type);

    /// <summary>As stored: id, kind, colour, width, key, how long it stays and on, between bars (none of them ever holds one).</summary>
    public string Format() => String.Join('|', this.Id, this.Type, this.Colour.ToArgbHex(), this.Width.ToString(CultureInfo.InvariantCulture), this.Key, this.Keep, this.On ? "1" : "0");

    /// <summary>A stored tool, or null when it can't be read (it's left out rather than breaking the rest).</summary>
    public static DrawToolEntry? Parse(string text)
    {
        var parts = text.Split('|');
        if (parts.Length != 7 || parts[0].Length == 0 || !Enum.TryParse<DrawTool>(parts[1], out var type) || !NotchFill.TryColor(parts[2], out var colour)
            || !Double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) || !Enum.TryParse<DrawKeep>(parts[5], out var keep))
            return null;
        return new DrawToolEntry(parts[0], type, colour, width, parts[4], keep, parts[6] == "1");
    }
}

/// <summary>Draw's settings: the drawing tools (each with its own colour, line, key and how long its drawings stay), and Clear with its one key.</summary>
public sealed class DrawSettings : ChipSettings
{
    /// <summary>The drawing tools, as <see cref="DrawToolEntry.Format"/> writes them; unset, the four first ones, all off.</summary>
    public string[] DrawTools
    {
        get => this.List(nameof(this.DrawTools)) ?? [.. DrawToolEntry.Defaults.Select(t => t.Format())];
        set => this.Set(nameof(this.DrawTools), value);
    }

    /// <summary>Clear is in the tab and its key watched. Off until it's turned on.</summary>
    public bool DrawClearOn
    {
        get => this.Bool(nameof(this.DrawClearOn), false);
        set => this.Set(nameof(this.DrawClearOn), value);
    }

    /// <summary>The key pressed to take away everything drawn; empty when there's none. There's only ever one.</summary>
    public string DrawClearKey
    {
        get => this.Text(nameof(this.DrawClearKey)) ?? "";
        set => this.Set(nameof(this.DrawClearKey), value);
    }

    /// <summary>
    /// Keys and clicks are shown on the screen (a pill with each shortcut pressed, a ring at each click), for demos and
    /// recordings. Off until it's turned on; not a tool, so it has no key.
    /// </summary>
    public bool DrawShowInput
    {
        get => this.Bool(nameof(this.DrawShowInput), false);
        set => this.Set(nameof(this.DrawShowInput), value);
    }

    /// <summary>
    /// The drawing tools, in the tab's order. The four first ones are always there, as they can't be removed: one missing
    /// (a setting that couldn't be read) is put back, off, where it belongs.
    /// </summary>
    public IReadOnlyList<DrawToolEntry> Tools
    {
        get
        {
            var stored = this.DrawTools.Select(DrawToolEntry.Parse).OfType<DrawToolEntry>().DistinctBy(t => t.Id).ToList();
            var defaults = DrawToolEntry.Defaults.Select(d => stored.FirstOrDefault(t => t.Id == d.Id) ?? d);
            return [.. defaults, .. stored.Where(t => !t.IsDefault)];
        }
        set => this.DrawTools = [.. value.Select(t => t.Format())];
    }
}
