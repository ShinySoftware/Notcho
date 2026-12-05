namespace Notcho.Services;

/// <summary>A chip across the top of a tab, picking what it shows (a feed, a network, an account): its key and its name.</summary>
public sealed record FeedChip(string Key, string Name);
