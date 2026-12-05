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

    TableSection CalculatorSection(AppSettings settings, CalculatorService calculator)
    {
        var section = Section(TabName(NotchTab.Calculator), this.l.CalculatorFooter);
        section.Cells.Add(Switch(this.l.GroupThousands, "textformat.123", Ui.Orange, settings.CalculatorGroupDigits, v => settings.CalculatorGroupDigits = v));
        section.Cells.Add(Switch(this.l.ShowHistory, "clock.arrow.circlepath", Ui.Teal, settings.CalculatorShowTape, v => settings.CalculatorShowTape = v));
        section.Cells.Add(Switch(this.l.CopyOnEquals, "doc.on.doc", Ui.Blue, settings.CalculatorCopyOnEquals, v => settings.CalculatorCopyOnEquals = v));
        section.Cells.Add(Button(this.l.ClearHistory, calculator.ClearTape));
        return section;
    }

    TableSection TranslationSection(Secrets secrets)
    {
        var section = Section(TabName(NotchTab.Translation), this.l.TranslationFooter);
        this.AddTokenCells(section, "DeepL", this.l.DeepLKey, secrets.DeepLKey != null, key => secrets.DeepLKey = key);
        section.Cells.Add(Link(this.l.GetDeepLKey, this.l.GetDeepLKeyNote, "https://www.deepl.com/pro-api"));
        return section;
    }

    TableSection KeepAwakeSection(AppSettings settings)
    {
        var section = Section(TabName(NotchTab.Awake), this.l.KeepAwakeFooter);
        section.Cells.Add(Switch(this.l.KeepScreenOn, "display", Ui.Yellow, settings.AwakeKeepDisplayOn, v => settings.AwakeKeepDisplayOn = v));
        section.Cells.Add(Switch(this.l.AwakeOnLaunch, "power", Ui.Green, settings.AwakeOnLaunch, v => settings.AwakeOnLaunch = v));
        section.Cells.Add(Switch(this.l.AwakeCup, "cup.and.saucer.fill", Ui.Yellow, settings.AwakeShowInPeek, v => settings.AwakeShowInPeek = v));
        return section;
    }

    TableSection WeatherSection(Notcho.Chips.Weather.WeatherSettings settings, WeatherService weather)
    {
        // On Windows and Linux your location's name comes from OpenStreetMap, whose terms ask for this wherever
        // it's shown. The Mac names it with Apple's geocoder.
        var section = Section(TabName(NotchTab.Weather), OperatingSystem.IsMacOS() ? null : this.l.WeatherAttributionFormat(Shiny.Locations.NominatimOptions.Attribution));

        var allow = Button(this.l.AllowLocation, weather.RequestLocationAccess);
        var showAllow = Optional(allow, false);
        SwitchCell? here = null;
        // The location access note and button that go with the switch.
        void ShowAccess(bool on)
        {
            here!.Description = on && weather.IsLocationDenied ? this.l.LocationOff : "";
            showAllow(on && !weather.IsLocationDenied && !weather.IsLocationAuthorized);
        }
        here = Switch(this.l.WeatherHere, "location.fill", Ui.Blue, settings.WeatherUseCurrentLocation, v =>
        {
            settings.WeatherUseCurrentLocation = v;
            if (v)
                weather.RequestLocationAccess();
            _ = weather.RefreshAsync(force: true);
            ShowAccess(v);
        });
        ShowAccess(settings.WeatherUseCurrentLocation);
        section.Cells.Add(here);
        section.Cells.Add(allow);
        return section;
    }

    TableSection TemperatureSection(Notcho.Chips.Weather.WeatherSettings settings, WeatherService weather)
    {
        var section = Section(this.l.TemperatureTitle, this.l.TemperatureFooter);
        foreach (var (key, text) in new[] { ("auto", this.l.TemperatureAuto), ("c", this.l.Celsius), ("f", this.l.Fahrenheit) })
            section.Cells.Add(new RadioCell { Title = text, Value = key });

        RadioCell.SetSelectedValue(section, settings.TemperatureUnit);
        section.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == RadioCell.SelectedValueProperty.PropertyName && RadioCell.GetSelectedValue(section) is string key && key != settings.TemperatureUnit)
                weather.SetUnit(key);
        };
        return section;
    }

    TableSection PlacesSection(Notcho.Chips.Weather.WeatherSettings settings, WeatherService weather)
    {
        var places = settings.WeatherPlaces;
        var section = Section(this.l.PlacesTitle, places.Count == 0 ? this.l.NoPlaces : this.l.PlacesFooter);

        foreach (var place in places)
        {
            var remove = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                weather.Remove(place);
                this.Rebuild();
            };
            section.Cells.Add(new CustomCell { Title = place.Name, IconSource = Ui.SymbolSource("mappin.circle.fill", 16, Ui.Red), IsSelectable = false, CustomContent = remove });
        }

        var search = new EntryCell { Title = this.l.AddCity, Placeholder = this.l.AddCityPlaceholder, ValueText = searchText, IconSource = Ui.SymbolSource("magnifyingglass", 16, Ui.Secondary) };
        async void Search()
        {
            searchText = search.ValueText ?? "";
            if (searchText.Trim().Length == 0)
                return;
            searchResults = await weather.SearchAsync(searchText);
            if (searchResults.Count == 0)
                searchResults = [new WeatherPlace("", 0, 0)]; // a "nothing found" marker
            this.Rebuild();
        }
        search.Completed += (_, _) => Search();
        section.Cells.Add(search);

        foreach (var result in searchResults)
        {
            if (result.Name.Length == 0)
            {
                section.Cells.Add(new LabelCell { Title = this.l.NothingFoundFormat(searchText), IsSelectable = false, TitleColor = Ui.Secondary });
                continue;
            }

            section.Cells.Add(new CommandCell
            {
                Title = result.Name,
                IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green),
                ShowArrow = false,
                Command = new Command(() =>
                {
                    weather.Add(result);
                    searchText = "";
                    searchResults = [];
                    this.Rebuild();
                })
            });
        }
        return section;
    }

    TableSection LeaguesSection(SportsService sports)
    {
        var section = Section(this.l.LeaguesTitle, this.l.LeaguesFooter);
        var followed = sports.Leagues.Select(l => l.Key).ToHashSet();
        foreach (var league in SportsLeague.All)
        {
            var key = league.Key;
            var cell = Switch(league.Name, "sportscourt.fill", Ui.Green, followed.Contains(key), on => sports.SetLeagueFollowed(key, on));
            SetLogoIcon(sports, league.Logo, cell);
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>
    /// A league's or team's logo on its row: straight away when it's loaded, otherwise set on the row in
    /// place when it arrives, so the page isn't built again once per logo. The row's own symbol stays if
    /// it can't be had.
    /// </summary>
    static async void SetLogoIcon(SportsService sports, string? url, CellBase cell)
    {
        if (url == null)
            return;
        var cached = sports.CachedLogo(url);
        if (cached != null)
        {
            cell.IconSource = SportsLogo.FromBytes(cached);
            return;
        }
        var bytes = await sports.LogoAsync(url);
        if (bytes != null)
            cell.IconSource = SportsLogo.FromBytes(bytes);
    }

    /// <summary>
    /// Your teams, then a box that suggests teams from the followed leagues as you type. A team is only
    /// ever added by picking a suggestion, so what's typed can't become a team ESPN doesn't know.
    /// </summary>
    TableSection TeamsSection(SportsService sports)
    {
        var favourites = sports.Favourites;
        var section = Section(this.l.MyTeams, favourites.Count == 0 ? this.l.NoTeams : this.l.TeamsFooter);

        // The box first, above the teams: its suggestions open below it and don't flip up when the window
        // runs out, so it has to sit high in the window however many teams there are.
        this.AddTeamPicker(section, sports, favourites);

        foreach (var team in favourites)
        {
            var remove = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                sports.ToggleFavourite(team);
                this.Rebuild();
            };
            var cell = new CustomCell { Title = team.Name, Description = SportsLeague.Find(team.League)?.Name ?? "", IconSource = Ui.SymbolSource("star.fill", 16, Ui.Yellow), IsSelectable = false, CustomContent = remove };
            SetLogoIcon(sports, team.Logo, cell);
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>Suggestion rows under the team box: enough to find a team, few enough to stay in view.</summary>
    const int TeamSuggestions = 6;

    /// <summary>
    /// The add-a-team box and its suggestions: teams from the followed leagues matching what's typed,
    /// each with its logo and league, the teams already yours left out. A click on one adds it, and so
    /// does Return for the first; typed text on its own never becomes a team.
    /// </summary>
    /// <remarks>
    /// The suggestions are rows of the table, not a list floating over it: a floating list closed as the
    /// box lost focus to the click meant for it, and ran off the bottom of the window. The rows are all
    /// built now and shown or hidden in place, since the AppKit head never draws rows added to a page
    /// already on screen (see <see cref="Optional"/>).
    /// </remarks>
    void AddTeamPicker(TableSection section, SportsService sports, IReadOnlyList<SportsTeam> favourites)
    {
        // The leagues' team lists, fetched now so the first letters typed have something to search.
        _ = sports.PreloadTeamsAsync();

        var box = new Entry
        {
            AutomationId = "TeamPicker",
            BackgroundColor = Colors.Transparent,
            Placeholder = this.l.TeamPlaceholder,
            PlaceholderColor = Ui.Secondary,
            TextColor = Ui.Text,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center
        };
        section.Cells.Add(new CustomCell
        {
            UseFullSize = true,
            IsSelectable = false,
            CustomContent = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
                ColumnSpacing = 10,
                Padding = new Thickness(14, 8),
                Children =
                {
                    new Image { Source = Ui.SymbolSource("magnifyingglass", 16, Ui.Secondary), WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center },
                    box.At(column: 1)
                }
            }
        });

        // Adds, never toggles, and only once per page: on the AppKit head the box sends Completed when it
        // loses focus to the click on a suggestion, so a click arrives as two picks, and a toggle undid
        // the first with the second.
        var picked = false;
        void Pick(SportsTeam team)
        {
            if (picked)
                return;
            picked = true;
            if (!sports.IsFavourite(team))
                sports.ToggleFavourite(team);
            this.Rebuild();
        }

        var shown = new SportsTeam?[TeamSuggestions];
        var rows = new CommandCell[TeamSuggestions];
        var show = new Action<bool>[TeamSuggestions];
        for (var i = 0; i < TeamSuggestions; i++)
        {
            var index = i;
            rows[i] = new CommandCell
            {
                ShowArrow = false,
                IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green),
                Command = new Command(() =>
                {
                    if (shown[index] is { } team)
                        Pick(team);
                })
            };
            show[i] = Optional(rows[i], false);
            section.Cells.Add(rows[i]);
        }

        var none = new LabelCell { IsSelectable = false, TitleColor = Ui.Secondary };
        var showNone = Optional(none, false);
        section.Cells.Add(none);

        var searches = 0;
        async void Search(string text)
        {
            var search = ++searches;
            var found = text.Trim().Length == 0 ? [] : await sports.SearchTeamsAsync(text);
            // Typing moved on while this one was out.
            if (search != searches)
                return;

            var teams = found.Where(t => favourites.All(f => f.Key != t.Key)).Take(TeamSuggestions).ToList();
            for (var i = 0; i < TeamSuggestions; i++)
            {
                var index = i;
                var team = index < teams.Count ? teams[index] : null;
                shown[index] = team;
                show[index](team != null);
                if (team != null)
                {
                    rows[index].Title = team.Name;
                    rows[index].Description = SportsLeague.Find(team.League)?.Name ?? "";
                    SetSuggestionLogo(sports, rows[index], team, () => shown[index]);
                }
            }
            none.Title = this.l.NoTeamCalledFormat(text.Trim());
            showNone(text.Trim().Length > 0 && teams.Count == 0);
        }

        var edits = 0;
        box.TextChanged += (_, e) =>
        {
            var edit = ++edits;
            var text = e.NewTextValue ?? "";
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
            {
                if (edit == edits)
                    Search(text);
            });
        };
        // Return adds the first suggestion - after a moment, because the same Completed also arrives when a
        // click on a suggestion takes the focus, and the team clicked must win over the first.
        box.Completed += (_, _) => this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(350), () =>
        {
            if (shown[0] is { } first)
                Pick(first);
        });
    }

    /// <summary>
    /// A suggestion's logo, set on its row when it arrives - unless typing has since put another team in
    /// that row, whose own logo is on its way.
    /// </summary>
    static async void SetSuggestionLogo(SportsService sports, CellBase row, SportsTeam team, Func<SportsTeam?> current)
    {
        var placeholder = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green);
        if (team.Logo == null)
        {
            row.IconSource = placeholder;
            return;
        }
        if (sports.CachedLogo(team.Logo) is { } cached)
        {
            row.IconSource = SportsLogo.FromBytes(cached);
            return;
        }
        row.IconSource = placeholder;
        var bytes = await sports.LogoAsync(team.Logo);
        if (bytes != null && current()?.Key == team.Key)
            row.IconSource = SportsLogo.FromBytes(bytes);
    }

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
