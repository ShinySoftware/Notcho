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

    TableSection NewsNetworksSection(AppSettings settings, NewsService news)
    {
        var section = Section(this.l.NewsNetworksTitle, this.l.NewsNetworksFooter);
        var chosen = settings.NewsNetworks;
        foreach (var network in NewsNetwork.All)
        {
            var key = network.Key;
            var color = Color.FromArgb(network.Color);
            var tint = color.GetLuminosity() < 0.5f ? color.WithLuminosity(0.6f) : color;
            var cell = Switch(network.Name, "newspaper.fill", tint, chosen.Contains(key), on => news.SetNetwork(key, on));
            var covers = String.Join(", ", NewsCategory.All.Where(c => network.Feeds.ContainsKey(c.Key)).Select(c => c.Name));
            cell.Description = network.Note == null ? covers : $"{covers}. {network.Note}";
            section.Cells.Add(cell);
        }
        return section;
    }

    TableSection NewsCategoriesSection(AppSettings settings, NewsService news)
    {
        var section = Section(this.l.NewsCategoriesTitle, this.l.NewsCategoriesFooter);
        var chosen = settings.NewsCategories;
        foreach (var newsCategory in NewsCategory.All)
        {
            var key = newsCategory.Key;
            section.Cells.Add(Switch(newsCategory.Name, "list.bullet", Ui.Red, chosen.Contains(key), on => news.SetCategory(key, on)));
        }
        return section;
    }

    /// <summary>The RSS tab's feeds, each removable, and a box to add another by its address or its site's.</summary>
    TableSection RssSection(RssService rss)
    {
        var feeds = rss.Feeds;
        var section = Section(this.l.RssTitle, feeds.Count == 0 ? this.l.NoRssFeeds : this.l.RssFooter);

        foreach (var feed in feeds)
        {
            var remove = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                rss.Remove(feed.Url);
                this.Rebuild();
            };
            var host = Uri.TryCreate(feed.Url, UriKind.Absolute, out var uri) ? uri.Host : feed.Url;
            section.Cells.Add(new CustomCell { Title = feed.Title, Description = host, IconSource = Ui.SymbolSource("dot.radiowaves.up.forward", 16, Ui.Orange), IsSelectable = false, CustomContent = remove });
        }

        var add = new EntryCell { Title = this.l.AddRssFeed, Placeholder = this.l.RssPlaceholder, ValueText = rssText, IconSource = Ui.SymbolSource("link", 16, Ui.Secondary) };
        async void Add()
        {
            rssText = add.ValueText ?? "";
            if (rssText.Trim().Length == 0)
                return;
            add.Description = this.l.LookingForRss;
            rssError = await rss.AddAsync(rssText);
            if (rssError == null)
                rssText = "";
            this.Rebuild();
        }
        add.Completed += (_, _) => Add();
        section.Cells.Add(add);

        if (rssError != null)
            section.Cells.Add(new LabelCell { Title = rssError, IsSelectable = false, TitleColor = Ui.Orange });
        return section;
    }
