using Notcho.Services;
using Shiny.MovieConvert;

namespace Notcho.Deck.Tests;

public class ConverterSizeAndQualityTests
{
    [Fact]
    public void A_big_photo_is_offered_every_size_largest_first()
    {
        var sizes = ConverterService.Sizes(ConvertKind.Image, 4032, 3024);

        Assert.Equal(
            [ConvertSize.Original, ConvertSize.ThreeQuarters, ConvertSize.Large, ConvertSize.Half, ConvertSize.Medium, ConvertSize.Quarter, ConvertSize.Small],
            sizes);
    }

    [Fact]
    public void A_small_picture_is_offered_only_the_sizes_that_shrink_it()
    {
        var sizes = ConverterService.Sizes(ConvertKind.Image, 800, 600);

        Assert.Equal([ConvertSize.Original, ConvertSize.Small, ConvertSize.ThreeQuarters, ConvertSize.Half, ConvertSize.Quarter], sizes);
    }

    [Fact]
    public void A_share_landing_on_a_fixed_size_is_offered_once_as_the_fixed_size()
    {
        // Half of 4K is 1920: that's 1080p.
        var sizes = ConverterService.Sizes(ConvertKind.Movie, 3840, 2160);

        Assert.Contains(ConvertSize.Large, sizes);
        Assert.DoesNotContain(ConvertSize.Half, sizes);
    }

    [Fact]
    public void Without_a_width_and_height_only_the_fixed_sizes_are_offered()
    {
        var sizes = ConverterService.Sizes(ConvertKind.Movie, null, null);

        Assert.Equal([ConvertSize.Original, ConvertSize.Large, ConvertSize.Medium, ConvertSize.Small], sizes);
    }

    [Fact]
    public void Documents_have_only_the_original_size()
    {
        Assert.Equal([ConvertSize.Original], ConverterService.Sizes(ConvertKind.Document, 100, 100));
    }

    [Fact]
    public void A_share_is_of_the_longest_edge()
    {
        Assert.Equal(2016, ConverterService.Edge(ConvertSize.Half, ConvertKind.Image, 3024, 4032));
        Assert.Equal(1008, ConverterService.Edge(ConvertSize.Quarter, ConvertKind.Image, 4032, 3024));
        Assert.Null(ConverterService.Edge(ConvertSize.Half, ConvertKind.Image));
        Assert.Null(ConverterService.Edge(ConvertSize.Original, ConvertKind.Image, 4032, 3024));
    }

    [Fact]
    public void Size_names_say_the_share_and_where_it_lands()
    {
        Assert.Equal("50% · 2016 px", ConverterService.SizeName(ConvertSize.Half, ConvertKind.Image, 4032, 3024));
        Assert.Equal("25%", ConverterService.SizeName(ConvertSize.Quarter, ConvertKind.Movie));
        Assert.Equal("720p", ConverterService.SizeName(ConvertSize.Medium, ConvertKind.Movie));
        Assert.Equal("640 px", ConverterService.SizeName(ConvertSize.Small, ConvertKind.Image));
        Assert.Equal("Original size", ConverterService.SizeName(ConvertSize.Original, ConvertKind.Image));
    }

    [Fact]
    public void The_next_size_steps_round_to_the_original()
    {
        IReadOnlyList<ConvertSize> sizes = [ConvertSize.Original, ConvertSize.Half, ConvertSize.Quarter];

        Assert.Equal(ConvertSize.Half, ConverterService.NextSize(sizes, ConvertSize.Original));
        Assert.Equal(ConvertSize.Original, ConverterService.NextSize(sizes, ConvertSize.Quarter));
        // A size no longer offered starts the round again.
        Assert.Equal(ConvertSize.Original, ConverterService.NextSize(sizes, ConvertSize.Large));
    }

    [Fact]
    public void Only_lossy_picture_formats_take_a_quality()
    {
        Assert.True(ConverterService.IsLossy(new ConvertTarget("Jpeg", "JPEG", ".jpg")));
        Assert.True(ConverterService.IsLossy(new ConvertTarget("Heic", "HEIC", ".heic")));
        Assert.True(ConverterService.IsLossy(new ConvertTarget("Webp", "WebP", ".webp")));
        Assert.False(ConverterService.IsLossy(new ConvertTarget("Png", "PNG", ".png")));
        Assert.False(ConverterService.IsLossy(new ConvertTarget("Bmp", "BMP", ".bmp")));
        Assert.False(ConverterService.IsLossy(new ConvertTarget("Mp4", "MP4", ".mp4")));
    }

    [Fact]
    public void Qualities_get_lower_from_high_to_low()
    {
        Assert.Equal(85, ConverterService.ImageQuality(ConvertQuality.High));
        Assert.True(ConverterService.ImageQuality(ConvertQuality.Medium) < ConverterService.ImageQuality(ConvertQuality.High));
        Assert.True(ConverterService.ImageQuality(ConvertQuality.Low) < ConverterService.ImageQuality(ConvertQuality.Medium));
        Assert.Equal(VideoQuality.High, ConverterService.MovieQuality(ConvertQuality.High));
        Assert.Equal(VideoQuality.Medium, ConverterService.MovieQuality(ConvertQuality.Medium));
        Assert.Equal(VideoQuality.Low, ConverterService.MovieQuality(ConvertQuality.Low));
    }

    [Fact]
    public void The_saving_compares_the_result_with_the_original()
    {
        Assert.Equal("1 MB, 75% smaller", ConverterService.Saving(4 * 1024 * 1024, 1024 * 1024));
        Assert.Equal("2 MB, 100% larger", ConverterService.Saving(1024 * 1024, 2 * 1024 * 1024));
        Assert.Equal("1000 B, about the same size", ConverterService.Saving(1001, 1000));
        Assert.Equal("10 B", ConverterService.Saving(0, 10));
    }
}
