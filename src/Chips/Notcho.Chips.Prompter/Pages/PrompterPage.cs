using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using RadioCell = Shiny.Maui.Controls.Cells.RadioCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Pages;

sealed class PrompterPage : ChipSettingsPage
{
    readonly PrompterSettings settings;
    readonly TeleprompterService prompter;
    readonly PrompterPageLocalized l;
    SettingsPageHost page = null!;

    public PrompterPage(PrompterSettings settings, TeleprompterService prompter, Notcho.Pages.PrompterPageLocalized l)
    {
        this.settings = settings;
        this.prompter = prompter;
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
        sections.Add(this.TeleprompterSection(this.settings, this.prompter));
    }
    /// <summary>Saves the script typed so far: the page saves it once typing pauses, and this when the window closes.</summary>
    Action? flushScript;

    public override void Flush() => this.flushScript?.Invoke();

    TableSection TeleprompterSection(PrompterSettings settings, TeleprompterService prompter)
    {
        var section = Section(this.l.Prompter, this.l.TeleprompterFooter);

        var script = new Editor
        {
            Text = settings.TeleprompterScript,
            HeightRequest = 200,
            FontSize = 14,
            TextColor = Ui.Text,
            BackgroundColor = Ui.Surface,
            AutoSize = EditorAutoSizeOption.Disabled
        };
        // Saved once typing pauses, not per keystroke: each save rebuilds an open teleprompter. Leaving the
        // editor saves straight away, so closing the window can't lose the last few keys.
        var scriptEdits = 0;
        var saved = settings.TeleprompterScript;
        void SaveScript()
        {
            if (script.Text is { } text && text != saved)
                settings.TeleprompterScript = saved = text;
        }
        this.flushScript = SaveScript;
        script.TextChanged += (_, _) =>
        {
            var edit = ++scriptEdits;
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(500), () =>
            {
                if (edit == scriptEdits)
                    SaveScript();
            });
        };
        script.Unfocused += (_, _) =>
        {
            scriptEdits++;
            SaveScript();
        };

        section.Cells.Add(new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(12, 10), Content = script } });
        section.Cells.Add(StepperCell(this.l.TextSize, "textformat.size", Ui.Orange, settings.TeleprompterFontSize, 12, 48, 2, "pt", v => settings.TeleprompterFontSize = v));
        section.Cells.Add(StepperCell(this.l.Speed, "speedometer", Ui.Green, settings.TeleprompterSpeed, 5, 200, 4, "pt/s", v => settings.TeleprompterSpeed = v));
        section.Cells.Add(StepperCell(this.l.Width, "arrow.left.and.right.square", Ui.Teal, settings.TeleprompterWidth, PrompterSettings.MinTeleprompterWidth, PrompterSettings.MaxTeleprompterWidth, 40, "pt", v => settings.TeleprompterWidth = v));
        section.Cells.Add(StepperCell(this.l.Height, "arrow.up.and.down.square", Ui.Indigo, settings.TeleprompterHeight, PrompterSettings.MinTeleprompterHeight, PrompterSettings.MaxTeleprompterHeight, 20, "pt", v => settings.TeleprompterHeight = v));
        // Only where there's a recognizer to follow with (Linux has no OS speech engine).
        if (prompter.CanListen)
            section.Cells.Add(Switch(this.l.FollowVoice, "mic.fill", Ui.Red, settings.TeleprompterFollowVoice, v => settings.TeleprompterFollowVoice = v));
        return section;
    }
}
