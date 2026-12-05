// Share settings taken out of AppSettings.
// LOCAL: ShareFolder,ShareCode

    /// <summary>The folder the Share tab shares. Empty until one is chosen.</summary>
    public string ShareFolder
    {
        get => this.Text(nameof(this.ShareFolder)) ?? "";
        set => this.Set(nameof(this.ShareFolder), value, notify: false);
    }

    /// <summary>People the folder is shared with can upload, make folders and delete, not only download.</summary>
    public bool ShareAllowWrite
    {
        get => this.Bool(nameof(this.ShareAllowWrite), false);
        set => this.Set(nameof(this.ShareAllowWrite), value, notify: false);
    }

    /// <summary>The share asks for an access code before showing the folder.</summary>
    public bool ShareUseCode
    {
        get => this.Bool(nameof(this.ShareUseCode), true);
        set => this.Set(nameof(this.ShareUseCode), value, notify: false);
    }

    /// <summary>The access code, kept so a code already handed out goes on working. Not backed up.</summary>
    public string ShareCode
    {
        get => this.Text(nameof(this.ShareCode)) ?? "";
        set => this.Set(nameof(this.ShareCode), value, notify: false);
    }
