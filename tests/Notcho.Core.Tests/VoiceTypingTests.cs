using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>Dictation's pure parts: the key's gesture (hold, tap, double tap), the key names, and tidying the text.</summary>
public class VoiceTypingTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    static DateTimeOffset At(int ms) => T0.AddMilliseconds(ms);

    [Fact]
    public void HoldingThenLettingGoTypesWhatWasSaid()
    {
        var gesture = new PushToTalkGesture();
        Assert.Equal(PushToTalkAction.Start, gesture.Down(At(0)));
        Assert.Equal(PushToTalkAction.Finish, gesture.Up(At(1200)));
        Assert.False(gesture.IsHandsFree);
    }

    [Fact]
    public void AShortTapIsCalledOff()
    {
        var gesture = new PushToTalkGesture();
        Assert.Equal(PushToTalkAction.Start, gesture.Down(At(0)));
        Assert.Equal(PushToTalkAction.Cancel, gesture.Up(At(120)));
    }

    [Fact]
    public void ADoubleTapListensHandsFreeUntilTheNextPress()
    {
        var gesture = new PushToTalkGesture();
        gesture.Down(At(0));
        gesture.Up(At(100));
        Assert.Equal(PushToTalkAction.Start, gesture.Down(At(250)));
        Assert.Equal(PushToTalkAction.HandsFree, gesture.Up(At(330)));
        Assert.True(gesture.IsHandsFree);

        // Talking for a while, then a press ends it, whatever its length.
        Assert.Equal(PushToTalkAction.None, gesture.Down(At(9000)));
        Assert.Equal(PushToTalkAction.Finish, gesture.Up(At(9050)));
        Assert.False(gesture.IsHandsFree);
    }

    [Fact]
    public void TwoTapsTooFarApartAreTwoTaps()
    {
        var gesture = new PushToTalkGesture();
        gesture.Down(At(0));
        gesture.Up(At(100));
        gesture.Down(At(1000));
        Assert.Equal(PushToTalkAction.Cancel, gesture.Up(At(1100)));
        Assert.False(gesture.IsHandsFree);
    }

    [Fact]
    public void DoubleTapCanBeTurnedOff()
    {
        var gesture = new PushToTalkGesture { DoubleTap = false };
        gesture.Down(At(0));
        gesture.Up(At(100));
        gesture.Down(At(200));
        Assert.Equal(PushToTalkAction.Cancel, gesture.Up(At(300)));
    }

    [Fact]
    public void ARepeatedDownWhileHeldIsIgnored()
    {
        var gesture = new PushToTalkGesture();
        Assert.Equal(PushToTalkAction.Start, gesture.Down(At(0)));
        Assert.Equal(PushToTalkAction.None, gesture.Down(At(50)));
        Assert.Equal(PushToTalkAction.None, new PushToTalkGesture().Up(At(0)));
    }

    [Fact]
    public void HandsFreeFromTheDeckEndsAtTheNextPress()
    {
        var gesture = new PushToTalkGesture();
        gesture.StartHandsFree();
        Assert.Equal(PushToTalkAction.None, gesture.Down(At(0)));
        Assert.Equal(PushToTalkAction.Finish, gesture.Up(At(40)));
    }

    [Fact]
    public void KeyBindingsResolveToWhatThePlatformOffers()
    {
        string[] windows = ["RightControl", "RightOption", "F13"];
        Assert.Equal("RightControl", KeyBinding.Resolve("", windows).Name);
        Assert.Equal("RightControl", KeyBinding.Resolve("Fn", windows).Name);
        Assert.Equal("F13", KeyBinding.Resolve("f13", windows).Name);
        Assert.Equal("Right ⌥", KeyBinding.RightOption.DisplayName(mac: true));
        Assert.Equal("Right Alt", KeyBinding.RightOption.DisplayName(mac: false));
        Assert.Equal(KeyBinding.RightOption, KeyBinding.Default(mac: true));
        Assert.Equal(KeyBinding.RightControl, KeyBinding.Default(mac: false));
        Assert.Contains(KeyBinding.All, k => k.Name == "F19" && !k.IsModifier);
    }

    [Theory]
    [InlineData("Um, I think we should ship it.", "I think we should ship it.")]
    [InlineData("I think, uh, we should ship it.", "I think, we should ship it.")]
    [InlineData("Je pense, euh, qu'on devrait livrer.", "Je pense, qu'on devrait livrer.")]
    [InlineData("Bring an umbrella and some hummus.", "Bring an umbrella and some hummus.")]
    [InlineData("um uh hmm", "")]
    [InlineData("So the plate is, ah, a bar of tiles.", "So the plate is, a bar of tiles.")]
    public void FillersAreTakenOut(string heard, string expected)
        => Assert.Equal(expected, VoiceTypingText.Tidy(heard, removeFillers: true, [], spaceAfter: false));

    [Fact]
    public void FillersStayWhenAskedTo()
        => Assert.Equal("Um, yes.", VoiceTypingText.Tidy("Um, yes.", removeFillers: false, [], spaceAfter: false));

    [Fact]
    public void ReplacementsAreWholeWordsInAnyCase()
    {
        var replacements = VoiceTypingText.ParseReplacements(["nacho|Notcho", "shiny lib|shinylib.net", "bad line", "|empty"]);
        Assert.Equal(2, replacements.Count);
        var text = VoiceTypingText.Tidy("Nacho is built on Shiny Lib, not nachos.", false, replacements, false);
        Assert.Equal("Notcho is built on shinylib.net, not nachos.", text);
    }

    [Fact]
    public void SpacesArePutRight()
    {
        Assert.Equal("Hello, world. ", VoiceTypingText.Tidy("  Hello ,  world .  ", false, [], spaceAfter: true));
        Assert.Equal("", VoiceTypingText.Tidy("   ", true, [], spaceAfter: true));
        Assert.Equal("", VoiceTypingText.Tidy(null, true, [], spaceAfter: true));
    }

    [Fact]
    public void ReplacementsRoundTrip()
    {
        var replacement = new VoiceTypingText.Replacement("brb", "be right back");
        Assert.Equal(replacement, VoiceTypingText.ParseReplacements([VoiceTypingText.Format(replacement)]).Single());
    }

    /// <summary>A second of 16 kHz audio: a tone of the given amplitude (0 to 1) for its middle tenth, else the given hiss.</summary>
    static byte[] Second(double tone, double hiss)
    {
        var random = new Random(7);
        var samples = new short[16000];
        for (var i = 0; i < samples.Length; i++)
        {
            var voiced = i is >= 7200 and < 8800;
            var value = voiced ? tone * Math.Sin(i * 2 * Math.PI * 220 / 16000) : hiss * (random.NextDouble() * 2 - 1);
            samples[i] = (short)(value * 32767);
        }
        return System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
    }

    [Fact]
    public void NothingButSilenceOrTheRoomIsNotSent()
    {
        Assert.True(VoiceTypingText.IsSilent(new byte[32000]));
        Assert.True(VoiceTypingText.IsSilent(Second(tone: 0, hiss: 0.002)));
    }

    [Fact]
    public void AQuietVoiceIsSent()
    {
        // About −36 dBFS for a tenth of a second: a soft voice some way from the microphone.
        Assert.False(VoiceTypingText.IsSilent(Second(tone: 0.02, hiss: 0.001)));
    }
}
