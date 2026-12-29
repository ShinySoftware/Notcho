using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

public sealed class KvmWireTests
{
    public static TheoryData<KvmFrame> Frames => new()
    {
        KvmFrame.Enter(new Point(12, -340), KvmEdge.Bottom),
        KvmFrame.Move(-3.5, 0.25),
        KvmFrame.Button(4, true),
        KvmFrame.Wheel(0, -2, true),
        KvmFrame.Key("NumpadEnter", false),
        KvmFrame.Leave(KvmEdge.Right, 512, KvmLeaving.TakenBack),
        KvmFrame.Ping(70000),
        KvmFrame.Pong(-1),
        KvmFrame.Release,
        KvmFrame.Busy,
        KvmFrame.Files(3)
    };

    [Theory]
    [MemberData(nameof(Frames))]
    public void AFrameReadsBackAsItWasWritten(KvmFrame frame) => Assert.Equal(frame, KvmWire.Read(KvmWire.Write(frame)));

    [Fact]
    public void AMoveIsSmall() => Assert.Equal(9, KvmWire.Write(KvmFrame.Move(1, 1)).Length);

    [Fact]
    public void AFrameOfAKindNotKnownOrTooShortIsPassedOver()
    {
        Assert.Null(KvmWire.Read([200, 1, 2]));
        Assert.Null(KvmWire.Read([(byte)KvmFrameKind.Move, 1, 2]));
        Assert.Null(KvmWire.Read([(byte)KvmFrameKind.Key, 1, 9, 65]));
        Assert.Null(KvmWire.Read([]));
    }

    [Fact]
    public void ALongerFrameFromANewerNotchoStillReads()
    {
        var newer = KvmWire.Write(KvmFrame.Button(1, true)).Append((byte)7).ToArray();
        Assert.Equal(KvmFrame.Button(1, true), KvmWire.Read(newer));
    }
}

public sealed class KvmPushTests
{
    [Fact]
    public void StraightAwayCrossesOnTheFirstPush()
        => Assert.True(new KvmPush(() => KvmCross.Straight).Pushed(KvmEdge.Right, 1, 0));

    [Fact]
    public void AShortPushCrossesOnceItsGoneFarEnough()
    {
        var push = new KvmPush(() => KvmCross.Push);
        Assert.False(push.Pushed(KvmEdge.Right, 15, 0));
        Assert.False(push.Pushed(KvmEdge.Right, 15, 16));
        Assert.True(push.Pushed(KvmEdge.Right, 15, 32));
    }

    [Fact]
    public void APauseOrAnotherEdgeStartsThePushAgain()
    {
        var push = new KvmPush(() => KvmCross.Push);
        Assert.False(push.Pushed(KvmEdge.Right, 30, 0));
        Assert.False(push.Pushed(KvmEdge.Right, 30, 500));
        Assert.False(push.Pushed(KvmEdge.Top, 30, 510));
    }

    [Fact]
    public void TwiceCrossesOnASecondPushSoonAfterTheFirst()
    {
        var push = new KvmPush(() => KvmCross.Twice);
        Assert.False(push.Pushed(KvmEdge.Left, 5, 0));
        Assert.False(push.Pushed(KvmEdge.Left, 50, 20));
        Assert.True(push.Pushed(KvmEdge.Left, 5, 400));
    }

    [Fact]
    public void TwiceDoesNotCrossWhenTheSecondIsTooLateOrElsewhere()
    {
        var push = new KvmPush(() => KvmCross.Twice);
        Assert.False(push.Pushed(KvmEdge.Left, 5, 0));
        Assert.False(push.Pushed(KvmEdge.Left, 5, 2000));
        Assert.False(push.Pushed(KvmEdge.Top, 5, 2300));
    }
}

public sealed class KvmKeysTests
{
    static InputKey Key(string code) => InputKeys.Find(code)!;

