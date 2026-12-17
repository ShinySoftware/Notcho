using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

sealed class PrompterPage : ChipSettingsPage
{
    readonly PrompterSettings settings;
    readonly TeleprompterService prompter;
    readonly PrompterScreens screens;
    readonly IFileDialogs? dialogs;
    readonly ISlideShows? slides;
    readonly ILogger logger;
    readonly PrompterPageLocalized l;
    SettingsPageHost page = null!;

    public PrompterPage(PrompterSettings settings, TeleprompterService prompter, PrompterScreens screens, ILogger<PrompterPage> logger, Notcho.Pages.PrompterPageLocalized l, IFileDialogs? dialogs = null, ISlideShows? slides = null)
    {
        this.settings = settings;
        this.prompter = prompter;
        this.screens = screens;
        this.dialogs = dialogs;
        this.slides = slides;
        this.logger = logger;
        this.l = l;
    }

    public override string Id => "Teleprompter";
    public override string Title => this.l.Prompter;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Presenting;
    public override int Order => 20;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.ScriptSection());
        sections.Add(this.LookSection());
        sections.Add(this.MovingSection());
        if (this.screens.IsAvailable)
            sections.Add(this.ScreenSection());
    }

    /// <summary>The script's form: what's typed is saved by Save, never as it's typed (each save rebuilds an open teleprompter).</summary>
    static readonly SettingsForm form = new();

    TableSection ScriptSection()
    {
        var settings = this.settings;
        var section = Section(this.l.Prompter, this.l.ScriptFooter);

        form.Begin();
        form.Field("script", settings.TeleprompterScript, text => settings.TeleprompterScript = text, trim: false);
        var script = new Editor
        {
            Text = form.Value("script", settings.TeleprompterScript),
            HeightRequest = 200,
            FontSize = 14,
            TextColor = Ui.Text,
            BackgroundColor = Ui.Surface,
            AutoSize = EditorAutoSizeOption.Disabled
        };
        script.TextChanged += (_, _) => form.Typed("script", script.Text ?? "");

        section.Cells.Add(new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(12, 10), Content = script } });
        form.AddSaveRow(section, this.page.RebuildPage);

        // Getting a script in and out: a text file, or a deck's notes, put in the box above for Save.
        if (this.dialogs != null)
        {
            var chips = new List<View>
            {
                Chip(this.l.OpenScript, () => _ = this.OpenAsync(), symbol: "folder"),
                Chip(this.l.SaveScript, () => _ = this.SaveAsync(), symbol: "tray.and.arrow.down")
            };
            if (this.slides != null)
                chips.Add(Chip(this.l.ImportNotes, () => _ = this.ImportAsync(), symbol: "doc.text"));
            section.Cells.Add(new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(12, 6, 12, 10), Content = ChipRows(chips) } });
        }
        return section;
    }

    TableSection LookSection()
    {
        var settings = this.settings;
        var section = Section(this.l.Look, this.Hides ? this.l.HideFooter : null);
        section.Cells.Add(StepperCell(this.l.TextSize, "textformat.size", Ui.Orange, settings.TeleprompterFontSize, 12, 48, 2, "pt", v => settings.TeleprompterFontSize = v));
        section.Cells.Add(ChoiceCell(this.l.Font, "textformat.size", Ui.Purple, [(PrompterFont.Sans, this.l.FontSans), (PrompterFont.Serif, this.l.FontSerif), (PrompterFont.Mono, this.l.FontMono)],
            settings.TeleprompterFont, v => settings.TeleprompterFont = v));
        section.Cells.Add(ChoiceCell(this.l.Highlight, "paintpalette.fill", Ui.Yellow,
            [
                (PrompterHighlight.Yellow, this.l.Yellow), (PrompterHighlight.White, this.l.White), (PrompterHighlight.Green, this.l.Green),
                (PrompterHighlight.Blue, this.l.Blue), (PrompterHighlight.Pink, this.l.Pink), (PrompterHighlight.Orange, this.l.Orange)
            ],
            settings.TeleprompterHighlight, v => settings.TeleprompterHighlight = v));
        section.Cells.Add(StepperCell(this.l.Width, "arrow.left.and.right.square", Ui.Teal, settings.TeleprompterWidth, PrompterSettings.MinTeleprompterWidth, PrompterSettings.MaxTeleprompterWidth, 40, "pt", v => settings.TeleprompterWidth = v));
        section.Cells.Add(StepperCell(this.l.Height, "arrow.up.and.down.square", Ui.Indigo, settings.TeleprompterHeight, PrompterSettings.MinTeleprompterHeight, PrompterSettings.MaxTeleprompterHeight, 20, "pt", v => settings.TeleprompterHeight = v));
        if (this.Hides)
            section.Cells.Add(Switch(this.l.HideFromShare, "eye.slash", Ui.Pink, settings.TeleprompterHideFromShare, v => settings.TeleprompterHideFromShare = v));
        return section;
    }

    /// <summary>This head can keep a window out of screen shares.</summary>
    bool Hides => Ui.Platform.CanHideFromCapture;

    TableSection MovingSection()
    {
        var settings = this.settings;
        var section = Section(this.l.Moving, this.prompter.CanListen ? this.l.MovingFooter : this.l.KeysFooter);
        // Only where there's a recognizer to follow with (Linux has no OS speech engine).
        if (this.prompter.CanListen)
            section.Cells.Add(ChoiceCell(this.l.Guidance, "mic.fill", Ui.Red,
                [(PrompterGuidance.Scroll, this.l.GuidanceScroll), (PrompterGuidance.Words, this.l.GuidanceWords), (PrompterGuidance.Voice, this.l.GuidanceVoice)],
                settings.TeleprompterGuidance, v => settings.TeleprompterGuidance = v));
        section.Cells.Add(StepperCell(this.l.Speed, "speedometer", Ui.Green, settings.TeleprompterSpeed, 5, 200, 4, "pt/s", v => settings.TeleprompterSpeed = v));
        return section;
    }

    TableSection ScreenSection()
    {
        var settings = this.settings;
        var screens = this.screens;
        var section = Section(this.l.Screen, this.l.ScreenFooter);
        var displays = screens.Displays;
        // Picked, or automatic (null): the first display that isn't built in.
        var choices = new List<(string Id, string Name)> { ("", this.l.Automatic) };
        choices.AddRange(displays.Select(d => (d.Id, d.Name)));
        var picked = displays.Any(d => d.Id == settings.TeleprompterScreenDisplay) ? settings.TeleprompterScreenDisplay! : "";
        section.Cells.Add(ChoiceCell(this.l.Display, "display", Ui.Blue, choices, picked, id => settings.TeleprompterScreenDisplay = id.Length == 0 ? null : id));
        section.Cells.Add(ChoiceCell(this.l.Flip, "arrow.left.and.right", Ui.Teal,
            [(PrompterFlip.None, this.l.FlipNone), (PrompterFlip.Horizontal, this.l.FlipHorizontal), (PrompterFlip.Vertical, this.l.FlipVertical), (PrompterFlip.Both, this.l.FlipBoth)],
            settings.TeleprompterScreenFlip, v => settings.TeleprompterScreenFlip = v));
        section.Cells.Add(StepperCell(this.l.ScreenTextSize, "textformat.size", Ui.Orange, settings.TeleprompterScreenFontSize, PrompterSettings.MinScreenFontSize, PrompterSettings.MaxScreenFontSize, 8, "pt", v => settings.TeleprompterScreenFontSize = v));
        section.Cells.Add(Button(screens.IsOn ? this.l.HideScreen : this.l.ShowScreen, () =>
        {
            screens.Toggle();
            this.page.RebuildPage();
        }));
        return section;
    }

    /// <summary>A text file into the box, to be saved with Save.</summary>
    async Task OpenAsync()
    {
        var path = await this.dialogs!.PickFileAsync(this.l.OpenScript, PrompterFiles.ScriptExtensions);
        if (path == null)
            return;
        try
        {
            var text = await File.ReadAllTextAsync(path);
            this.Fill(PrompterFiles.FromFile(text));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't open a teleprompter script");
            this.page.Toast(this.l.CouldntOpen, SettingsToastKind.Error);
        }
    }

    /// <summary>What's in the box (saved or not) to a text file.</summary>
    async Task SaveAsync()
    {
        var path = await this.dialogs!.SaveAsync(this.l.SaveScript, this.l.ScriptFileName);
        if (path == null)
            return;
        try
        {
            await File.WriteAllTextAsync(path, form.Value("script", this.settings.TeleprompterScript));
            this.page.Toast(this.l.Saved, SettingsToastKind.Success);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't save a teleprompter script");
            this.page.Toast(this.l.CouldntSave, SettingsToastKind.Error);
        }
    }

    /// <summary>A deck's notes into the box, a page a slide, to be saved with Save.</summary>
    async Task ImportAsync()
    {
        var path = await this.dialogs!.PickFileAsync(this.l.ImportNotes, PrompterFiles.DeckExtensions);
        if (path == null)
            return;
        var notes = await this.slides!.ReadNotesAsync(path);
        var script = notes == null ? null : PrompterFiles.FromNotes(notes);
        if (script == null)
        {
            this.page.Toast(this.l.CouldntOpen, SettingsToastKind.Error);
            return;
        }
        if (script.Length == 0)
        {
            this.page.Toast(this.l.NoNotes, SettingsToastKind.Error);
            return;
        }
        this.page.Dispatcher.Dispatch(() =>
        {
            this.Fill(script);
            this.page.Toast(this.l.NotesImportedFormat(notes!.Count(n => n.Notes != null)), SettingsToastKind.Success);
        });
    }

    /// <summary>Text in the script's box as if typed, so Save keeps it and Revert takes it back.</summary>
    void Fill(string script)
    {
        this.page.Dispatcher.Dispatch(() =>
        {
            form.Set("script", script);
            this.page.RebuildPage();
        });
    }
}
