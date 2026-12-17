using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The teleprompter screen's page: the script large on black, filling the display, turned the way the glass needs it.
/// It follows the notch's place as a share of the script, as phones do; while no tab shows, it measures the script
/// itself.
/// </summary>
sealed class PrompterScreenPage : ContentPage
{
    readonly PrompterScriptView script;

    public PrompterScreenPage(TeleprompterService prompter, PrompterSettings settings, Size room)
    {
        this.Room = room;
        this.BackgroundColor = Colors.Black;
        this.Padding = 0;
        this.SafeAreaEdges = SafeAreaEdges.None;

        var width = Math.Max(200, room.Width * 0.84);
        this.script = new PrompterScriptView(prompter, settings, new PrompterLook(width, room.Height, settings.TeleprompterScreenFontSize, Colors.Black, Leads: false))
        {
            WidthRequest = width,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        var root = new Grid { BackgroundColor = Colors.Black, Children = { this.script } };
        this.Content = root;
        // Mirrored, upside down or both, about the middle: a teleprompter's glass shows the screen turned over.
        var flip = settings.TeleprompterScreenFlip;
        var horizontal = flip is PrompterFlip.Horizontal or PrompterFlip.Both;
        var vertical = flip is PrompterFlip.Vertical or PrompterFlip.Both;
        if (horizontal || vertical)
            root.SizeChanged += (_, _) => Ui.Platform.Flip(root, horizontal, vertical);

        var hide = settings.TeleprompterHideFromShare;
        this.Loaded += (_, _) => Ui.Platform.HideFromCapture(this.script, hide);
    }

    /// <summary>The display's size it was laid out for: drawn again when it's another.</summary>
    public Size Room { get; }

    public void ShowWord() => this.script.ShowWord();

    public void Scroll() => this.script.Scroll();

    /// <summary>Started, paused, or a voice heard or not: back in step with the place.</summary>
    public void ShowState() => this.script.Scroll();
}
