using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// What Notcho itself offers the side notches, as only it knows the tabs and the items: any tab that can be a desktop
/// widget, drawn at the side's width (<c>tab.&lt;tab id&gt;</c>), and the readings, the plate's tiles stacked down the side
/// (<c>readings</c>). The side knows neither: they're <see cref="ISideShelf"/>s like a chip's.
/// </summary>
/// <remarks>Registered by <c>chip.SideShelves</c> alone, never <c>[Singleton]</c> as well, or it would offer everything twice.</remarks>
public sealed class CoreSideShelves : ISideShelfSource
{
    /// <summary>The readings shelf's id (saved as an edge's pick: never renamed).</summary>
    public const string ReadingsId = "readings";

    /// <summary>A tab's shelf's id, by the tab's (saved as an edge's pick: never renamed).</summary>
    public static string TabShelfId(string tab) => "tab." + tab.ToLowerInvariant();

    readonly IServiceProvider services;
    readonly Dictionary<string, TabShelf> tabs = [];
    ReadingsShelf? readings;

    public CoreSideShelves(IServiceProvider services) => this.services = services;

    public IReadOnlyList<ISideShelf> Shelves
    {
        get
        {
            var registry = this.services.GetRequiredService<ChipRegistry>();
            var factory = this.services.GetRequiredService<TabFactory>();
            this.readings ??= new ReadingsShelf(this.services);
            var offered = new List<ISideShelf> { this.readings };
            foreach (var info in registry.AvailableTabs().Where(t => factory.CanBeWidget(t.Id)).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                if (!this.tabs.TryGetValue(info.Id, out var shelf))
                {
                    shelf = new TabShelf(info, this.services);
                    this.tabs[info.Id] = shelf;
                }
                offered.Add(shelf);
            }
            return offered;
        }
    }

    /// <summary>
    /// A tab in a side: built as a desktop widget's is (<see cref="TabFactory.Build"/>), refreshed as it opens and every
    /// minute it's out, and made again when its services say it changed, only while it's out.
    /// </summary>
    sealed class TabShelf : ISideShelf
    {
        static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(1);

        readonly NotchTabInfo info;
        readonly IServiceProvider services;
        IDisposable? watch;
        IDispatcherTimer? refresh;
        bool queued;

        public TabShelf(NotchTabInfo info, IServiceProvider services)
        {
            this.info = info;
            this.services = services;
        }

        public string Id => TabShelfId(this.info.Id);

        public string Name => this.info.Name;

        public string Symbol => this.info.Symbol;

        public int Order => 200;

        public event EventHandler? Changed;

        public View Create(SideShelfContext context)
        {
            var factory = this.services.GetRequiredService<TabFactory>();
            var chips = this.services.GetRequiredService<ChipRegistry>();
            var notches = this.services.GetRequiredService<INotches>();
            if (this.watch == null)
            {
                // Opening it is the tab opening: what it shows is fetched and seen again, as the panel does.
                chips.Tab(this.info.Id)?.Options.OnOpen?.Invoke(this.services);
                factory.Refresh(this.info.Id);
                this.watch = factory.Watch(this.info.Id, this.Queue);
                this.refresh = this.services.GetRequiredService<IDispatcher>().CreateTimer();
                this.refresh.Interval = RefreshEvery;
                this.refresh.Tick += (_, _) => factory.Refresh(this.info.Id);
                this.refresh.Start();
            }
            var open = context.OpenTab ?? notches.OpenPinned;
            var body = factory.Build(this.info.Id, new TabHost(() => notches.OpenSettings(), this.Queue, context.Close) { OpenTab = tab => { context.Close(); open(tab); } });
            body.WidthRequest = context.Width;
            // A tab's root is never a scroller: the panel puts it in one, and so does the side.
            return new ScrollView { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Never, HeightRequest = context.Height };
        }

        /// <summary>Made again once the current burst of changes is done.</summary>
        void Queue()
        {
            if (this.queued || this.watch == null)
                return;
            this.queued = true;
            this.services.GetRequiredService<IDispatcher>().Dispatch(() =>
            {
                this.queued = false;
                if (this.watch != null)
                    this.Changed?.Invoke(this, EventArgs.Empty);
            });
        }

        public void Closed()
        {
            this.watch?.Dispose();
            this.watch = null;
            this.refresh?.Stop();
            this.refresh = null;
        }
    }

    /// <summary>
    /// The readings: the plate's tiles (Settings ▸ Plate's, in its order), stacked down the side at the plate's largest, each
    /// opening its tab; ticked every second in place as the plate is, and made again when one changes shape.
    /// </summary>
    sealed class ReadingsShelf : ISideShelf
    {
        static readonly NotchFill Clear = new(NotchFillKind.Color, Colors.Transparent, Colors.Transparent);

        readonly IServiceProvider services;
        readonly CoreSideShelvesLocalized l;
        IReadOnlyList<NotchItem>? items;
        string? shownKey;
        bool open;

        public ReadingsShelf(IServiceProvider services)
        {
            this.services = services;
            this.l = services.GetRequiredService<CoreSideShelvesLocalized>();
        }

        public string Id => ReadingsId;

        public string Name => this.l.Readings;

        public string Symbol => "gauge.with.dots.needle.50percent";

        public int Order => 30;

        public event EventHandler? Changed;

        IReadOnlyList<NotchItem> Items()
        {
            if (this.items == null)
            {
                this.items = this.services.GetRequiredService<ChipRegistry>().Items();
                foreach (var item in this.items)
                    item.Changed += (_, _) => this.ItemChanged();
            }
            return this.items;
        }

        PlateContext Context(Action<string> openTab)
        {
            var settings = this.services.GetRequiredService<AppSettings>();
            var all = this.Items();
            return new PlateContext(
                PlateSize.Large,
                Floating: false,
                Vertical: true,
                Clear,
                settings.PlateTileBackgrounds,
                NotchoPlate.Shown(all, settings.PlateItems),
                all.Where(i => i.PlateBadge).OrderBy(i => i.PlateBadgeOrder).ToList(),
                all.Where(i => i.PlateStandsInFor != null).ToList(),
                (tab, _) => openTab(tab),
                () => this.services.GetRequiredService<INotches>().OpenSettings("Plate"));
        }

        public View Create(SideShelfContext context)
        {
            this.open = true;
            var notches = this.services.GetRequiredService<INotches>();
            var open = context.OpenTab ?? notches.OpenPinned;
            var plate = this.Context(tab => { context.Close(); open(tab); });
            foreach (var item in plate.Items)
                item.Refresh(null);
            this.shownKey = PlateView.Key(plate);
            var view = PlateView.Create(plate);
            view.WidthRequest = context.Width;
            return new ScrollView { Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Never, HeightRequest = context.Height };
        }

        /// <summary>A tile's shape changed while the side's out: made again (what only ticks is ticked in place).</summary>
        void ItemChanged()
        {
            if (!this.open)
                return;
            this.services.GetRequiredService<IDispatcher>().Dispatch(() =>
            {
                if (!this.open || PlateView.Key(this.Context(_ => { })) == this.shownKey)
                    return;
                this.Changed?.Invoke(this, EventArgs.Empty);
            });
        }

        public void Closed() => this.open = false;
    }
}