    [Fact]
    public void TheShortcutHomeIsCaughtWithItsModifiersAndNothingElse()
    {
        var keys = new KvmKeys();
        foreach (var modifier in new[] { "ControlLeft", "AltLeft", "MetaRight" })
            Assert.Equal(KvmKeyAction.Send, keys.Pressed(Key(modifier), true, KvmSettings.DefaultHomeKey, "", ""));
        Assert.Equal(KvmKeyAction.Home, keys.Pressed(Key("KeyH"), true, KvmSettings.DefaultHomeKey, "", ""));
        // Its own up goes on to the guest like any other up; the guest never saw it down, so nothing happens there.
        Assert.Equal(KvmKeyAction.Send, keys.Pressed(Key("KeyH"), false, KvmSettings.DefaultHomeKey, "", ""));
        keys.Pressed(Key("AltLeft"), false, "", "", "");
        Assert.Equal(KvmKeyAction.Send, keys.Pressed(Key("KeyH"), true, KvmSettings.DefaultHomeKey, "", ""));
    }

    [Fact]
    public void NextAndLockAreTheirOwn()
    {
        var keys = new KvmKeys();
        keys.Pressed(Key("ControlLeft"), true, "", "", "");
        keys.Pressed(Key("AltLeft"), true, "", "", "");
        keys.Pressed(Key("MetaLeft"), true, "", "", "");
        Assert.Equal(KvmKeyAction.Next, keys.Pressed(Key("ArrowRight"), true, KvmSettings.DefaultHomeKey, KvmSettings.DefaultNextKey, KvmSettings.DefaultLockKey));
        Assert.Equal(KvmKeyAction.Lock, keys.Pressed(Key("KeyL"), true, KvmSettings.DefaultHomeKey, KvmSettings.DefaultNextKey, KvmSettings.DefaultLockKey));
    }

    [Fact]
    public void SwappingTradesCommandAndControlSideForSide()
    {
        Assert.Equal("ControlLeft", KvmKeys.Swap(Key("MetaLeft"), true).Code);
        Assert.Equal("MetaRight", KvmKeys.Swap(Key("ControlRight"), true).Code);
        Assert.Equal("MetaLeft", KvmKeys.Swap(Key("MetaLeft"), false).Code);
        Assert.Equal("KeyC", KvmKeys.Swap(Key("KeyC"), true).Code);
    }

    [Theory]
    [InlineData("macos", "windows", true)]
    [InlineData("linux", "macos", true)]
    [InlineData("macos", "macos", false)]
    [InlineData("windows", "linux", false)]
    [InlineData("macos", null, false)]
    public void CommandAndControlAreSwappedBetweenAMacAndAnythingElse(string? home, string? guest, bool swapped)
        => Assert.Equal(swapped, KvmKeys.SwapsByDefault(home, guest));
}

public sealed class KvmGuestTests
{
    // Two displays side by side, 1920 wide each, and the home computer to the left.
    static readonly KvmScreens Screens = new([new Rect(0, 0, 1920, 1080), new Rect(1920, 0, 1920, 1080)]);

    readonly FakeInput input = new();
    long now;

    KvmGuest Guest() => new(this.input, () => Screens, () => this.now);

    [Fact]
    public void EnteringPutsThePointerThereAndMovesFollow()
    {
        var guest = this.Guest();
        Assert.Empty(guest.Received("home", KvmFrame.Enter(new Point(0, 500), KvmEdge.Left)));
        Assert.Equal("home", guest.Driver);
        guest.Received("home", KvmFrame.Move(30, -20));
        Assert.Equal((30d, 480d), this.input.At);
        // Pushed past the far right: kept on the displays.
        guest.Received("home", KvmFrame.Move(9000, 0));
        Assert.Equal((3839d, 480d), this.input.At);
    }

