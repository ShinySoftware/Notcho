using Notcho.Services;
using Shiny.DocumentConvert;
using Shiny.ImageConvert;
using Shiny.MovieConvert;

namespace Notcho.Metadata.Tests;

public class ConverterMetadataTests
{
    static readonly FileMetadata Photo = new()
    {
        Author = "Allan",
        Description = "The harbour",
        Copyright = "(c) Allan",
        Date = new DateTime(2024, 5, 3, 14, 22, 9),
        HasLocation = true,
        Device = "Apple iPhone 15 Pro"
    };

    [Fact]
    public void An_unchanged_edit_leaves_every_value_alone()
    {
        var change = ConverterMetadata.ToImage(Photo, Photo);

        Assert.Null(change.Artist);
        Assert.Null(change.Description);
        Assert.Null(change.Copyright);
        Assert.Null(change.DateTaken);
        Assert.False(change.RemoveLocation);
    }

    [Fact]
    public void A_cleared_field_is_removed_and_a_changed_one_written()
    {
        var edited = ConverterMetadata.With(ConverterMetadata.With(Photo, MetadataField.Author, "  "), MetadataField.Description, " The bay ");

        var change = ConverterMetadata.ToImage(Photo, edited);

        Assert.Equal("", change.Artist);
        Assert.Equal("The bay", change.Description);
        Assert.Null(change.Copyright);
    }

    [Fact]
    public void Turning_the_location_off_removes_it()
    {
        var change = ConverterMetadata.ToMovie(Photo, Photo with { HasLocation = false });

        Assert.True(change.RemoveLocation);
    }

    [Fact]
    public void A_new_date_is_written_and_an_unchanged_one_left()
    {
        var later = Photo with { Date = new DateTime(2025, 1, 1, 9, 0, 0) };

        Assert.Equal(later.Date, ConverterMetadata.ToImage(Photo, later).DateTaken);
        Assert.Null(ConverterMetadata.ToDocument(Photo, Photo).Created);
        Assert.Equal(later.Date, ConverterMetadata.ToMovie(Photo, later).CreationDate?.DateTime);
    }

    [Fact]
    public void Remove_location_is_offered_only_when_there_is_one()
    {
        var with = ConverterMetadata.Choices(ConvertKind.Image, Photo, canRemoveAll: true);
        var without = ConverterMetadata.Choices(ConvertKind.Image, Photo with { HasLocation = false }, canRemoveAll: true);

        Assert.Equal([MetadataChoice.Keep, MetadataChoice.RemoveLocation, MetadataChoice.RemoveAll, MetadataChoice.Edit], with);
        Assert.Equal([MetadataChoice.Keep, MetadataChoice.RemoveAll, MetadataChoice.Edit], without);
    }

    [Fact]
    public void A_picture_has_no_title_and_a_document_no_copyright()
    {
        Assert.DoesNotContain(MetadataField.Title, ConverterMetadata.Fields(ConvertKind.Image));
        Assert.DoesNotContain(MetadataField.Copyright, ConverterMetadata.Fields(ConvertKind.Document));
        Assert.Empty(ConverterMetadata.Fields(ConvertKind.Unknown));
    }

    [Fact]
    public void The_summary_leads_with_the_location()
    {
        Assert.Equal("Has its location · Apple iPhone 15 Pro · 3 May 2024 · by Allan", ConverterMetadata.Summary(Photo, ConvertKind.Image));
        Assert.Equal("No location", ConverterMetadata.Summary(new FileMetadata(), ConvertKind.Movie));
        Assert.Equal("No metadata", ConverterMetadata.Summary(new FileMetadata(), ConvertKind.Document));
    }

    [Theory]
    [InlineData("Canon", "Canon EOS R5", "Canon EOS R5")]
    [InlineData("Apple", "iPhone 15 Pro", "Apple iPhone 15 Pro")]
    [InlineData(null, "Pixel 8", "Pixel 8")]
    [InlineData("SONY", " ", "SONY")]
    [InlineData(null, null, null)]
    public void The_device_names_the_make_once(string? make, string? model, string? expected)
        => Assert.Equal(expected, ConverterMetadata.Device(make, model));

    [Fact]
    public void Reading_a_picture_takes_its_main_fields()
    {
        var read = ConverterMetadata.From(new ImageMetadata
        {
            Artist = " Allan ",
            Description = "",
            Make = "Apple",
            Model = "iPhone 15 Pro",
            Latitude = 43.6,
            Longitude = -79.4
        });

        Assert.Equal("Allan", read.Author);
        Assert.Null(read.Description);
        Assert.True(read.HasLocation);
        Assert.Equal("Apple iPhone 15 Pro", read.Device);
    }

    [Fact]
    public void Stripping_a_document_clears_its_custom_properties_too()
    {
        var strip = ConverterMetadata.StripDocument(new DocumentMetadata { Custom = new Dictionary<string, string> { ["Client"] = "Acme" } });

        Assert.Equal("", strip.Author);
        Assert.Equal("", strip.Creator);
        Assert.Equal("", strip.Custom["Client"]);
    }

    [Fact]
    public void Stripping_a_movie_clears_every_tag_and_the_location()
    {
        var strip = ConverterMetadata.StripMovie();
        var after = new MovieMetadata { Title = "Holiday", Make = "Apple", Latitude = 1, Longitude = 2 }.Merge(strip);

        Assert.Null(after.Title);
        Assert.Null(after.Make);
        Assert.False(after.HasLocation);
    }

    [Fact]
    public void Each_choice_becomes_the_conversion_options()
    {
        var image = ImageConvertOptions.Default;
        Assert.Equal(MetadataMode.Strip, ConverterMetadata.WithMetadata(image, MetadataChoice.RemoveAll, null, null).Metadata);
        Assert.Equal(MetadataMode.PreserveExceptLocation, ConverterMetadata.WithMetadata(image, MetadataChoice.RemoveLocation, null, null).Metadata);
        Assert.Same(image, ConverterMetadata.WithMetadata(image, MetadataChoice.Keep, Photo, Photo));
        Assert.Same(image, ConverterMetadata.WithMetadata(image, MetadataChoice.Edit, null, null));

        var edit = ConverterMetadata.WithMetadata(image, MetadataChoice.Edit, Photo, Photo with { Copyright = "CC0", HasLocation = false });
        Assert.Equal(MetadataMode.PreserveExceptLocation, edit.Metadata);
        Assert.Equal("CC0", edit.MetadataOverrides?.Copyright);

        Assert.False(ConverterMetadata.WithMetadata(MovieConvertOptions.Default, MetadataChoice.RemoveAll, null, null).PreserveMetadata);
        Assert.True(ConverterMetadata.WithMetadata(MovieConvertOptions.Default, MetadataChoice.RemoveLocation, null, null).MetadataOverrides?.RemoveLocation);
        Assert.False(ConverterMetadata.WithMetadata(DocumentConvertOptions.Default, MetadataChoice.RemoveAll, null, null).PreserveMetadata);
    }
}
