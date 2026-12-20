using Shiny;

namespace Notcho.Services;

/// <summary>
/// Every plate: today's (<see cref="First"/>, its settings as they always were) and those added beside it in Settings ▸
/// Plate, each a <see cref="NotchoPlate"/> of its own over its line in <see cref="AppSettings.AddedPlates"/>, opened and
/// closed as the list changes, here or on a computer it syncs with.
/// </summary>
[Singleton]
public sealed class NotchoPlates(NotchoPlate first, AppSettings settings, IDispatcher dispatcher)
{
    readonly Dictionary<string, NotchoPlate> added = [];
    IReadOnlyList<Chips.NotchTabInfo> available = [];
    bool started;
    bool reconcileQueued;

    /// <summary>Today's plate.</summary>
    public NotchoPlate First => first;

    /// <summary>Every plate's settings, today's first, then the added ones in the order they were added.</summary>
    public IReadOnlyList<IPlateSettings> All
        => [first.Settings, .. PlateSettings.AddedIds(settings.AddedPlates).Select(id => (IPlateSettings)new AddedPlateSettings(settings, id))];

    /// <summary>A plate's settings by id: today's for one that's gone.</summary>
    public IPlateSettings Get(string id) => this.All.FirstOrDefault(p => p.Id == id) ?? first.Settings;

    public void Start(IReadOnlyList<Chips.NotchTabInfo> tabs)
    {
        if (this.started)
            return;
        this.started = true;
        this.available = tabs;
        first.Start(tabs);
        if (!first.IsSupported)
            return;
        settings.Changed += (_, key) =>
        {
            if (key is nameof(AppSettings.AddedPlates) or nameof(AppSettings.AddedPlatePlaces))
                this.QueueReconcile();
        };
        this.Reconcile();
    }

    void QueueReconcile()
    {
        if (this.reconcileQueued)
            return;
        this.reconcileQueued = true;
        dispatcher.Dispatch(() =>
        {
            this.reconcileQueued = false;
            this.Reconcile();
        });
    }

    /// <summary>A plate for each line, and none for a line that's gone.</summary>
    void Reconcile()
    {
        var ids = PlateSettings.AddedIds(settings.AddedPlates);
        foreach (var gone in this.added.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            this.added[gone].Stop();
            this.added.Remove(gone);
        }
        // Added on another computer: given a place on this one, clear of the plates already here, before it opens.
        var placeless = ids.Where(id => !PlateSettings.AddedIds(settings.AddedPlatePlaces).Contains(id)).ToList();
        foreach (var id in placeless)
            this.Place(id);
        foreach (var id in ids.Where(id => !this.added.ContainsKey(id)))
        {
            var plate = first.For(new AddedPlateSettings(settings, id));
            // Its gear opens Settings ▸ Plate on this plate.
            plate.OpenSettings = () =>
            {
                SettingsPage.EditPlate(id);
                first.OpenSettings?.Invoke();
            };
            this.added[id] = plate;
            plate.Start(this.available);
        }
    }

    void Place(string id)
    {
        var (edge, position) = PlateSettings.PlaceForNew(this.All.Where(p => p.Id != id));
        settings.AddedPlatePlaces = PlateSettings.Replace(settings.AddedPlatePlaces, id, $"{id}||{edge}|{position}|{PlateWindowMode.KeepClear}|{PlateSize.Medium}");
    }

    /// <summary>Adds a plate, on, where there's room, with the tiles today's plate starts with. Its id.</summary>
    public string Add()
    {
        var id = PlateSettings.NextId(PlateSettings.AddedIds(settings.AddedPlates));
        // Its place first, so it opens there.
        this.Place(id);
        var tiles = String.Join(',', settings.PlateDefaults(settings.PeekItems));
        settings.AddedPlates = PlateSettings.Replace(settings.AddedPlates, id, $"{id}|1|1|1|150|500|{tiles}|{NotchFill.Frosted.Serialize()}");
        return id;
    }

    /// <summary>Takes an added plate away, here and on every computer it syncs with. Today's plate is only turned off.</summary>
    public void Remove(string id)
    {
        if (id == PlateSettings.FirstId)
        {
            first.Settings.On = false;
            return;
        }
        settings.AddedPlates = settings.AddedPlates.Where(l => l.Split('|')[0] != id).ToList();
        settings.AddedPlatePlaces = settings.AddedPlatePlaces.Where(l => l.Split('|')[0] != id).ToList();
    }

    /// <summary>Where every plate is (for DevFlow).</summary>
    public string Describe() => String.Join("\n", new[] { $"{PlateSettings.FirstId}: {first.Describe()}" }
        .Concat(this.added.Select(kv => $"{kv.Key}: {kv.Value.Describe()}")));
}
