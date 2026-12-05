// Feature sections taken out of SettingsPage.cs, for their chips.
    TableSection TeleprompterSection(AppSettings settings, TeleprompterService prompter)
    {
        var section = Section(TabName(NotchTab.Prompter), this.l.TeleprompterFooter);

        var script = new Editor
        {
            Text = settings.TeleprompterScript,
            HeightRequest = 200,
            FontSize = 14,
            TextColor = Ui.Text,
            BackgroundColor = Ui.Surface,
            AutoSize = EditorAutoSizeOption.Disabled
        };
        // Saved once typing pauses, not per keystroke: each save rebuilds an open teleprompter. Leaving the
        // editor saves straight away, so closing the window can't lose the last few keys.
        var scriptEdits = 0;
        var saved = settings.TeleprompterScript;
        void SaveScript()
        {
            if (script.Text is { } text && text != saved)
                settings.TeleprompterScript = saved = text;
        }
        this.flushScript = SaveScript;
        script.TextChanged += (_, _) =>
        {
            var edit = ++scriptEdits;
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(500), () =>
            {
                if (edit == scriptEdits)
                    SaveScript();
            });
        };
        script.Unfocused += (_, _) =>
        {
            scriptEdits++;
            SaveScript();
        };

        section.Cells.Add(new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(12, 10), Content = script } });
        section.Cells.Add(StepperCell(this.l.TextSize, "textformat.size", Ui.Orange, settings.TeleprompterFontSize, 12, 48, 2, "pt", v => settings.TeleprompterFontSize = v));
        section.Cells.Add(StepperCell(this.l.Speed, "speedometer", Ui.Green, settings.TeleprompterSpeed, 5, 200, 4, "pt/s", v => settings.TeleprompterSpeed = v));
        section.Cells.Add(StepperCell(this.l.Width, "arrow.left.and.right.square", Ui.Teal, settings.TeleprompterWidth, AppSettings.MinTeleprompterWidth, AppSettings.MaxTeleprompterWidth, 40, "pt", v => settings.TeleprompterWidth = v));
        section.Cells.Add(StepperCell(this.l.Height, "arrow.up.and.down.square", Ui.Indigo, settings.TeleprompterHeight, AppSettings.MinTeleprompterHeight, AppSettings.MaxTeleprompterHeight, 20, "pt", v => settings.TeleprompterHeight = v));
        // Only where there's a recognizer to follow with (Linux has no OS speech engine).
        if (prompter.CanListen)
            section.Cells.Add(Switch(this.l.FollowVoice, "mic.fill", Ui.Red, settings.TeleprompterFollowVoice, v => settings.TeleprompterFollowVoice = v));
        return section;
    }

    TableSection TranslationSection(Secrets secrets)
    {
        var section = Section(TabName(NotchTab.Translation), this.l.TranslationFooter);
        this.AddTokenCells(section, "DeepL", this.l.DeepLKey, secrets.DeepLKey != null, key => secrets.DeepLKey = key);
        section.Cells.Add(Link(this.l.GetDeepLKey, this.l.GetDeepLKeyNote, "https://www.deepl.com/pro-api"));
        return section;
    }

    /// <summary>Suggestion rows under the team box: enough to find a team, few enough to stay in view.</summary>
    const int TeamSuggestions = 6;
