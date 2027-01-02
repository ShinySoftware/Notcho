using System.Globalization;
using Notcho.Platform;
using Notcho.Screen;
using static Notcho.Core.Tests.AssistantScreenTests;

namespace Notcho.Core.Tests;

/// <summary>
/// The Screen's instant phrases, read in each language from InstantPhrases.resx: only a message that's nothing but the
/// command is one, each becomes the steps <c>screen_act</c> would run, and it's done at once through the same gate, with
/// keys only under Drive and never without Allow changes.
/// </summary>
public sealed class InstantPhrasesTests
{
    static InstantPhrase? Read(string culture, string said)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            return new InstantPhrases(new InstantPhrasesLocalized(Strings.For<InstantPhrases>())).Read(said);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Theory]
    [InlineData("en", "Scroll down", InstantKind.ScrollDown, 1, null)]
    [InlineData("en", "scroll down 3", InstantKind.ScrollDown, 3, null)]
    [InlineData("en", "Go back.", InstantKind.Back, 1, null)]
    [InlineData("en", "next tab", InstantKind.NextTab, 1, null)]
    [InlineData("en", "Zoom in!", InstantKind.ZoomIn, 1, null)]
    [InlineData("en", "open Safari", InstantKind.Open, 1, "Safari")]
    [InlineData("en", "press command T", InstantKind.Keys, 1, "cmd+t")]
    [InlineData("en", "press cmd+shift+t", InstantKind.Keys, 1, "cmd+shift+t")]
    [InlineData("en", "press escape", InstantKind.Keys, 1, "esc")]
    [InlineData("en", "click Send", InstantKind.Press, 1, "send")]
    [InlineData("fr", "Défile vers le bas", InstantKind.ScrollDown, 1, null)]
    [InlineData("fr", "l'onglet suivant", InstantKind.NextTab, 1, null)]
    [InlineData("fr", "Ouvre Calculatrice", InstantKind.Open, 1, "Calculatrice")]
    [InlineData("fr", "appuie sur commande T", InstantKind.Keys, 1, "cmd+t")]
    [InlineData("fr", "clique sur Envoyer", InstantKind.Press, 1, "envoyer")]
    [InlineData("fr", "Dézoome", InstantKind.ZoomOut, 1, null)]
    [InlineData("es", "Desplaza hacia arriba 2", InstantKind.ScrollUp, 2, null)]
    [InlineData("es", "siguiente pestaña", InstantKind.NextTab, 1, null)]
    [InlineData("es", "abre Notas", InstantKind.Open, 1, "Notas")]
    [InlineData("es", "pulsa control mayúsculas Z", InstantKind.Keys, 1, "ctrl+shift+z")]
    [InlineData("es", "haz clic en Enviar", InstantKind.Press, 1, "enviar")]
    [InlineData("es", "vuelve atrás", InstantKind.Back, 1, null)]
    public void EachLanguage_SaysThemItsOwnWay(string culture, string said, InstantKind kind, int amount, string? what)
    {
        var phrase = Read(culture, said);
        Assert.NotNull(phrase);
        Assert.Equal((kind, amount, what), (phrase.Kind, phrase.Amount, phrase.What));
    }

    [Theory]
    [InlineData("en", "scroll down to the part about pricing and read it to me")]
    [InlineData("en", "what's on my screen?")]
    [InlineData("en", "")]
    [InlineData("fr", "ouvre")]
    [InlineData("es", "desplaza hacia abajo mucho")]
    public void AnythingMore_GoesToTheModel(string culture, string said) => Assert.Null(Read(culture, said));

    [Fact]
    public void EachPhrase_IsTheStepsScreenActWouldRun()
    {
        ScreenElement[] controls =
        [
            new("e1", "button", "Send later", null, new CaptureRect(0, 0, 10, 10), false, true),
            new("e2", "button", "Send", null, new CaptureRect(0, 0, 10, 10), false, true),
            new("e3", "button", "Archive", null, new CaptureRect(0, 0, 10, 10), false, false),
        ];
        Assert.Equal(["scroll down 3"], InstantPhrases.Steps(new(InstantKind.ScrollDown, 3), true, controls));
        Assert.Equal(["key cmd+["], InstantPhrases.Steps(new(InstantKind.Back), true, controls));
        Assert.Equal(["key alt+left"], InstantPhrases.Steps(new(InstantKind.Back), false, controls));
        Assert.Equal(["key cmd+="], InstantPhrases.Steps(new(InstantKind.ZoomIn), false, controls));
        // Exactly so before one that holds it, and never one that's off.
        Assert.Equal(["press e2"], InstantPhrases.Steps(new(InstantKind.Press, What: "send"), true, controls));
        Assert.Null(InstantPhrases.Steps(new(InstantKind.Press, What: "archive"), true, controls));
        // Every line is one ScreenSteps takes, under Drive.
        foreach (var kind in Enum.GetValues<InstantKind>().Where(k => k is not (InstantKind.Open or InstantKind.Press or InstantKind.Keys)))
        {
            var lines = InstantPhrases.Steps(new(kind), OperatingSystem.IsMacOS(), controls)!;
            Assert.Null(ScreenSteps.Parse(lines, new ScreenStepRules(true, OperatingSystem.IsMacOS())).Problem);
        }
    }

    static Rig Instant(bool write = true, bool drive = false)
    {
        var rig = new Rig();
        rig.Settings.AssistantToolsOn = [ScreenTools.SourceId];
        rig.Settings.AssistantToolsWrite = write ? [ScreenTools.SourceId] : [];
        rig.Feed.Next = Frame(Laptop, AssistantScreenTests.Pages);
        rig.Elements.Found = [new("e1", "button", "Send", null, new CaptureRect(200, 100, 80, 24), false, true)];
        if (drive)
        {
            rig.Elements.CanTellFocus = true;
            rig.Elements.Focus = new ScreenFocus("Pages", 4242, "text field", "Body", false);
            rig.Settings.AssistantScreenDrive = true;
        }
        return rig;
    }

    [Fact]
    public async Task APhrase_IsDoneAtOnce_ThroughTheSameSteps()
    {
        var rig = Instant();
        var said = await rig.Tools.InstantAsync("scroll down", TestContext.Current.CancellationToken);
        Assert.NotNull(said);
        Assert.Contains("scroll down", said);
        Assert.Equal([ScreenActionKind.Scroll], rig.Elements.Acted.Select(a => a.Action.Kind));
        // It ended with itself: nothing's left highlighted.
        Assert.False(rig.Task.IsWorking);
    }

    [Fact]
    public async Task WithoutAllowChanges_OrKeysWithoutDrive_ItsTheModels()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Null(await Instant(write: false).Tools.InstantAsync("scroll down", ct));
        var noDrive = Instant();
        Assert.Null(await noDrive.Tools.InstantAsync("next tab", ct));
        Assert.Empty(noDrive.Input.Posted);
        Assert.Null(await Instant().Tools.InstantAsync("what's this?", ct));

        var driving = Instant(drive: true);
        Assert.NotNull(await driving.Tools.InstantAsync("next tab", ct));
        Assert.Contains(driving.Input.Posted, p => p.StartsWith("key Tab down", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhatSendsStillWaits_ForThePerson()
    {
        var rig = Instant();
        rig.Highlight.OnAsk = h => h.Stop();
        var said = await rig.Tools.InstantAsync("click Send", TestContext.Current.CancellationToken);
        Assert.NotNull(said);
        Assert.Empty(rig.Elements.Acted);
    }
}
