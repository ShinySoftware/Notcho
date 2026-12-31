using System.Globalization;
using Notcho.Pages;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Uptime tab: a row per watch, its dot green, orange or red, its name and what's up with it (with its kind, for
/// anything but a page), a line of its recent response times, the last of them, when it was checked and its certificate's
/// days left. A click on a page's row opens it; any other checks it again. Check now and the way to Settings at the top,
/// and under the list a chip for each kind of watch, which opens Settings with that kind ready to add (the address is
/// typed there, where every head can take it, and saved by Save or Return).
/// </summary>
sealed class UptimeTab : VerticalStackLayout
{
    readonly ILauncher launcher;
    const double ListHeight = 330;
    const double RowHeight = 40;

    readonly UptimeService uptime;
    readonly UptimeTabLocalized l;

    readonly UptimeChipLocalized words;

    public UptimeTab(UptimeService uptime, Action openSettings, UptimeTabLocalized l, UptimeChipLocalized words, ILauncher launcher)
    {
        this.launcher = launcher;
        this.uptime = uptime;
        this.l = l;
        this.words = words;
        this.Spacing = 10;

        var watches = uptime.Watches;
        if (watches.Count == 0)
        {
            this.Children.Add(TabParts.Empty("waveform.path.ecg", Ui.Green, l.Uptime, l.EmptyText, l.AddInSettings, openSettings));
            this.Children.Add(this.AddRow(openSettings));
            return;
        }

        var wrong = uptime.Wrong().Count;
        var summary = wrong == 0 ? l.AllUp : l.WrongFormat(wrong);
        var header = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 6,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        Ui.Symbol("waveform.path.ecg", 13, wrong == 0 ? Ui.Green : Ui.Red),
                        Ui.Label(summary, 12, bold: true, color: wrong == 0 ? Ui.Green : Ui.Red)
                    }
                }.At(column: 0),
                Ui.SymbolButton("arrow.clockwise", () => uptime.CheckNow(), 13, Ui.Secondary, l.CheckNow, Ui.Raised, new Thickness(7, 5)).At(column: 1),
                Ui.SymbolButton("square.and.pencil", openSettings, 13, Ui.Secondary, TabParts.Text.ChooseInSettings, Ui.Raised, new Thickness(7, 5)).At(column: 2)
            }
        };
        this.Children.Add(header);

        var rows = new VerticalStackLayout { Spacing = 2 };
        foreach (var watch in watches)
            rows.Children.Add(this.Row(watch));
        var height = Math.Min(ListHeight, watches.Count * (RowHeight + 14) + 12);
        this.Children.Add(Ui.Card(GrowingList.Attach(this, rows, height), new Thickness(6, 6)));
        this.Children.Add(this.AddRow(openSettings));
    }

    /// <summary>A chip for each kind of watch that's typed in by an address (all but the certificate alone, which is in Settings).</summary>
    View AddRow(Action openSettings)
    {
        var label = Ui.Label(this.l.Add, 11, color: Ui.Tertiary);
        label.VerticalOptions = LayoutOptions.Center;
        var row = new HorizontalStackLayout { Spacing = 6, Children = { label } };
        foreach (var kind in UptimeWatch.Kinds.Where(k => k != UptimeKind.Certificate))
            row.Children.Add(Ui.Chip(UptimeWords.KindName(this.words, kind), () =>
            {
                UptimePage.AddKind = kind;
                openSettings();
            }, symbol: UptimeWords.Symbol(kind), id: "Uptime add " + UptimeWatch.KindName(kind)));
        return row;
    }

    /// <summary>The colour a watch's health shows in.</summary>
    public static Color Tint(UptimeHealth health) => health switch
    {
        UptimeHealth.Up => Ui.Green,
        UptimeHealth.Failing or UptimeHealth.Expiring => Ui.Orange,
        UptimeHealth.Certificate or UptimeHealth.Down => Ui.Red,
        _ => Ui.Tertiary
    };

    View Row(UptimeWatch watch)
    {
        var assessment = this.uptime.Assess(watch);
        var history = this.uptime.History(watch.Id);
        var tint = Tint(assessment.Health);
        var checking = this.uptime.IsChecking(watch.Id);

        var names = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Label(watch.Title, 13, bold: true),
                Ui.Label(checking && assessment.Last == null ? this.l.Checking : this.Says(watch, assessment), 11, color: assessment.IsWrong || assessment.Health == UptimeHealth.Failing ? tint : Ui.Secondary)
            }
        };

        var times = history.Where(r => r.Took != null).Select(r => r.Took!.Value.TotalMilliseconds).ToList();
        var spark = new SparklineDrawable { Line = tint, Values = times };

        var details = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                End(Ui.Label(assessment.Last?.Took is { } took ? this.l.MillisecondsFormat(took.TotalMilliseconds.ToString("0", CultureInfo.CurrentCulture)) : "–", 12, bold: true)),
                End(Ui.Label(this.Checked(assessment.Last), 10, color: Ui.Tertiary))
            }
        };

        var grid = new Grid
        {
            ColumnSpacing = 10,
            HeightRequest = RowHeight,
            ColumnDefinitions = [new ColumnDefinition(new GridLength(14)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(90)), new ColumnDefinition(new GridLength(80))],
            Children =
            {
                Ui.Symbol("circle.fill", 9, tint).At(column: 0),
                names.At(column: 1),
                Drawing.View(spark, 90, 24).At(column: 2),
                details.At(column: 3)
            }
        };

        var description = this.l.RowDescriptionFormat(watch.Title, this.Says(watch, assessment));
        return TabParts.Row(grid, () =>
        {
            if (watch.Kind == UptimeKind.Page)
                TabParts.Open(this.launcher, watch.Target);
            else
                this.uptime.CheckNow(watch.Id);
        }, description);
    }

    /// <summary>The line under a watch's name: what's wrong, or where it is and its certificate's days.</summary>
    string Says(UptimeWatch watch, UptimeAssessment assessment)
    {
        var last = assessment.Last;
        var why = last == null ? this.l.NotChecked
            : last.Up ? this.l.Up
            : last.Problem switch
            {
                UptimeProblem.Timeout => this.l.TimedOut,
                UptimeProblem.Status => this.l.StatusFormat(last.Status ?? 0),
                UptimeProblem.MissingText => this.l.TextMissing,
                UptimeProblem.Refused => this.l.Refused,
                UptimeProblem.NoAddress => this.l.NoAddress,
                UptimeProblem.WrongAddress => this.l.WrongAddress,
                UptimeProblem.NotAllowed => this.l.PingNotAllowed,
                _ => this.l.Unreachable
            };
        if (watch.Kind != UptimeKind.Page)
            why = $"{UptimeWords.KindName(this.words, watch.Kind)} · {why}";
        var certificate = assessment.Health == UptimeHealth.Certificate && assessment.CertificateDays is >= 0 ? this.l.Untrusted
            : assessment.CertificateDays is { } days ? (days < 0 ? this.l.Expired : this.l.CertificateDaysFormat(days))
            : null;
        return certificate == null ? why : $"{why} · {certificate}";
    }

    static Label End(Label label)
    {
        label.HorizontalTextAlignment = TextAlignment.End;
        return label;
    }

    string Checked(UptimeResult? last) => last == null ? "" : TabParts.Age(DateTimeOffset.UtcNow - last.At);
}
