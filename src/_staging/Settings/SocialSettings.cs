// Social settings taken out of AppSettings.
// LOCAL: SocialFilter

    /// <summary>
    /// The Social tab's accounts. Stored as "network|handle|category" strings, in the order they were added.
    /// </summary>
    public IReadOnlyList<SocialAccount> SocialAccounts
    {
        get => (this.List(nameof(this.SocialAccounts)) ?? [])
            .Select(s => s.Split('|', 3))
            .Where(p => p.Length == 3 && Enum.TryParse<SocialNetwork>(p[0], out _))
            .Select(p => new SocialAccount(Enum.Parse<SocialNetwork>(p[0]), p[1], p[2]))
            .ToList();
        set => this.Set(nameof(this.SocialAccounts), value.Select(a => String.Join('|', a.Network, a.Handle.Replace("|", ""), a.Category.Replace("|", " "))).ToArray());
    }

    /// <summary>The Social tab's chip: a category, or "all".</summary>
    public string? SocialFilter
    {
        get => this.Text(nameof(this.SocialFilter));
        set => this.Set(nameof(this.SocialFilter), value ?? "", notify: false);
    }
