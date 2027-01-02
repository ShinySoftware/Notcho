namespace Notcho.Platform;

/// <summary>
/// The text picked in the app in front, read through the system's accessibility (never by copying it, so the clipboard
/// and the app are left alone): what a rewrite works on (<c>translation.rewrite</c>). A Mac's is the focused control's
/// <c>AXSelectedText</c>, which needs Accessibility, as Notcho's keys do; Windows' the focused element's UI Automation
/// TextPattern selection; Linux's the focused object's AT-SPI Text selection.
/// </summary>
public interface ISelectedText
{
    /// <summary>The head can read the selection at all.</summary>
    bool IsSupported { get; }

    /// <summary>The system lets Notcho read other apps' controls now.</summary>
    bool IsTrusted { get; }

    /// <summary>The text picked now, or null when nothing is, it's a password field, or it can't be read.</summary>
    Task<string?> ReadAsync(CancellationToken cancellationToken);
}
