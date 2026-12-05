// Clipboard settings taken out of AppSettings.
// LOCAL: ClipboardHistory,ClipboardFilter

    /// <summary>The clipboard history, as JSON (see <see cref="ClipboardService"/>).</summary>
    public string? ClipboardHistory
    {
        get => this.Text(nameof(this.ClipboardHistory));
        set => this.Set(nameof(this.ClipboardHistory), value ?? "", notify: false);
    }

    /// <summary>The Clipboard tab's chip: a <c>ClipboardFilter</c> name.</summary>
    public string ClipboardFilter
    {
        get => this.Text(nameof(this.ClipboardFilter)) ?? nameof(Services.ClipboardFilter.All);
        set => this.Set(nameof(this.ClipboardFilter), value, notify: false);
    }
