namespace Notcho.Services;

/// <summary>
/// ContactDAV's and CalendarDAV's settings, kept together in the <c>dav</c> chip's document as they always were: the
/// switches show in Settings ▸ Contacts and Settings ▸ Calendar, but the server, its port and its devices are one, and
/// these names are never renamed, so a phone already syncing keeps working.
/// </summary>
public sealed class DavSettings : ChipSettings
{
    public const int DefaultDavPort = 47830;

    /// <summary>Never backed up: the devices are this computer's to let in, and the names belong to its contacts and events.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(DavDevices), nameof(DavNames)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Backed up but never synced: what this computer serves, and on which port, to the devices it let in.</summary>
    static readonly HashSet<string> NotSynced = [nameof(DavContacts), nameof(DavCalendars), nameof(DavPort)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>The contacts are served over CardDAV (ContactDAV, switched in Settings ▸ Contacts).</summary>
    public bool DavContacts
    {
        get => this.Bool(nameof(this.DavContacts), false);
        set => this.Set(nameof(this.DavContacts), value);
    }

    /// <summary>The calendars are served over CalDAV (CalendarDAV, switched in Settings ▸ Calendar).</summary>
    public bool DavCalendars
    {
        get => this.Bool(nameof(this.DavCalendars), false);
        set => this.Set(nameof(this.DavCalendars), value);
    }

    /// <summary>Phones may add, change and delete, not only read.</summary>
    public bool DavAllowChanges
    {
        get => this.Bool(nameof(this.DavAllowChanges), true);
        set => this.Set(nameof(this.DavAllowChanges), value);
    }

    /// <summary>The HTTPS port: fixed, so a phone's account keeps working from one launch to the next.</summary>
    public double DavPort
    {
        get => Math.Clamp(this.Double(nameof(this.DavPort), DefaultDavPort), 1024, 65535);
        set => this.Set(nameof(this.DavPort), Math.Clamp(Math.Round(value), 1024, 65535));
    }

    /// <summary>The devices let in, one per line: id, name, user name, when it was added and when it was last seen (see <see cref="DavDevice"/>).</summary>
    public IReadOnlyList<string> DavDevices
    {
        get => this.List(nameof(this.DavDevices)) ?? [];
        set => this.Set(nameof(this.DavDevices), value.ToArray());
    }

    /// <summary>
    /// What a phone called the contacts and events it made here (see <see cref="DavNameMap"/>): the device gives them ids of
    /// its own, and the phone has to go on finding them by the names and UIDs it gave them.
    /// </summary>
    public IReadOnlyList<string> DavNames
    {
        get => this.List(nameof(this.DavNames)) ?? [];
        set => this.Set(nameof(this.DavNames), value.ToArray(), notify: false);
    }
}

/// <summary>A device let in to ContactDAV and CalendarDAV. Its password is kept, as a hash, in the secure store.</summary>
public sealed record DavDevice(string Id, string Name, string UserName, DateTimeOffset AddedAt, DateTimeOffset LastSeen)
{
    public string Encode() => String.Join('\t', this.Id, this.Name.Replace('\t', ' '), this.UserName, this.AddedAt.ToUnixTimeSeconds(), this.LastSeen.ToUnixTimeSeconds());

    public static DavDevice? Decode(string line)
    {
        var parts = line.Split('\t');
        if (parts.Length != 5 || !Int64.TryParse(parts[3], out var added) || !Int64.TryParse(parts[4], out var seen))
            return null;
        return new DavDevice(parts[0], parts[1], parts[2], DateTimeOffset.FromUnixTimeSeconds(added), DateTimeOffset.FromUnixTimeSeconds(seen));
    }
}
