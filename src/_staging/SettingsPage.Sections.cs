// Feature sections taken out of SettingsPage.cs, for their chips.
    TableSection TranslationSection(Secrets secrets)
    {
        var section = Section(TabName(NotchTab.Translation), this.l.TranslationFooter);
        this.AddTokenCells(section, "DeepL", this.l.DeepLKey, secrets.DeepLKey != null, key => secrets.DeepLKey = key);
        section.Cells.Add(Link(this.l.GetDeepLKey, this.l.GetDeepLKeyNote, "https://www.deepl.com/pro-api"));
        return section;
    }

    /// <summary>Suggestion rows under the team box: enough to find a team, few enough to stay in view.</summary>
    const int TeamSuggestions = 6;