    [Fact]
    public void PushingOutByTheEdgeFacingHomeLeavesAndLetsGo()
    {
        var guest = this.Guest();
        guest.Received("home", KvmFrame.Enter(new Point(0, 500), KvmEdge.Left));
        guest.Received("home", KvmFrame.Key("ShiftLeft", true));
        guest.Received("home", KvmFrame.Button(0, true));

        var back = guest.Received("home", KvmFrame.Move(-4, 0));

        Assert.Equal([KvmFrame.Leave(KvmEdge.Left, 500, KvmLeaving.Edge)], back);
        Assert.Null(guest.Driver);
        Assert.Contains(("ShiftLeft", false), this.input.Keys);
        Assert.Contains((0, false), this.input.Buttons);
    }

    [Fact]
    public void ASecondHomeIsTurnedAwayWhileTheFirstDrives()
    {
        var guest = this.Guest();
        guest.Received("home", KvmFrame.Enter(new Point(0, 500), KvmEdge.Left));
        Assert.Equal([KvmFrame.Busy], guest.Received("other", KvmFrame.Enter(new Point(0, 0), KvmEdge.Left)));
        // And its keys go nowhere.
        guest.Received("other", KvmFrame.Key("KeyA", true));
        Assert.Empty(this.input.Keys);
    }

    [Fact]
    public void GoingQuietLetsGoOfEverythingHeld()
    {
        var guest = this.Guest();
        guest.Received("home", KvmFrame.Enter(new Point(0, 500), KvmEdge.Left));
        guest.Received("home", KvmFrame.Key("KeyW", true));
        this.now += 500;
        Assert.False(guest.Tick());
        this.now += KvmGuest.Quiet;
        Assert.True(guest.Tick());
        Assert.Equal([("KeyW", true), ("KeyW", false)], this.input.Keys);
        Assert.Null(guest.Driver);
    }

    [Fact]
    public void ThePersonsOwnHandsTakeItBack()
    {
        var guest = this.Guest();
        Assert.Null(guest.TakenBack());
        guest.Received("home", KvmFrame.Enter(new Point(0, 500), KvmEdge.Left));
        guest.Received("home", KvmFrame.Move(100, 0));
        Assert.Equal(("home", KvmFrame.Leave(KvmEdge.Left, 500, KvmLeaving.TakenBack)), guest.TakenBack());
        Assert.Null(guest.Driver);
    }

    [Fact]
    public void APingIsAnsweredAndADoubleClickCounted()
    {
        var guest = this.Guest();
        guest.Received("home", KvmFrame.Enter(new Point(0, 500), KvmEdge.Left));
        Assert.Equal([KvmFrame.Pong(3)], guest.Received("home", KvmFrame.Ping(3)));
        guest.Received("home", KvmFrame.Button(0, true));
        guest.Received("home", KvmFrame.Button(0, false));
        this.now += 100;
        guest.Received("home", KvmFrame.Button(0, true));
        Assert.Equal(2, this.input.LastClicks);
    }

    [Fact]
    public void FilesDraggedOverTheEdgeLandOnceFromTheComputerThatDraggedThem()
    {
        var guest = this.Guest();
        Assert.False(guest.Landed("home"));
        guest.Received("home", KvmFrame.Enter(new Point(0, 500), KvmEdge.Left));
        guest.Received("home", KvmFrame.Files(2));
        // Nothing's pressed for the drag here: its button went down at home.
        Assert.Empty(this.input.Buttons);
        // The pointer may be home again before they land.
        guest.Received("home", KvmFrame.Release);
        Assert.False(guest.Landed("other"));
        Assert.True(guest.Landed("home"));
        Assert.False(guest.Landed("home"));
    }

    [Fact]
    public void FilesFromAComputerNotDrivingOrLongAgoArentWaitedFor()
    {
        var guest = this.Guest();
        guest.Received("home", KvmFrame.Files(1));
        Assert.False(guest.Landed("home"));
        guest.Received("home", KvmFrame.Enter(new Point(0, 500), KvmEdge.Left));
        guest.Received("home", KvmFrame.Files(1));
        this.now += KvmGuest.FilesFor + 1;
        Assert.False(guest.Landed("home"));
    }

