using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The script, scrolling right under the camera and fading out at the edges, over a bar of controls. The bar
/// has presentation mode's switch too, so a talk can start from here; its profile is edited on the Deck tab.
/// </summary>
/// <remarks>
/// A click on the script puts the reader on the word clicked and lets the panel take the keyboard, so the keys while
/// reading work (<see cref="PrompterKeys"/>) until another app is clicked or Esc. The notch never takes it otherwise.
/// </remarks>
sealed class PrompterTab : VerticalStackLayout, IShownView
{
    /// <summary>The shortest the script's window gets while the panel's edge is dragged: a line or so.</summary>
    const double MinViewport = 40;

    readonly TeleprompterService prompter;
    readonly PrompterSettings settings;
    readonly PrompterTabLocalized l;
    readonly PrompterScriptView script;
    readonly Label? page;
    readonly BoxView? speaking;
    bool typing;

    public PrompterTab(TeleprompterService prompter, PrompterSettings settings, PrompterScreens screens, IPresentationMode presentation, Action openSettings, PrompterTabLocalized l)
    {
        this.prompter = prompter;
        this.settings = settings;
        this.l = l;
        this.Spacing = 10;

        this.script = new PrompterScriptView(prompter, settings, new PrompterLook(prompter.Width - Ui.PanelPadding - 8, prompter.Height, prompter.FontSize, Ui.OpenFill.At(0.5), Leads: true));
        this.script.Tapped += (_, _) => this.TakeKeys();
        this.Children.Add(this.script);

        // Dragging the panel's edge resizes the script's window as it goes; letting go keeps the new height, and the tab
        // is built again at it.
        var ownHeight = prompter.Height;
        SizedTab.Attach(this, by => this.script.Resize(Math.Max(MinViewport, ownHeight + by)));

        var speed = Ui.Label(this.SpeedText(prompter.Speed), 10, bold: true, color: Ui.Secondary, width: 54);
        speed.HorizontalTextAlignment = TextAlignment.Center;
        speed.VerticalOptions = LayoutOptions.Center;
        void ChangeSpeed(double delta)
        {
            // The speed isn't worth a rebuild: the label is updated here, in place.
            prompter.ChangeSpeed(delta);
            speed.Text = this.SpeedText(prompter.Speed);
        }

        var transport = new HorizontalStackLayout { Spacing = 6, Children = { this.PlayButton() } };
        // Where there's a recognizer: the way play moves the script, a press to the next.
        if (prompter.CanListen)
            transport.Children.Add(this.GuidanceButton());
        // Voice-activated: lit while a voice is heard, which is while the script scrolls.
        if (prompter.Guidance == PrompterGuidance.Voice && prompter.IsListening)
        {
            this.speaking = new BoxView { WidthRequest = 8, HeightRequest = 8, CornerRadius = 4, VerticalOptions = LayoutOptions.Center };
            this.ShowSpeaking();
            transport.Children.Add(this.speaking);
        }

        var left = new HorizontalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.SymbolButton("backward.end.fill", prompter.Restart, 13, Ui.Secondary, l.Restart),
                Ui.SymbolButton("chevron.up", () => prompter.Nudge(-40), 13, Ui.Secondary, l.Back),
                Ui.SymbolButton("chevron.down", () => prompter.Nudge(40), 13, Ui.Secondary, l.Forward),
                this.PresentButton(presentation)
            }
        };
        // A script in pages says which page it's on.
        if (prompter.Follower.PageStarts.Count > 1)
        {
            this.page = Ui.Label("", 10, bold: true, color: Ui.Secondary);
            this.page.VerticalOptions = LayoutOptions.Center;
            this.page.Margin = new Thickness(6, 0, 0, 0);
            left.Children.Add(this.page);
        }

        var right = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.SymbolButton("tortoise.fill", () => ChangeSpeed(-4), 13, Ui.Secondary, l.Slower),
                speed,
                Ui.SymbolButton("hare.fill", () => ChangeSpeed(4), 13, Ui.Secondary, l.Faster),
                Ui.SymbolButton("textformat.size.smaller", () => prompter.ChangeFontSize(-2), 13, Ui.Secondary, l.SmallerText),
                Ui.SymbolButton("textformat.size.larger", () => prompter.ChangeFontSize(2), 13, Ui.Secondary, l.LargerText)
            }
        };
        // The teleprompter screen, on a head that can cover a display.
        if (screens.IsAvailable)
        {
            var on = screens.IsOn;
            right.Children.Add(Ui.SymbolButton("display", screens.Toggle, 13, on ? Colors.Black : Ui.Secondary, on ? l.HideScreen : l.ShowScreen, on ? Ui.Orange : null));
        }
        right.Children.Add(Ui.SymbolButton("square.and.pencil", openSettings, 13, Ui.Secondary, l.EditScript));

        var bar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { left.At(column: 0), transport.At(column: 1), right.At(column: 2) }
        };
        if (prompter.CanFollowVoice && Dictation.Problem(prompter.Speech) is { } speechProblem)
        {
            this.Children.Add(speechProblem);
        }
        else if (prompter.ListenProblem is { } problem)
        {
            var caption = Ui.Caption(problem, Ui.Orange);
            caption.HorizontalTextAlignment = TextAlignment.Center;
            this.Children.Add(caption);
        }
        this.Children.Add(Ui.Card(bar, new Thickness(6, 4)));
        this.ShowPage();

        // The keys while reading reach the tab only once a click on the script has let the panel take the keyboard.
        Ui.Platform.TrackKeys(this, this.OnKey);
        this.Loaded += (_, _) => Ui.Platform.HideFromCapture(this, settings.TeleprompterHideFromShare);
        this.Unloaded += (_, _) =>
        {
            this.script.Release();
            this.LetGoOfKeys();
            Ui.Platform.HideFromCapture(this, false);
        };
    }

    /// <summary>
    /// Play and pause. In a voice mode it's the microphone: red while listening, which is when the script moves.
    /// </summary>
    Border PlayButton()
    {
        var prompter = this.prompter;
        if (prompter.Guidance == PrompterGuidance.Scroll)
        {
            var running = prompter.IsRunning;
            return Ui.SymbolButton(running ? "pause.fill" : "play.fill", prompter.Toggle, 16, Colors.Black, running ? this.l.Pause : this.l.Play, Ui.Text, new Thickness(14, 6));
        }
        var listening = prompter.IsListening;
        return Ui.SymbolButton(
            listening ? "pause.fill" : "mic.fill",
            prompter.Toggle,
            15,
            Colors.White,
            listening ? this.l.StopFollowingVoice : this.l.FollowVoice,
            listening ? Ui.Red : Ui.Raised,
            new Thickness(14, 6));
    }

    /// <summary>The way play moves the script, shown by its symbol; a press picks the next (Settings has the three by name).</summary>
    Border GuidanceButton()
    {
        var guidance = this.prompter.Guidance;
        var (symbol, hint) = guidance switch
        {
            PrompterGuidance.Words => ("text.alignleft", this.l.GuidanceWords),
            PrompterGuidance.Voice => ("waveform", this.l.GuidanceVoice),
            _ => ("timer", this.l.GuidanceScroll)
        };
        var next = (PrompterGuidance)(((int)guidance + 1) % 3);
        var button = Ui.SymbolButton(symbol, () => this.settings.TeleprompterGuidance = next, 13, Ui.Secondary, hint, Ui.Raised, new Thickness(10, 6));
        ToolTipProperties.SetText(button, hint);
        return button;
    }

    /// <summary>
    /// Presentation mode on or off, filled while it's on. Its tooltip says what the profile does, since the
    /// profile itself is on the Deck tab.
    /// </summary>
    Border PresentButton(IPresentationMode presentation)
    {
        var on = presentation.IsOn;
        var hint = on ? this.l.StopPresenting : this.l.StartPresentingFormat(presentation.Summary);
        var button = Ui.SymbolButton("play.rectangle.fill", presentation.Toggle, 13, on ? Colors.Black : Ui.Orange, hint, on ? Ui.Orange : null);
        button.Margin = new Thickness(4, 0, 0, 0);
        ToolTipProperties.SetText(button, hint);
        return button;
    }

    /// <summary>Clicked: the panel takes the keyboard until another app is clicked, so the keys while reading reach it.</summary>
    void TakeKeys()
    {
        if (this.typing)
            return;
        this.typing = true;
        Ui.Platform.AllowTyping(this, true, this.LetGoOfKeys);
    }

    void LetGoOfKeys()
    {
        if (!this.typing)
            return;
        this.typing = false;
        Ui.Platform.AllowTyping(this, false);
    }

    bool OnKey(string key)
    {
        var move = PrompterKeys.Move(key);
        if (move == PrompterMove.None)
            return false;
        // Esc stops, and gives the keyboard back to the app that had it.
        if (move == PrompterMove.Stop)
            this.LetGoOfKeys();
        this.prompter.Move(move);
        return true;
    }

    void ShowPage()
    {
        if (this.page == null)
            return;
        var (page, count) = this.prompter.Pages;
        this.page.Text = $"{page + 1}/{count}";
    }

    void ShowSpeaking()
    {
        if (this.speaking != null)
            this.speaking.Color = this.prompter.IsSpeaking ? Ui.Green : Ui.Secondary.WithAlpha(0.4f);
    }

    /// <summary>Voice-activated: the dot lit or not, in place.</summary>
    public void SpeakingChanged() => this.ShowSpeaking();

    /// <summary>The reader moved on a word: drawn, and scrolled to.</summary>
    public void ShowWord()
    {
        this.script.ShowWord();
        this.ShowPage();
    }

    string SpeedText(double speed) => this.l.SpeedFormat(speed.ToString("0"));

    /// <summary>Follows the teleprompter's place. Called on every frame.</summary>
    public void Scroll()
    {
        this.script.Scroll();
        this.ShowPage();
    }

    /// <summary>A fresh teleprompter starts at the top: back to where the script is, once it's laid out.</summary>
    public void Shown() => this.Scroll();
}
