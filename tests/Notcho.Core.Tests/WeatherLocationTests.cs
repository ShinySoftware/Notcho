using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;
using Notcho.Services;
using Shiny;
using Shiny.Locations;

namespace Notcho.Core.Tests;

/// <summary>
/// "Use my location" always says how it's getting on: while the system is thinking, and when it says no, nothing, or
/// yes without knowing where this is. No place is ever found here, so no forecast is fetched.
/// </summary>
public sealed class WeatherLocationTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-weather-" + Guid.NewGuid().ToString("N"));
    readonly ChipStorage storage;
    readonly ServiceProvider provider;
    readonly FakeGps gps = new();
    readonly WeatherSettings settings;
    readonly WeatherService weather;

    public WeatherLocationTests()
    {
        Directory.CreateDirectory(this.folder);
        this.storage = new ChipStorage(Path.Combine(this.folder, "chips.db"), new NoLegacy());
        var services = new ServiceCollection();
        services.AddSingleton<IChipSettingsHost>(this.storage);
        services.AddNotchoChip(new WeatherChip());
        this.provider = services.BuildServiceProvider();
        this.settings = this.provider.GetRequiredService<WeatherSettings>();
        this.weather = new WeatherService(this.settings, TimeProvider.System, new NoGeocoder(), this.gps);
    }

    public void Dispose()
    {
        this.provider.Dispose();
        this.storage.Dispose();
        Directory.Delete(this.folder, recursive: true);
    }

    [Theory]
    [InlineData(AccessState.Unknown, LocationSearch.NoAnswer)]
    [InlineData(AccessState.Denied, LocationSearch.None)]
    [InlineData(AccessState.Available, LocationSearch.NotFound)]
    public async Task ItLooksThenSaysWhatCameOfIt(AccessState answer, LocationSearch expected)
    {
        _ = this.weather.UseMyLocationAsync();
        Assert.Equal(LocationSearch.Looking, this.weather.LocationSearch);

        var done = new TaskCompletionSource();
        this.weather.Changed += (_, _) =>
        {
            if (this.weather.LocationSearch != LocationSearch.Looking)
                done.TrySetResult();
        };
        this.gps.Answer(answer);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(expected, this.weather.LocationSearch);
    }

    [Fact]
    public void ItTurnsTheSettingOnAndAsksOnceHoweverOftenItsPressed()
    {
        this.settings.WeatherUseCurrentLocation = false;
        _ = this.weather.UseMyLocationAsync();
        _ = this.weather.UseMyLocationAsync();
        Assert.True(this.settings.WeatherUseCurrentLocation);
        Assert.Equal(1, this.gps.Asked);
    }

    [Theory]
    [InlineData(LocationSearch.NoAnswer, AccessState.Unknown)]
    [InlineData(LocationSearch.NoAnswer, AccessState.Denied)]
    [InlineData(LocationSearch.None, AccessState.Denied)]
    [InlineData(LocationSearch.None, AccessState.NotSupported)]
    [InlineData(LocationSearch.NotFound, AccessState.Available)]
    public void OnLinuxEveryProblemCanBeTriedAgainAndHasHelp(LocationSearch search, AccessState status)
    {
        var problem = WeatherService.ProblemFor(search, status, linux: true);
        Assert.NotNull(problem);
        Assert.True(problem.CanRetry);
        Assert.NotNull(problem.Help);
        // Only a service that's stuck is put right by starting it again.
        Assert.Equal(search == LocationSearch.NoAnswer, problem.Command != null);
        Assert.NotEqual(problem.Text, WeatherService.ProblemFor(search, status, linux: false)!.Text);
    }

    [Theory]
    [InlineData(LocationSearch.Looking, AccessState.Denied)]
    [InlineData(LocationSearch.None, AccessState.Unknown)]
    [InlineData(LocationSearch.None, AccessState.Available)]
    public void NothingIsWrongWhileItLooksOrBeforeItsAsked(LocationSearch search, AccessState status)
        => Assert.Null(WeatherService.ProblemFor(search, status, linux: true));

    /// <summary>Keeps whoever asks waiting until told the answer, and never knows where it is.</summary>
    sealed class FakeGps : IGpsManager
    {
        readonly TaskCompletionSource<AccessState> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        AccessState status = AccessState.Unknown;

        public int Asked { get; private set; }

        public void Answer(AccessState state)
        {
            this.status = state;
            this.answer.SetResult(state);
        }

        public event EventHandler<GpsReading>? GpsReadingReceived { add { } remove { } }
        public GpsRequest? CurrentListener => null;
        public AccessState GetCurrentStatus(GpsRequest request) => this.status;

        public Task<AccessState> RequestAccess(GpsRequest request)
        {
            this.Asked++;
            return this.answer.Task;
        }

        public Task<GpsReading?> GetLastReading(TimeSpan? timeout = null) => Task.FromResult<GpsReading?>(null);
        public Task StartListener(GpsRequest request) => Task.FromException(new InvalidOperationException("Nowhere"));
        public Task StopListener() => Task.CompletedTask;
    }

    sealed class NoLegacy : ILegacySettings
    {
        public System.Text.Json.Nodes.JsonNode? Read(string key, SettingKind kind) => null;
    }

    sealed class NoGeocoder : IGeocoder
    {
        public bool IsSupported => false;
        public Task<IReadOnlyList<Shiny.Locations.Placemark>> ReverseGeocode(Position position, CancellationToken cancelToken = default) => Task.FromResult<IReadOnlyList<Shiny.Locations.Placemark>>([]);
    }
}
