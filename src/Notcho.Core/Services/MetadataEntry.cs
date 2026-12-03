using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Editing a file's metadata before it converts. The notch window never takes the keyboard, so it's a small form
/// in the shared quick entry popup (see <see cref="EntryWindow"/>): the fields the file's kind can have written,
/// when it was taken, and whether to keep where. Return or Save keeps the changes for the conversion; Escape,
/// Cancel or clicking away closes it.
/// </summary>
[Singleton]
public sealed class MetadataEntry
{
    const double LabelWidth = 76;

    readonly IQuickEntryService quickEntry;
    readonly ConverterService converter;

    public MetadataEntry(IQuickEntryService quickEntry, ConverterService converter)
    {
        this.quickEntry = quickEntry;
        this.converter = converter;
    }

    public void Show(ConvertItem item) => EntryWindow.Show(this.quickEntry, 460, () => this.Form(item));

    View Form(ConvertItem item)
    {
        var before = item.Metadata ?? new FileMetadata();
        var start = item.EditedMetadata ?? before;
        var fields = ConverterMetadata.Fields(item.Kind);

        var form = new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(18, 16),
            BackgroundColor = Ui.Surface
        };
        var name = Ui.Label(item.Name, 15, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        form.Children.Add(Ui.Caption("Metadata"));
        form.Children.Add(name);

        var boxes = new List<(MetadataField Field, Entry Box)>();
        foreach (var field in fields.Where(f => f != MetadataField.Date))
        {
            var box = Field(ConverterMetadata.Get(start, field));
            boxes.Add((field, box));
            form.Children.Add(Row(ConverterMetadata.Label(field, item.Kind), box));
        }

        // A date is changed only when the pickers are touched, so one with seconds (or none at all) isn't rounded or invented.
        var dateTouched = false;
        var day = new DatePicker { Date = start.Date ?? DateTime.Today, Format = "ddd d MMM yyyy", TextColor = Ui.Text, VerticalOptions = LayoutOptions.Center };
        var clock = new TimePicker { Time = start.Date?.TimeOfDay ?? TimeSpan.FromHours(12), Format = "t", TextColor = Ui.Text, VerticalOptions = LayoutOptions.Center };
        day.PropertyChanged += (_, e) => dateTouched |= e.PropertyName == nameof(DatePicker.Date);
        clock.PropertyChanged += (_, e) => dateTouched |= e.PropertyName == nameof(TimePicker.Time);
        if (fields.Contains(MetadataField.Date))
            form.Children.Add(Row(ConverterMetadata.Label(MetadataField.Date, item.Kind), new HorizontalStackLayout { Spacing = 8, Children = { day, clock } }));

        var keepLocation = new Switch { IsToggled = start.HasLocation, OnColor = Ui.Orange, VerticalOptions = LayoutOptions.Center };
        if (before.HasLocation)
        {
            form.Children.Add(Row("Location", new HorizontalStackLayout
            {
                Spacing = 8,
                Children = { keepLocation, Ui.Label("Keep where it was taken", 13, color: Ui.Secondary).CenteredVertically() }
            }));
        }
        if (before.Device != null)
            form.Children.Add(Row("Camera", Ui.Label(before.Device, 13, color: Ui.Secondary)));

        void Save()
        {
            var edited = boxes.Aggregate(start, (m, b) => ConverterMetadata.With(m, b.Field, b.Box.Text));
            var date = dateTouched ? (day.Date?.Date ?? DateTime.Today) + (clock.Time ?? TimeSpan.Zero) : start.Date;
            edited = edited with { Date = date, HasLocation = before.HasLocation && keepLocation.IsToggled };
            this.converter.Edit(item.Id, edited);
            this.quickEntry.Hide();
        }

        foreach (var (_, box) in boxes)
            box.Completed += (_, _) => Save();
        if (boxes.Count > 0)
        {
            var first = boxes[0].Box;
            first.Loaded += (_, _) => first.Dispatcher.Dispatch(() => first.Focus());
        }

        form.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip("Cancel", this.quickEntry.Hide),
                Ui.Chip("Save", Save, selected: true, symbol: "checkmark")
            }
        });
        return form;
    }

    static Entry Field(string? text) => new()
    {
        Text = text,
        Placeholder = "None",
        FontSize = 13,
        TextColor = Ui.Text,
        PlaceholderColor = Ui.Tertiary
    };

    /// <summary>A label down the left, the control beside it.</summary>
    static Grid Row(string label, View control) => new()
    {
        ColumnSpacing = 10,
        ColumnDefinitions = [new ColumnDefinition(LabelWidth), new ColumnDefinition(GridLength.Star)],
        Children =
        {
            Ui.Label(label, 13, color: Ui.Secondary).CenteredVertically().At(column: 0),
            control.At(column: 1)
        }
    };
}
