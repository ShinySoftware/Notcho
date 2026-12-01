namespace Notcho.Deck.Tests;

public class KeyFacesTests
{
    static readonly ActionLook Mute = new("volume", "mute", "#FF453A", Stateful: true);
    static readonly ActionLook Next = new("skip-forward", null, "#0A84FF", Stateful: false);

    [Fact]
    public void Inactive_falls_back_to_the_action_and_the_default_colours()
    {
        var face = KeyFaces.Resolve(KeyFace.Empty, null, null, "Mute", Mute, KeyState.Inactive);

        Assert.Equal("volume", face.Icon);
        Assert.Null(face.Image);
        Assert.Equal(KeyFaces.DefaultIconColor, face.IconColor);
        Assert.Equal(KeyFaces.DefaultBackground, face.BackgroundColor);
        Assert.Equal("Mute", face.Label);
    }

    [Fact]
    public void Unset_active_takes_the_actions_on_icon_and_accent_over_the_inactive_face()
    {
        var inactive = new KeyFace(BackgroundColor: "#112233");

        var face = KeyFaces.Resolve(inactive, null, null, "Mute", Mute, KeyState.Active);

        Assert.Equal("mute", face.Icon);
        Assert.Equal("#FF453A", face.IconColor);
        Assert.Equal("#112233", face.BackgroundColor);
    }

    [Fact]
    public void An_icon_chosen_for_inactive_stays_when_active_is_unset()
    {
        var face = KeyFaces.Resolve(new KeyFace(Icon: "bell"), null, null, null, Mute, KeyState.Active);

        Assert.Equal("bell", face.Icon);
    }

    [Fact]
    public void Active_fields_override_one_by_one()
    {
        var face = KeyFaces.Resolve(new KeyFace(Icon: "bell", BackgroundColor: "#000000"), new KeyFace(BackgroundColor: "#FF0000"), null, null, Mute, KeyState.Active);

        Assert.Equal("bell", face.Icon);
        Assert.Equal("#FF0000", face.BackgroundColor);
    }

    [Fact]
    public void Stateless_actions_are_never_active()
    {
        var face = KeyFaces.Resolve(KeyFace.Empty, new KeyFace(BackgroundColor: "#FF0000"), null, null, Next, KeyState.Active);

        Assert.Equal(KeyFaces.DefaultBackground, face.BackgroundColor);
        Assert.Equal("skip-forward", face.Icon);
    }

    [Fact]
    public void Pressed_with_only_a_background_keeps_the_current_icon_and_colour()
    {
        var face = KeyFaces.Resolve(new KeyFace(Icon: "bell", IconColor: "#00FF00"), null, new KeyFace(BackgroundColor: "#0000FF"), null, Next, KeyState.Pressed);

        Assert.Equal("bell", face.Icon);
        Assert.Equal("#00FF00", face.IconColor);
        Assert.Equal("#0000FF", face.BackgroundColor);
    }

    [Fact]
    public void Unset_pressed_lightens_the_face_it_was_pressed_from()
    {
        var resting = KeyFaces.Resolve(new KeyFace(BackgroundColor: "#000000"), null, null, null, Mute, KeyState.Pressed);
        var whileOn = KeyFaces.Resolve(new KeyFace(BackgroundColor: "#000000"), new KeyFace(BackgroundColor: "#FF0000"), null, null, Mute, KeyState.Pressed, isActive: true);

        Assert.Equal(KeyFaces.Lighten("#000000", KeyFaces.PressedLighten), resting.BackgroundColor);
        Assert.Equal(KeyFaces.Lighten("#FF0000", KeyFaces.PressedLighten), whileOn.BackgroundColor);
        Assert.Equal("mute", whileOn.Icon);
    }

    [Fact]
    public void An_image_replaces_the_icon()
    {
        var face = KeyFaces.Resolve(new KeyFace(Icon: "bell", Image: "/Applications/Safari.app"), null, null, null, Next, KeyState.Inactive);

        Assert.Null(face.Icon);
        Assert.Equal("/Applications/Safari.app", face.Image);
    }

    [Theory]
    [InlineData("#abc", "#AABBCC")]
    [InlineData("ff8800", "#FF8800")]
    [InlineData(" #0A84FF ", "#0A84FF")]
    [InlineData("red", null)]
    [InlineData("#12345", null)]
    public void Colours_normalise(string text, string? expected)
        => Assert.Equal(expected, KeyFaces.NormalizeColor(text));
}
