namespace Notcho.Services;

/// <summary>The languages Notcho is translated into, for chips as well as Settings (see AppLanguage in Core).</summary>
public static class Languages
{
    /// <summary>Each language by its code, named in itself: someone who can't read the current one can still find theirs.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Supported =
    [
        ("en", "English"),
        ("fr", "Français"),
        ("es", "Español")
    ];
}
