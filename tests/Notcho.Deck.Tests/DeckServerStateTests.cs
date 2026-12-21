using Notcho.Deck.Server;
using Shiny.Net.HttpServer;

namespace Notcho.Deck.Tests;

/// <summary>What the HTTP server says of itself, and whether Remote is shown as off for it.</summary>
public class DeckServerStateTests
{
    [Theory]
    [InlineData(HttpServerStateReason.NetworkChanged, false)]
    [InlineData(HttpServerStateReason.Restarting, false)]
    [InlineData(HttpServerStateReason.Requested, false)]
    [InlineData(HttpServerStateReason.Disposed, false)]
    [InlineData(HttpServerStateReason.BindFailed, true)]
    [InlineData(HttpServerStateReason.ListenerFaulted, true)]
    public void OnlyAStopItWontComeBackFromIsDown(HttpServerStateReason reason, bool down)
        => Assert.Equal(down, DeckServer.WentDown(new HttpServerStateChange(HttpServerState.Stopped, reason, null)));

    [Fact]
    public void ListeningAgainIsNotDown()
        => Assert.False(DeckServer.WentDown(new HttpServerStateChange(HttpServerState.Running, HttpServerStateReason.ListenerFaulted, null)));
}