    sealed class FakeInput : IRemoteInput
    {
        public (double, double) At { get; private set; }
        public List<(string, bool)> Keys { get; } = [];
        public List<(int, bool)> Buttons { get; } = [];
        public int LastClicks { get; private set; }
        public bool IsAvailable => true;
        public bool IsTrusted => true;
        public string? TrustLocation => null;
        public void RequestTrust() { }
        public void Move(double dx, double dy) { }
        public void MoveTo(double x, double y) => this.At = (x, y);
        public void Button(int which, bool down, int clicks)
        {
            this.Buttons.Add((which, down));
            this.LastClicks = clicks;
        }
        public void Wheel(double dx, double dy) { }
        public void Key(InputKey key, IReadOnlyList<string> modifiers) { }
        public void Press(InputKey key, bool down) => this.Keys.Add((key.Code, down));
        public void Text(string text) { }
    }
}

public sealed class KvmClipboardTests
{
    static KvmClip Text(string text) => KvmClip.From(text, null)!;

    [Fact]
    public void NothingIsSentBeforeAnythingIsSeenOnTheClipboard()
        => Assert.Null(new KvmClipboard().ToSend("studio"));

    [Fact]
    public void ACopyIsSentOnceToEachComputerUntilItChanges()
    {
        var clips = new KvmClipboard();
        clips.Now(Text("hello"));
        Assert.Equal("hello", clips.ToSend("studio")?.Text);
        Assert.Null(clips.ToSend("studio"));
        // Another computer hasn't had it yet.
        Assert.Equal("hello", clips.ToSend("laptop")?.Text);
        clips.Now(Text("again"));
        Assert.Equal("again", clips.ToSend("studio")?.Text);
    }

    [Fact]
    public void WhatAComputerSentIsntSentBackToIt()
    {
        var clips = new KvmClipboard();
        clips.Now(Text("mine"));
        clips.ToSend("studio");
        clips.Received("studio", Text("theirs"));
        Assert.Null(clips.ToSend("studio"));
        // The same copy seen again here (a head reporting the app's own copies) changes nothing.
        clips.Now(Text("theirs"));
        Assert.Null(clips.ToSend("studio"));
        // But it goes on to another computer.
        Assert.Equal("theirs", clips.ToSend("laptop")?.Text);
    }

    [Fact]
    public void WhatDidntArriveIsSentAgainNextTime()
    {
        var clips = new KvmClipboard();
        clips.Now(Text("hello"));
        var clip = clips.ToSend("studio")!;
        clips.NotSent("studio", clip);
        Assert.NotNull(clips.ToSend("studio"));
    }

    [Fact]
    public void TextAndPicturesAreToldApartAndTooBigIsLeftBehind()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        Assert.True(KvmClip.From(null, png)!.IsImage);
        Assert.NotEqual(KvmClip.From(null, "text"u8.ToArray())!.Hash, Text("text").Hash);
        Assert.Null(KvmClip.From("", null));
        Assert.Null(KvmClip.From(null, new byte[KvmClipboard.MaxImageBytes + 1]));
        Assert.Null(KvmClip.From(new string('a', KvmClipboard.MaxTextBytes + 1), null));
    }

    [Fact]
    public void TheClipboardGoesOnTheChannelAndAnOlderMessageStillReads()
    {
        var sent = new KvmMessage(KvmMessages.Clip, Clip: KvmClipKinds.Text, Data: "héllo"u8.ToArray());
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(sent, KvmJson.Default.KvmMessage);
        var read = System.Text.Json.JsonSerializer.Deserialize(json, KvmJson.Default.KvmMessage)!;
        Assert.Equal(KvmMessages.Clip, read.T);
        Assert.Equal(KvmClipKinds.Text, read.Clip);
        Assert.Equal(sent.Data, read.Data);
        // A message from before the clipboard went across has neither.
        var older = System.Text.Json.JsonSerializer.Deserialize("""{"t":"place","edge":"Right","offset":12}"""u8, KvmJson.Default.KvmMessage)!;
        Assert.Null(older.Clip);
        Assert.Null(older.Data);
        Assert.Equal(KvmEdge.Right, older.Edge);
    }
}
