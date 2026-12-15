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
    /// <summary>The script's form: what's typed is saved by Save, never as it's typed (each save rebuilds an open teleprompter).</summary>
    static readonly SettingsForm form = new();

    TableSection TeleprompterSection(PrompterSettings settings, TeleprompterService prompter)
    {
        var section = Section(this.l.Prompter, this.l.TeleprompterFooter);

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
