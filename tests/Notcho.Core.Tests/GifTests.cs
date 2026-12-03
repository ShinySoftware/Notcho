using Notcho.Services;
using Shiny.MovieConvert;
using Shiny.MovieConvert.Ffmpeg;
using Shiny.MovieConvert.Internals;

namespace Notcho.Core.Tests;

public class GifPlanTests
{
    [Theory]
    [InlineData(5, ConvertQuality.High, 15)]
    [InlineData(5, ConvertQuality.Medium, 12)]
    [InlineData(5, ConvertQuality.Low, 10)]
    [InlineData(45, ConvertQuality.High, 10)]
    [InlineData(45, ConvertQuality.Low, 10)]
    [InlineData(90, ConvertQuality.High, 8)]
    [InlineData(90, ConvertQuality.Medium, 8)]
    public void FrameRate_FallsWithQualityAndLength(int seconds, ConvertQuality quality, double fps)
        => Assert.Equal(fps, GifPlan.FrameRate(TimeSpan.FromSeconds(seconds), quality));

    [Fact]
    public void Edge_ShrinksABigClip_LessTheLongerItIs()
    {
        // A Retina display's whole screen.
        Assert.Equal(960, GifPlan.Edge(3024, 1964, TimeSpan.FromSeconds(10)));
        Assert.Equal(800, GifPlan.Edge(3024, 1964, TimeSpan.FromSeconds(40)));
        Assert.Equal(640, GifPlan.Edge(3024, 1964, TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void Edge_LeavesASmallClipItsSize()
    {
        Assert.Null(GifPlan.Edge(800, 600, TimeSpan.FromSeconds(10)));
        Assert.Null(GifPlan.Edge(640, 480, TimeSpan.FromMinutes(5)));
    }
}

public class GifFramesTests
{
    [Fact]
    public void Sample_WithoutAFrameRate_KeepsEveryFrame()
    {
        var frames = GifFrames.Sample([0.1, 0.1, 0.2], null);

        Assert.Equal([0, 1, 2], frames.Select(f => f.Index));
        Assert.Equal([0.1, 0.1, 0.2], frames.Select(f => Math.Round(f.Delay, 3)));
    }

    [Fact]
    public void Sample_AtALowerFrameRate_DropsFrames_AndKeepsTheSpeed()
    {
        // Ten frames at 50 a second, made 10 a second: every fifth, each shown five times as long.
        var frames = GifFrames.Sample(Enumerable.Repeat(0.02, 10).ToList(), 10);

        Assert.Equal([0, 5], frames.Select(f => f.Index));
        Assert.All(frames, f => Assert.Equal(0.1, f.Delay, 3));
        Assert.Equal(0.2, frames.Sum(f => f.Delay), 3);
    }

    [Fact]
    public void Sample_Trimmed_StartsPartWayThroughAFrame()
    {
        var frames = GifFrames.Sample([0.5, 0.5, 0.5, 0.5], null, TimeSpan.FromSeconds(0.25), TimeSpan.FromSeconds(1));

        Assert.Equal([0, 1, 2], frames.Select(f => f.Index));
        Assert.Equal([0.25, 0.5, 0.25], frames.Select(f => Math.Round(f.Delay, 3)));
    }

    [Fact]
    public void Sample_NeverMakesAFrameShorterThanBrowsersShow()
    {
        var frames = GifFrames.Sample([0.5, 0.5], null, TimeSpan.FromSeconds(0.995));

        Assert.All(frames, f => Assert.True(f.Delay >= GifFrames.ShortestDelay));
    }

    [Theory]
    [InlineData(0, 0.1)]
    [InlineData(0.01, 0.1)]
    [InlineData(0.04, 0.04)]
    public void Normalise_AFrameWithNoDelay_ShowsForATenth(double delay, double shown)
        => Assert.Equal(shown, GifFrames.Normalise(delay));

    [Theory]
    [InlineData(1, 15, 15)]
    [InlineData(1.01, 15, 16)]
    [InlineData(0, 15, 1)]
    public void Count_OneFrameAtLeast(double seconds, double fps, int count)
        => Assert.Equal(count, GifFrames.Count(seconds, fps));
}

public class FfmpegGifTests
{
    static MovieInfo Movie(int width, int height, double fps = 60, VideoContainer container = VideoContainer.Mov)
        => new(container, TimeSpan.FromSeconds(10), width, height, 0, fps, "h264", null, null, null, null, 1000);

    [Fact]
    public void Gif_FromAMovie_GetsTheGifFrameRate_AndAPaletteOfItsOwn()
    {
        var args = FfmpegArguments.Gif("in.mov", "out.gif", Movie(2880, 1800), new MovieConvertOptions { Container = VideoContainer.Gif, Width = 960, Height = 960, Quality = VideoQuality.High });

        var filter = args[args.IndexOf("-filter_complex") + 1];
        Assert.StartsWith("[0:v:0]fps=15,scale=960:600:flags=lanczos,split[a][b];[a]palettegen=max_colors=256", filter);
        Assert.Contains("paletteuse", filter);
        Assert.Equal(["-an", "-loop", "0", "-f", "gif", "out.gif"], args.TakeLast(6));
    }

    [Fact]
    public void Gif_FromAGif_KeepsItsTiming_UnlessAsked()
    {
        var gif = Movie(400, 300, 25, VideoContainer.Gif);

        var kept = FfmpegArguments.Gif("in.gif", "out.gif", gif, new MovieConvertOptions());
        var slower = FfmpegArguments.Gif("in.gif", "out.gif", gif, new MovieConvertOptions { FrameRate = 10, Quality = VideoQuality.Low });

        Assert.StartsWith("[0:v:0]split", kept[kept.IndexOf("-filter_complex") + 1]);
        Assert.StartsWith("[0:v:0]fps=10,split", slower[slower.IndexOf("-filter_complex") + 1]);
        Assert.Contains("max_colors=64", slower[slower.IndexOf("-filter_complex") + 1]);
    }

    [Fact]
    public void Convert_ToGif_IsTheGifCommand()
    {
        var args = FfmpegArguments.Convert("in.mp4", "out.gif", VideoContainer.Gif, Movie(1280, 720), new MovieConvertOptions(), null, new FfmpegOptions());

        Assert.Contains("-filter_complex", args);
        Assert.DoesNotContain("-c:v", args);
    }

    [Fact]
    public void Convert_AGifToAMovie_ScalesToEvenNumbers()
    {
        var args = FfmpegArguments.Convert("in.gif", "out.mp4", VideoContainer.Mp4, Movie(401, 301, 10, VideoContainer.Gif), new MovieConvertOptions(), null, new FfmpegOptions());

        Assert.Contains("scale=402:302", args[args.IndexOf("-vf") + 1]);
    }

    [Fact]
    public void Gifs_AreSniffedAndNamed()
    {
        Assert.Equal(VideoContainer.Gif, ContainerSniffer.Detect("GIF89a\x01\x00"u8));
        Assert.Equal(VideoContainer.Gif, VideoContainerExtensions.ParseFromPath("clip.gif"));
        Assert.Equal(".gif", VideoContainer.Gif.GetFileExtension());
    }
}
