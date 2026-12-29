namespace Notcho.Services;

/// <summary>
/// A lower third (On air's banner low on the main display, over every app and in shares) as another feature puts words on
/// it: Presentation shows a question from the audience there. Registered by On air, so a feature that wants one takes
/// <c>IEnumerable&lt;ILowerThird&gt;</c> and goes without when there's none; it never references On air. Only ever from a
/// press; whether it's up is never a setting.
/// </summary>
public interface ILowerThird
{
    /// <summary>This computer can put a lower third over its apps.</summary>
    bool IsAvailable { get; }

    /// <summary>A lower third is up, whoever's words are on it.</summary>
    bool IsShowing { get; }

    /// <summary>
    /// Puts the lower third up with these words, in place of whatever it showed: <paramref name="title"/> large, wrapping
    /// to a few lines if it must, and <paramref name="line"/> under it. On air's own name and title in Settings are left
    /// as they are, and come back the next time it's put up from On air.
    /// </summary>
    void Show(string title, string line);

    /// <summary>Takes the lower third down, whoever put it up.</summary>
    void Hide();

    /// <summary>The lower third came or went, or what it says changed. On the main thread.</summary>
    event EventHandler? Changed;
}
