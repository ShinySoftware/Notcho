using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Meetings in Settings: the microphone muted or not, with a button to change it, the key that mutes it from any app (where
/// the head can watch one), and the sound it makes. Only where the head can mute the microphone.
/// </summary>
sealed class MeetingPage : ChipSettingsPage
{
    readonly MeetingSettings settings;
    readonly MicMuteService mute;
    readonly MeetingPageLocalized l;
    SettingsPageHost page = null!;

    public MeetingPage(MeetingSettings settings, MicMuteService mute, MeetingPageLocalized l)
    {
        this.settings = settings;
        this.mute = mute;
        this.l = l;
    }

    public override string Id => "Meetings";
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override int Order => 142;
    public override string? Symbol => "mic.slash.fill";
    public override bool IsShown => this.mute.IsSupported;

    // Accessibility may have been allowed since: the system says nothing when it is. The microphone's state is shown, so
    // a mute from anywhere (the key, the notch, a headset) builds the page again.
    public override void Appearing(SettingsPageHost page)
    {
        this.page = page;
        this.mute.Follow();
        this.mute.Changed -= this.OnMuteChanged;
        this.mute.Changed += this.OnMuteChanged;
    }

    public override void Disappearing() => this.mute.Changed -= this.OnMuteChanged;

    void OnMuteChanged(object? sender, EventArgs e) => this.page.RebuildPage();

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.MuteSection());
        if (this.mute.HasKeys)
            sections.Add(this.KeySection());
    }

    /// <summary>The microphone now, a button to mute or unmute it, and whether a sound says so.</summary>
    TableSection MuteSection()
    {
        var section = Section(this.l.MuteTitle, this.l.MuteFooter);
        if (!this.mute.HasMicrophone)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NoMicrophone, IconSource = Ui.SymbolSource("mic.slash.fill", 16, Ui.Tertiary), IsSelectable = false });
        }
        else
        {
            var muted = this.mute.IsMuted;
            section.Cells.Add(new LabelCell
            {
                Title = muted ? this.l.Muted : this.l.Unmuted,
                IconSource = Ui.SymbolSource(muted ? "mic.slash.fill" : "mic.fill", 16, muted ? Ui.Red : Ui.Green),
                IsSelectable = false
            });
            section.Cells.Add(Button(muted ? this.l.UnmuteNow : this.l.MuteNow, () => this.mute.SetMuted(!muted)));
        }
        section.Cells.Add(Switch(this.l.Sound, "speaker.wave.2.fill", Ui.Pink, this.settings.MeetingMuteSound, on => this.settings.MeetingMuteSound = on));
        return section;
    }

    /// <summary>The key: Off, then every key the head offers that no other feature has.</summary>
    TableSection KeySection()
    {
        var section = Section(this.l.KeyTitle, this.l.KeyFooter);
        var mac = OperatingSystem.IsMacOS();
        var current = this.mute.Binding;
        if (current != null && !this.mute.IsTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.AllowAccess, () =>
            {
                this.mute.RequestTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
                {
                    this.mute.Follow();
                    this.page.RebuildPage();
                });
            }));
        }
        else if (current != null && this.mute.IsTaken)
        {
            section.Cells.Add(new LabelCell { Title = this.l.TakenFormat(current.DisplayName(mac)), IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });
        }
        else if (current != null && this.mute.IsWatching)
        {
            section.Cells.Add(new LabelCell { Title = this.l.ReadyFormat(current.DisplayName(mac)), IconSource = Ui.SymbolSource("checkmark.circle.fill", 16, Ui.Green), IsSelectable = false });
        }

        // Another feature's key isn't offered; the one chosen stays, so it's seen chosen.
        var taken = this.mute.Taken;
        var chips = this.mute.Bindings
            .Where(b => b == current || !taken.Contains(b.Name))
            .Select(b => Chip(b.DisplayName(mac), () => this.Pick(b.Name), b == current, Ui.Red))
            .Prepend(Chip(this.l.KeyOff, () => this.Pick(""), current == null, Ui.Red))
            .ToList();
        section.Cells.Add(Captioned(this.l.Key, ChipRows(chips)));
        return section;
    }

    void Pick(string binding)
    {
        this.settings.MeetingMuteKey = binding;
        this.page.RebuildPage();
    }
}
