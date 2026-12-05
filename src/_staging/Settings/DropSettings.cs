// Drop settings taken out of AppSettings.
// LOCAL: DropName,DropFolder,DropTrusted

    /// <summary>Who may send files to this Notcho from another one nearby (Notcho Drop). Off stops advertising too.</summary>
    public DropReceiving DropReceiving
    {
        get => Enum.TryParse<DropReceiving>(this.Text(nameof(this.DropReceiving)), out var r) ? r : DropReceiving.Everyone;
        set => this.Set(nameof(this.DropReceiving), value.ToString());
    }

    /// <summary>The name other Notchos list this one by; empty for the computer's name. Not backed up.</summary>
    public string DropName
    {
        get => this.Text(nameof(this.DropName)) ?? "";
        set => this.Set(nameof(this.DropName), value);
    }

    /// <summary>Where received files are saved; empty for Downloads. Not backed up.</summary>
    public string DropFolder
    {
        get => this.Text(nameof(this.DropFolder)) ?? "";
        set => this.Set(nameof(this.DropFolder), value);
    }

    /// <summary>
    /// Machines whose files are accepted without asking, as "fingerprint|name|trusted (unix seconds)". Matched on
    /// the fingerprint of their Drop certificate, never the name. Not backed up: trust is this computer's.
    /// </summary>
    public IReadOnlyList<string> DropTrusted
    {
        get => this.List(nameof(this.DropTrusted)) ?? [];
        set => this.Set(nameof(this.DropTrusted), value.ToArray());
    }
