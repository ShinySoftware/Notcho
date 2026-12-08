namespace Notcho.Deck.Pages.Prompter;

/// <summary>
/// Which of the Prompter page's modes shows: Slides when a show starts, Script again when it ends, unless the person
/// picked Slides by hand during the show; whatever they pick otherwise stays. Only modes the computer shows can show.
/// </summary>
public sealed class ModeChooser
{
    PrompterPage.Mode? current;
    bool keptSlides;

    /// <summary>The mode to draw, of the ones that can show (the first of them when the chosen one can't).</summary>
    public PrompterPage.Mode Current(IReadOnlyList<PrompterPage.Mode> modes)
        => this.current is { } chosen && modes.Contains(chosen) ? chosen : modes[0];

    /// <summary>Picked by hand on the switch.</summary>
    public void Pick(PrompterPage.Mode mode)
    {
        this.current = mode;
        this.keptSlides = mode == PrompterPage.Mode.Slides;
    }

    public void ShowStarted()
    {
        this.current = PrompterPage.Mode.Slides;
        this.keptSlides = false;
    }

    public void ShowEnded()
    {
        if (!this.keptSlides)
            this.current = PrompterPage.Mode.Script;
    }
}
