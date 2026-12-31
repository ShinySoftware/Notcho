using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// What Settings ▸ Calendar (CalendarDAV) and Settings ▸ Contacts (ContactDAV) both show of the server they share: under
/// each page's own switch, whether devices may make changes, where it's serving and its port; then the device just added,
/// with its password (shown this once, each a click from the clipboard), and the devices let in. The same devices on both
/// pages, since a device signs in once for both.
/// </summary>
[Singleton]
public sealed class DavSections(DavService dav, DavSettings settings, IClipboard clipboard, Notcho.Pages.DavSectionsLocalized l)
{
    /// <summary>The port box's form, shared by the Contacts and Calendar pages as the port is.</summary>
    static readonly SettingsForm form = new();

    /// <summary>
    /// Kept across rebuilds (and from one page to the other): the name being typed, and the device just added with its
    /// password, shown this once.
    /// </summary>
    static string newName = "";
    static (DavDevice Device, string Password)? added;

    SettingsPageHost? host;

    /// <summary>A page showing them is on screen: it's built again when the server starts, stops or its devices change.</summary>
    public void Appearing(SettingsPageHost page)
    {
        this.host = page;
        dav.Changed += this.OnChanged;
    }

    /// <summary>The page went: stop listening, and the password just shown is never shown again.</summary>
    public void Disappearing()
    {
        dav.Changed -= this.OnChanged;
        this.host = null;
        added = null;
    }

    void OnChanged(object? sender, EventArgs e) => this.host?.RebuildPage();

    /// <summary>
    /// Adds a page's own section (<paramref name="share"/>, with its switch already in it) and, while that switch is
    /// <paramref name="on"/>, the server's rows under it, the device just added and the devices.
    /// </summary>
    public void Build(IList<TableSection> sections, SettingsPageHost page, TableSection share, bool on)
    {
        sections.Add(share);
        if (!on)
            return;
        this.AddServerRows(share, page);
        if (added is { } just)
            sections.Add(this.AddedSection(just.Device, just.Password, page));
        sections.Add(this.DevicesSection(page));
    }

    /// <summary>Whether devices may change things, where it's serving (or why it isn't), and the port.</summary>
    void AddServerRows(TableSection section, SettingsPageHost page)
    {
        section.Cells.Add(Switch(l.AllowChanges, "pencil", Ui.Orange, settings.DavAllowChanges, on => settings.DavAllowChanges = on));

        var status = dav.IsRunning && dav.ServerAddress is { } address
            ? l.ServingFormat(address, dav.LocalName)
            : dav.Error ?? l.Off;
        section.Cells.Add(new LabelCell { Title = l.Status, ValueText = status, IsSelectable = false });

        // Saved by Save or Return, never as it's typed: each port typed on the way to another would restart the server.
        form.Begin();
        var port = form.Entry("port", l.Port, dav.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), DavSettings.DefaultDavPort.ToString(System.Globalization.CultureInfo.InvariantCulture), text =>
        {
            if (Int32.TryParse(text, out var value))
                settings.DavPort = value;
        });
        port.Keyboard = Keyboard.Numeric;
        section.Cells.Add(port);
        form.AddSaveRow(section, page.RebuildPage);
    }

    /// <summary>The device just added: where to point it, its user name and its password, each copied with a click.</summary>
    TableSection AddedSection(DavDevice device, string password, SettingsPageHost page)
    {
        var section = Section(l.AddedFormat(device.Name), l.AddedFooter);
        section.Cells.Add(this.Copyable(l.Server, dav.ServerAddress ?? dav.LocalName));
        section.Cells.Add(this.Copyable(l.UserName, device.UserName));
        section.Cells.Add(this.Copyable(l.Password, password));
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
        CustomContent = Chip(l.Copy, () => _ = clipboard.SetTextAsync(value), symbol: "doc.on.doc")
    };
}
