using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// AirPlay: how the receiver is doing, with a switch to turn it off (or on, when it's off), the code a device is
/// asking for (big), then a card for each device mirroring, with a screenshot, recording (its length ticking in
/// place), keep on top, the window's size and disconnect. Built again whenever the receiver starts or stops, or a
/// device comes, goes or changes.
/// </summary>
sealed class AirPlayTab : VerticalStackLayout, ILiveView
{
    readonly AirPlayService receiver;
    readonly AirPlaySettings settings;
    readonly AirPlayTabLocalized l;
    readonly List<(AirPlayDevice Device, Label Label)> recordings = [];

    public AirPlayTab(AirPlayService receiver, AirPlaySettings settings, Action openSettings, AirPlayTabLocalized l)
    {
        this.receiver = receiver;
        this.settings = settings;
        this.l = l;
        this.Spacing = 8;

        if (!settings.AirPlayEnabled)
        {
            this.Children.Add(Ui.Card(new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new HorizontalStackLayout { Spacing = 8, Children = { Ui.Symbol("airplayvideo", 16, Ui.Blue), Ui.Label(l.Title, 16, bold: true) } },
                    TabParts.Wrapped(Ui.Label(l.Intro, 12, color: Ui.Secondary)),
                    new HorizontalStackLayout { Spacing = 8, Children = { Ui.Chip(l.TurnOn, () => settings.AirPlayEnabled = true, selected: true, symbol: "power", id: "AirPlayTurnOn"), Ui.Chip(l.Settings, openSettings, symbol: "gearshape.fill") } }
                }
            }, new Thickness(14, 12)));
            return;
        }

        // The status stays at the top, code or not, so the receiver can always be turned off from here.
        this.Children.Add(this.Status(openSettings));
        if (receiver.Code is { } code)
            this.Children.Add(this.CodeCard(code));

        foreach (var device in receiver.Devices)
            this.Children.Add(this.DeviceCard(device));
    }

    /// <summary>The code a device is asking for, as big as it'll go: it's typed on the device from across the room.</summary>
    View CodeCard(string code) => Ui.Card(new VerticalStackLayout
    {
        Spacing = 4,
        Children =
        {
            Ui.Caption(this.l.CodeCaption).Centered(),
            Ui.Label(string.Join(" ", code.ToCharArray()), 40, bold: true).Centered(),
            TabParts.Wrapped(Ui.Label(this.l.CodeHint, 11, color: Ui.Secondary).Centered())
        }
    }, new Thickness(14, 12));

    View Status(Action openSettings)
    {
        string text;
        if (this.receiver.Error is { } error)
            text = this.l.ErrorFormat(error);
        else if (this.receiver.IsHelperMissing)
            text = this.l.HelperMissing;
        else if (!this.receiver.IsRunning)
            text = this.l.Starting;
        else if (this.receiver.Devices.Count == 0)
            text = this.l.WaitingFormat(this.receiver.AdvertisedName ?? "Notcho");
        else
            text = this.l.ListedFormat(this.receiver.AdvertisedName ?? "Notcho");

        var row = new Grid { ColumnSpacing = 10, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)] };
        row.Children.Add(Ui.Symbol("airplayvideo", 18, this.receiver.IsRunning ? Ui.Blue : Ui.Tertiary).CenteredVertically().At(column: 0));
        row.Children.Add(TabParts.Wrapped(Ui.Label(text, 12, color: Ui.Secondary)).CenteredVertically().At(column: 1));
        // Turning it off stops advertising and drops every device, as Settings' switch does.
        row.Children.Add(Ui.Chip(this.l.TurnOff, () => this.settings.AirPlayEnabled = false, symbol: "power", id: "AirPlayTurnOff").CenteredVertically().At(column: 2));
        row.Children.Add(Ui.SymbolButton("gearshape.fill", openSettings, 13, Ui.Secondary, this.l.Settings).CenteredVertically().At(column: 3));
        return Ui.Card(row, new Thickness(12, 10));
    }

    View DeviceCard(AirPlayDevice device)
    {
        var size = device.Window?.PictureSize is { } picture ? $"{picture.Width} × {picture.Height}" : this.l.Connecting;
        var heading = new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Symbol(Symbol(device.Model), 16, Ui.Blue).CenteredVertically(),
                Ui.Label(device.Name, 14, bold: true).CenteredVertically(),
                Ui.Label(size, 11, color: Ui.Tertiary).CenteredVertically()
            }
        };

        var record = Ui.Chip(device.IsRecording ? Elapsed(device.RecordingElapsed) : this.l.Record, () => _ = this.receiver.ToggleRecordingAsync(device), selected: device.IsRecording, tint: Ui.Red, symbol: device.IsRecording ? "stop.fill" : "record.circle", id: "AirPlayRecord");
        if (device.IsRecording && record is Border { Content: HorizontalStackLayout chip } && chip.Children.OfType<Label>().FirstOrDefault() is { } label)
            this.recordings.Add((device, label));

        var actions = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Ui.Chip(this.l.Screenshot, () => _ = this.receiver.ScreenshotAsync(device), symbol: "camera.fill", id: "AirPlayScreenshot"),
                record,
                Ui.Chip(this.l.OnTop, () => this.receiver.ToggleKeepOnTop(device), selected: device.KeepOnTop, symbol: "pin.fill", id: "AirPlayOnTop"),
                Ui.Chip(this.l.Disconnect, () => this.receiver.Disconnect(device), tint: Ui.Red, symbol: "xmark", id: "AirPlayDisconnect")
            }
        };
        var sizes = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Ui.Caption(this.l.Size).CenteredVertically(),
                Ui.Chip(this.l.SizeFit, () => this.receiver.Resize(device, AirPlayWindowSize.Fit), id: "AirPlaySizeFit"),
                Ui.Chip(this.l.SizeHalf, () => this.receiver.Resize(device, AirPlayWindowSize.Half), id: "AirPlaySizeHalf"),
                Ui.Chip(this.l.SizeActual, () => this.receiver.Resize(device, AirPlayWindowSize.Actual), id: "AirPlaySizeActual")
            }
        };

        var stack = new VerticalStackLayout { Spacing = 8, Children = { heading, actions, sizes } };
        if (device.Problem is { } problem)
            stack.Children.Add(TabParts.Wrapped(Ui.Label(problem, 11, color: Ui.Orange)));
        return Ui.Card(stack, new Thickness(12, 10));
    }

    /// <summary>An SF Symbol for the device's model.</summary>
    static string Symbol(string model) => model switch
    {
        _ when model.StartsWith("iPad", StringComparison.Ordinal) => "ipad",
        _ when model.StartsWith("Mac", StringComparison.Ordinal) => "laptopcomputer",
        _ when model.StartsWith("AppleTV", StringComparison.Ordinal) => "appletv",
        _ => "iphone"
    };

    static string Elapsed(TimeSpan time) => time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    public void Tick()
    {
        foreach (var (device, label) in this.recordings)
            label.Text = Elapsed(device.RecordingElapsed);
    }
}
