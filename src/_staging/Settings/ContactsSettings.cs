// Contacts settings taken out of AppSettings.
// LOCAL: ContactFavourites

    /// <summary>Contacts starred on the Contacts tab, by the device's contact id.</summary>
    public IReadOnlyList<string> ContactFavourites
    {
        get => this.List(nameof(this.ContactFavourites)) ?? [];
        set => this.Set(nameof(this.ContactFavourites), value.Distinct().ToArray(), notify: false);
    }
