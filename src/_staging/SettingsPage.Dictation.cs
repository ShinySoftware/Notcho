using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>
/// Settings ▸ Dictation: hold a key in any app, speak, let go, and the words are typed there. Turned on here, with
/// the key, hands-free double tap, how the text goes in and is tidied, replacements, and the recent dictations. Only
/// where the platform can (not Linux).
/// </summary>
public sealed partial class SettingsPage
{
    void AddDictationSections(IList<TableSection> sections, AppSettings settings, VoiceTypingService dictation, SpeechToText speech)
    {
        // Accessibility may have been allowed since: watch for the key now if so.
        dictation.Follow();
        sections.Add(this.DictationSection(settings, dictation));
        sections.Add(this.DictationKeySection(settings, dictation));
        sections.Add(this.DictationEngineSection(speech));
        sections.Add(this.DictationTypingSection(settings));
        sections.Add(this.DictationReplacementsSection(settings));
        sections.Add(this.DictationRecentSection(dictation));
    }

    TableSection DictationSection(AppSettings settings, VoiceTypingService dictation)
    {
        var section = Section(this.l.DictationTitle, this.l.DictationFooter);
        section.Cells.Add(Switch(this.l.DictationOn, "mic.fill", Ui.Red, settings.VoiceTypingOn, on =>
        {
            settings.VoiceTypingOn = on;
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), () => this.Rebuild());
        }));
        if (settings.VoiceTypingOn && !dictation.IsTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.DictationNeedsAccessTitle, Description = this.l.DictationNeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.PlateAllowAccess, () =>
            {
                dictation.RequestTrust();
                this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => this.Rebuild());
            }));
        }
        else if (settings.VoiceTypingOn && dictation.IsWatching)
        {
            section.Cells.Add(new LabelCell { Title = this.l.DictationReadyFormat(dictation.Binding.DisplayName(OperatingSystem.IsMacOS())), IconSource = Ui.SymbolSource("checkmark.circle.fill", 16, Ui.Green), IsSelectable = false });
        }
        return section;
    }

    TableSection DictationKeySection(AppSettings settings, VoiceTypingService dictation)
    {
        var section = Section(this.l.DictationKeyTitle, this.l.DictationKeyFooter);
        var mac = OperatingSystem.IsMacOS();
        var current = dictation.Binding;
        var chips = dictation.Bindings
            .Select(b => Chip(b.DisplayName(mac), () =>
            {
                settings.VoiceTypingKey = b.Name;
                this.Rebuild();
            }, b == current, Ui.Red))
            .ToList();
        section.Cells.Add(Captioned(this.l.DictationKey, ChipRows(chips)));
        var doubleTap = Switch(this.l.DictationDoubleTap, "hand.tap.fill", Ui.Orange, settings.VoiceTypingDoubleTap, on => settings.VoiceTypingDoubleTap = on);
        doubleTap.Description = this.l.DictationDoubleTapNote;
        section.Cells.Add(doubleTap);
        return section;
    }

    /// <summary>The engine Dictation uses (Speech to Text's), whether it's ready, and Parakeet suggested where it isn't the one.</summary>
    TableSection DictationEngineSection(SpeechToText speech)
    {
        var section = Section(this.l.DictationEngineTitle, this.l.DictationEngineFooter);
        var name = speech.Engine switch { SpeechEngine.Parakeet => "Parakeet", SpeechEngine.Whisper => "Whisper", _ => SpeechToText.PlatformName };
        var cell = new LabelCell
        {
            Title = name,
            Description = speech.NeedsModel ? this.l.DictationEngineNeedsModel : speech.IsParakeet ? this.l.DictationEngineParakeet : this.l.DictationEngineOther,
            IconSource = Ui.SymbolSource(speech.NeedsModel ? "exclamationmark.triangle.fill" : "waveform", 16, speech.NeedsModel ? Ui.Orange : Ui.Teal),
            IsSelectable = false
        };
        section.Cells.Add(cell);
        if (!speech.IsParakeet)
        {
            section.Cells.Add(Button(this.l.DictationUseParakeet, () =>
            {
                speech.Use(SpeechEngine.Parakeet);
                this.ShowCategory(SettingsCategory.Speech);
            }));
        }
        section.Cells.Add(Button(this.l.DictationOpenSpeech, () => this.ShowCategory(SettingsCategory.Speech)));
        return section;
    }

    TableSection DictationTypingSection(AppSettings settings)
    {
        var section = Section(this.l.DictationTypingTitle, this.l.DictationTypingFooter);
        var method = Enum.TryParse<InsertMethod>(settings.VoiceTypingInsert, out var m) ? m : InsertMethod.Paste;
        var restore = Switch(this.l.DictationRestoreClipboard, "doc.on.clipboard", Ui.Teal, settings.VoiceTypingRestoreClipboard, on => settings.VoiceTypingRestoreClipboard = on);
        var showRestore = Optional(restore, method == InsertMethod.Paste);
        section.Cells.Add(ChoiceCell(this.l.DictationInsert, "keyboard", Ui.Blue, [(InsertMethod.Paste, this.l.DictationPaste), (InsertMethod.Type, this.l.DictationType)], method, picked =>
        {
            settings.VoiceTypingInsert = picked.ToString();
            showRestore(picked == InsertMethod.Paste);
        }));
        section.Cells.Add(restore);
        section.Cells.Add(Switch(this.l.DictationFillers, "text.badge.minus", Ui.Orange, settings.VoiceTypingFillers, on => settings.VoiceTypingFillers = on));
        section.Cells.Add(Switch(this.l.DictationSpaceAfter, "space", Ui.Purple, settings.VoiceTypingSpaceAfter, on => settings.VoiceTypingSpaceAfter = on));
        section.Cells.Add(Switch(this.l.DictationSounds, "speaker.wave.2.fill", Ui.Pink, settings.VoiceTypingSounds, on => settings.VoiceTypingSounds = on));
        return section;
    }

    /// <summary>Your replacements, a row each with Remove, and a row to add one.</summary>
    TableSection DictationReplacementsSection(AppSettings settings)
    {
        var section = Section(this.l.DictationReplacementsTitle, this.l.DictationReplacementsFooter);
        var replacements = VoiceTypingText.ParseReplacements(settings.VoiceTypingReplacements);
        foreach (var replacement in replacements)
        {
            var remove = Ui.SymbolButton("trash", () =>
            {
                settings.VoiceTypingReplacements = replacements.Where(r => r != replacement).Select(VoiceTypingText.Format).ToList();
                this.Rebuild();
            }, 12, Ui.Red, this.l.DictationRemoveFormat(replacement.From));
            section.Cells.Add(new CustomCell
            {
                Title = $"{replacement.From}  →  {replacement.To}",
                IsSelectable = false,
                CustomContent = new HorizontalStackLayout { HorizontalOptions = LayoutOptions.End, Children = { remove } }
            });
        }

        var from = new Entry { Placeholder = this.l.DictationHeardAs, WidthRequest = 170, FontSize = 13, VerticalOptions = LayoutOptions.Center };
        var to = new Entry { Placeholder = this.l.DictationTypedAs, WidthRequest = 170, FontSize = 13, VerticalOptions = LayoutOptions.Center };
        void Add()
        {
            var said = from.Text?.Trim() ?? "";
            if (said.Length == 0)
                return;
            var kept = replacements.Where(r => !String.Equals(r.From, said, StringComparison.OrdinalIgnoreCase)).Select(VoiceTypingText.Format);
            settings.VoiceTypingReplacements = kept.Append(VoiceTypingText.Format(new VoiceTypingText.Replacement(said, to.Text?.Trim() ?? ""))).ToList();
            this.Rebuild();
        }
        to.Completed += (_, _) => Add();
        var add = Ui.Chip(this.l.DictationAdd, Add, tint: Ui.Blue, symbol: "plus");
        section.Cells.Add(new CustomCell
        {
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout
            {
                Spacing = 8,
                HorizontalOptions = LayoutOptions.Start,
                Children = { from, Ui.Label("→", 13, color: Ui.Secondary).CenteredVertically(), to, add }
            }
        });
        return section;
    }

    TableSection DictationRecentSection(VoiceTypingService dictation)
    {
        var section = Section(this.l.DictationRecentTitle, this.l.DictationRecentFooter);
        var recent = dictation.Recent;
        if (recent.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = this.l.DictationRecentNone, IsSelectable = false });
            return section;
        }
        foreach (var text in recent)
        {
            var label = Ui.Label(text, 12, color: Ui.Text);
            label.LineBreakMode = LineBreakMode.TailTruncation;
            label.MaxLines = 2;
            var row = new Grid
            {
                ColumnSpacing = 10,
                Padding = new Thickness(0, 6),
                WidthRequest = CellContentWidth,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { label.CenteredVertically().At(column: 0), Ui.Chip(this.l.DictationCopy, () => dictation.Copy(text), symbol: "doc.on.doc").At(column: 1) }
            };
            var cell = new CustomCell { CustomContent = row, IsSelectable = false };
            cell.GestureRecognizers.Clear();
            section.Cells.Add(cell);
        }
        section.Cells.Add(Button(this.l.DictationClear, () =>
        {
            dictation.ClearRecent();
            this.Rebuild();
        }));
        return section;
    }
}
