namespace Notcho.Services;

/// <summary>
/// What an audience may send from its phones: a fixed set, so nothing typed ever reaches the screen. Stored and sent by
/// name in lower case (<c>heart</c>): never renamed.
/// </summary>
public enum AudienceReaction
{
    Heart,
    Clap,
    Laugh,
    Wow,
    ThumbsUp,
    Party
}

/// <summary>The reactions' pictures and names on the wire.</summary>
public static class AudienceReactions
{
    public static readonly IReadOnlyList<AudienceReaction> All = Enum.GetValues<AudienceReaction>();

    /// <summary>The emoji drawn for a reaction, on the screen and on the phone's button.</summary>
    public static string Glyph(this AudienceReaction reaction) => reaction switch
    {
        AudienceReaction.Heart => "\u2764\uFE0F",
        AudienceReaction.Clap => "\U0001F44F",
        AudienceReaction.Laugh => "\U0001F602",
        AudienceReaction.Wow => "\U0001F62E",
        AudienceReaction.ThumbsUp => "\U0001F44D",
        _ => "\U0001F389"
    };

    /// <summary>A reaction's name on the wire: <c>heart</c>, <c>thumbsup</c>.</summary>
    public static string Wire(this AudienceReaction reaction) => reaction.ToString().ToLowerInvariant();

    /// <summary>A reaction from its name on the wire; null for anything else.</summary>
    public static AudienceReaction? FromWire(string? name)
        => All.Cast<AudienceReaction?>().FirstOrDefault(r => String.Equals(r!.Value.Wire(), name, StringComparison.Ordinal));
}

/// <summary>
/// Something that floats the audience's reactions up the screen (Draw's overlay), so the feature hearing them (the
/// Presentation chip's audience view) needs no reference to it. Taken as <c>IEnumerable&lt;IReactionPlayer&gt;</c> and gone
/// without where there's none.
/// </summary>
public interface IReactionPlayer
{
    /// <summary>This head can show them.</summary>
    bool CanPlay { get; }

    /// <summary>One reaction, floating up the display named (the slide show's), or the main one for null. Any thread.</summary>
    void Play(AudienceReaction reaction, string? displayId);
}
