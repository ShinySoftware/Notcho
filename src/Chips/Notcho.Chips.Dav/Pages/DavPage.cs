using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Phone Sync: ContactDAV and CalendarDAV switched on, where to point a phone, and the devices let in. A new
/// device's user name and password are shown once, right after it's added, each a click from the clipboard.
/// </summary>
sealed class DavPage(DavService dav, DavSettings settings, Notcho.Pages.DavPageLocalized l) : ChipSettingsPage
{
    public const string PageId = "Dav";

    /// <summary>Kept across rebuilds: the name being typed, and the device just added with its password (shown this once).</summary>
    static string newName = "";
    static (DavDevice Device, string Password)? added;

    SettingsPageHost? host;

    public override string Id => PageId;
    public override string Title => l.Title;
    public override string Keywords => l.Keywords;
    public override int Order => 160;
    public override string? Symbol => "arrow.triangle.2.circlepath";
    public override bool IsShown => dav.CanShareContacts || dav.CanShareCalendars;

    public override void Appearing(SettingsPageHost page)
    {
        this.host = page;
        dav.Changed += this.OnChanged;
    }

    public override void Disappearing()
    {
        dav.Changed -= this.OnChanged;
        this.host = null;
        added = null;
    }

    void OnChanged(object? sender, EventArgs e) => this.host?.RebuildPage();

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        sections.Add(this.ShareSection(page));
        if (added is { } just)
            sections.Add(this.AddedSection(just.Device, just.Password, page));
        sections.Add(this.DevicesSection(page));
    }

    TableSection ShareSection(SettingsPageHost page)
    {
        var section = Section(l.ShareTitle, l.ShareFooter);
        if (dav.CanShareContacts)
        {
            var contacts = Switch(l.ShareContacts, "person.crop.circle", Ui.Blue, settings.DavContacts, on => settings.DavContacts = on);
            contacts.Description = dav.ContactsAllowed ? l.ShareContactsNote : l.ContactsNotAllowed;
            section.Cells.Add(contacts);
        }
        if (dav.CanShareCalendars)
        {
            var calendars = Switch(l.ShareCalendars, "calendar", Ui.Red, settings.DavCalendars, on => settings.DavCalendars = on);
            calendars.Description = dav.CalendarsAllowed ? l.ShareCalendarsNote : l.CalendarsNotAllowed;
            section.Cells.Add(calendars);
        }
        section.Cells.Add(Switch(l.AllowChanges, "pencil", Ui.Orange, settings.DavAllowChanges, on => settings.DavAllowChanges = on));

        var status = dav.IsRunning && dav.ServerAddress is { } address
            ? l.ServingFormat(address, dav.LocalName)
            : dav.Error ?? l.Off;
        section.Cells.Add(new LabelCell { Title = l.Status, ValueText = status, IsSelectable = false });

        var port = DebouncedEntry(l.Port, dav.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), DavSettings.DefaultDavPort.ToString(System.Globalization.CultureInfo.InvariantCulture), text =>
        {
            if (Int32.TryParse(text, out var value))
                settings.DavPort = value;
        });
        port.Keyboard = Keyboard.Numeric;
        section.Cells.Add(port);
        return section;
    }

    /// <summary>The device just added: where to point it, its user name and its password, each copied with a click.</summary>
    TableSection AddedSection(DavDevice device, string password, SettingsPageHost page)
    {
        var section = Section(l.AddedFormat(device.Name), l.AddedFooter);
        section.Cells.Add(Copyable(l.Server, dav.ServerAddress ?? dav.LocalName));
        section.Cells.Add(Copyable(l.UserName, device.UserName));
        section.Cells.Add(Copyable(l.Password, password));
        section.Cells.Add(new LabelCell { Title = l.OnIPhone, Description = l.OnIPhoneSteps, IsSelectable = false });
        section.Cells.Add(new LabelCell { Title = l.OnAndroid, Description = l.OnAndroidSteps, IsSelectable = false });
        section.Cells.Add(Button(l.Done, () =>
        {
            added = null;
            page.RebuildPage();
        }));
        return section;
    }

    TableSection DevicesSection(SettingsPageHost page)
    {
        var section = Section(l.Devices, l.DevicesFooter);
        foreach (var device in dav.Devices.OrderByDescending(d => d.LastSeen))
        {
            var seen = device.LastSeen > device.AddedAt ? l.LastSyncedFormat(device.LastSeen.ToLocalTime().ToString("g")) : l.NotYetSynced;
            section.Cells.Add(new CustomCell
            {
                Title = device.Name,
                Description = $"{device.UserName} · {seen}",
                IsSelectable = false,
                CustomContent = Chip(l.Remove, () =>
                {
                    dav.RemoveDevice(device.Id);
                    page.RebuildPage();
                }, tint: Ui.Red)
            });
        }

        var name = new EntryCell { Title = l.NewDevice, ValueText = newName, Placeholder = l.NewDevicePlaceholder };
        name.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == EntryCell.ValueTextProperty.PropertyName)
                newName = name.ValueText ?? "";
        };
        section.Cells.Add(name);
        section.Cells.Add(Button(l.AddDevice, () =>
        {
            added = dav.AddDevice(newName);
            newName = "";
            page.RebuildPage();
        }));
        return section;
    }

    CustomCell Copyable(string title, string value) => new()
    {
        Title = title,
        Description = value,
        IsSelectable = false,
        CustomContent = Chip(l.Copy, () => _ = Clipboard.Default.SetTextAsync(value), symbol: "doc.on.doc")
    };
}
