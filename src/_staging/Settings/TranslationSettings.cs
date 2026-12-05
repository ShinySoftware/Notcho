// Translation settings taken out of AppSettings.
// LOCAL: 

    /// <summary>
    /// The Translation tab's languages, as last left, by <see cref="TranslationLanguage.Code"/>: from
    /// ("auto" works it out from the text) and into. The text itself is never kept.
    /// </summary>
    public string TranslationFrom
    {
        get => this.Text(nameof(this.TranslationFrom)) ?? TranslationLanguage.AutoCode;
        set => this.Set(nameof(this.TranslationFrom), value, notify: false);
    }

    /// <summary>Spanish until changed, or English for someone whose own language is Spanish.</summary>
    public string TranslationTo
    {
        get => this.Text(nameof(this.TranslationTo)) ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? "en" : "es");
        set => this.Set(nameof(this.TranslationTo), value, notify: false);
    }
