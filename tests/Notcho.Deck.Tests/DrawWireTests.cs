using System.Text.Json;

namespace Notcho.Deck.Tests;

/// <summary>The Draw page's frames as draw.js writes and reads them: the magnifier's, and an older page's without it.</summary>
public sealed class DrawWireTests
{
    [Fact]
    public void A_magnify_frame_as_the_page_writes_it_reads_with_its_zoom_and_lens()
    {
        var frame = JsonSerializer.Deserialize("{\"t\":\"magnify\",\"x\":0.25,\"y\":0.75,\"zoom\":3,\"lens\":140}", DrawJson.Default.DrawFrame)!;

        Assert.Equal(DrawMessages.Magnify, frame.T);
        Assert.Equal((0.25, 0.75, 3d, 140d), (frame.X, frame.Y, frame.Zoom, frame.Lens));
    }

    [Fact]
    public void An_older_pages_frames_have_no_zoom_lens_or_magnifier()
    {
        var frame = JsonSerializer.Deserialize("{\"t\":\"point\",\"x\":0.5,\"y\":0.5}", DrawJson.Default.DrawFrame)!;

        Assert.Null(frame.Zoom);
        Assert.Null(frame.Lens);
        Assert.Null(frame.Magnifier);
    }

    [Fact]
    public void The_magnifier_goes_to_the_page_under_the_names_it_reads()
    {
        var ready = new DrawFrame(DrawMessages.Ready, Magnifier: new DrawMagnifierView(false, "Needs Screen Recording", 2, 1.5, 6, 0.5, 110, 60, 260, 10));
        var json = JsonSerializer.Serialize(ready, DrawJson.Default.DrawFrame);

        Assert.Contains("\"magnifier\":{\"can\":false,\"why\":\"Needs Screen Recording\",\"zoom\":2,\"minZoom\":1.5,\"maxZoom\":6,\"zoomStep\":0.5,\"lens\":110,\"minLens\":60,\"maxLens\":260,\"lensStep\":10}", json);
        // The frame's own zoom and lens are the phone's to send: left out of one to it.
        Assert.StartsWith("{\"t\":\"ready\",\"x\":0,\"y\":0,\"magnifier\":", json);
    }
}
