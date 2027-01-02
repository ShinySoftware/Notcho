namespace Notcho.Windows;

/// <summary>
/// The SF Symbol names the app draws with, and the nearest Segoe Fluent Icons / MDL2 glyph for each.
/// A name missing here draws nothing, so a new symbol in the views needs a line here too.
/// </summary>
static class SymbolGlyphs
{
    const string Play = "";
    const string Pause = "";
    const string Previous = "";
    const string Next = "";
    const string Sun = "";
    const string Moon = "";
    const string Cloud = "";
    const string Lightning = "";
    const string Download = "";
    const string Upload = "";
    const string Gauge = "";
    const string Add = "";
    const string Remove = "";

    public static readonly IReadOnlyDictionary<string, string> Map = new Dictionary<string, string>
    {
        // Media
        ["music.note"] = "",
        ["play.fill"] = Play,
        ["pause.fill"] = Pause,
        ["backward.fill"] = Previous,
        ["backward.end.fill"] = Previous,
        ["forward.fill"] = Next,
        ["speaker.slash.fill"] = "",
        ["speaker.wave.1.fill"] = "",
        ["speaker.wave.2.fill"] = "",
        ["speaker.wave.3.fill"] = "",

        // Settings
        ["cursorarrow.click"] = "",

        // Display
        ["sun.max.fill"] = Sun,
        ["sun.min.fill"] = "",

        // Tabs and panel
        ["cloud.sun.fill"] = Cloud,
        ["tray.and.arrow.down.fill"] = Download,
        ["cpu"] = Gauge,
        ["memorychip"] = Gauge,
        ["list.bullet.rectangle"] = "\uE8FD",
        // Capture's Text (Font) and Colour (Eyedropper).
        ["text.viewfinder"] = "\uE8D2",
        // The Deck's Scan page and its grant (Scan).
        ["doc.viewfinder"] = "\uE8FE",
        ["eyedropper"] = "\uEF3C",
        ["camera.viewfinder"] = "",
        ["calendar"] = "",
        ["calendar.badge.plus"] = "",
        ["timer"] = "",
        ["text.alignleft"] = "",
        ["pin"] = "",
        ["pin.fill"] = "",
        ["sportscourt.fill"] = "\uE7FC",
        ["newspaper.fill"] = "\uE8A5",
        ["dot.radiowaves.up.forward"] = "\uE701",
        // Social, GitHub, Stocks and Contacts.
        ["bubble.left.and.bubble.right.fill"] = "\uE8F2",
        ["bubble.left"] = "\uE97A",
        // The Assistant: its conversations, what it remembers, the Copilot sign-in, and allowing a chip's tools to change things.
        ["bubble.left.and.bubble.right"] = "\uE8F2",
        ["brain"] = "\uEA80",
        ["person.badge.key.fill"] = "\uE8D7",
        ["checkmark.seal.fill"] = "\uE930",
        ["pencil"] = "\uE70F",
        ["arrow.2.squarepath"] = "\uE8EE",
        ["heart"] = "\uEB51",
        ["at"] = "\uE910",
        ["tag"] = "\uE8EC",
        ["network"] = "\uE968",
        ["server.rack"] = "\uE839",
        ["key.fill"] = "\uE8D7",
        ["chevron.left.forwardslash.chevron.right"] = "\uE943",
        ["arrow.triangle.pull"] = "\uE8AB",
        ["smallcircle.filled.circle"] = "\uE7C8",
        ["chart.line.uptrend.xyaxis"] = "\uE9D2",
        ["person.crop.circle"] = "\uE77B",
        ["phone.fill"] = "\uE717",
        ["iphone"] = "\uE8EA",
        ["message.fill"] = "\uE8BD",
        ["envelope.fill"] = "\uE715",
        ["map.fill"] = "\uE707",
        ["xmark.circle.fill"] = "\uEA39",
        ["arrow.triangle.2.circlepath"] = "\uE895",
        ["clock"] = "\uE823",
        // World Clock (and Settings' Language row, which used it without one).
        ["globe"] = "\uE774",
        ["minus.circle"] = "\uECC9",
        ["minus.circle.fill"] = "\uECC9",
        ["questionmark.circle"] = "\uE9CE",
        ["externaldrive.fill"] = "\uEDA2",
        ["arrow.counterclockwise"] = "\uE7A7",
        ["arrow.right"] = "\uE72A",
        ["folder"] = "\uE8B7",
        ["square.grid.2x2.fill"] = "\uF0E2",
        ["list.bullet"] = "\uE8FD",
        ["paintpalette.fill"] = "\uE790",
        ["link"] = "\uE71B",
        ["list.number"] = "\uEA37",
        ["star"] = "\uE734",
        ["star.fill"] = "\uE735",
        ["gearshape.fill"] = "",

        // Weather
        ["cloud.fill"] = Cloud,
        ["cloud.moon.fill"] = Cloud,
        ["cloud.fog.fill"] = Cloud,
        ["cloud.drizzle.fill"] = Cloud,
        ["cloud.rain.fill"] = Cloud,
        ["cloud.heavyrain.fill"] = Cloud,
        ["cloud.sun.rain.fill"] = Cloud,
        ["cloud.moon.rain.fill"] = Cloud,
        ["cloud.sleet.fill"] = Cloud,
        ["cloud.snow.fill"] = Cloud,
        ["cloud.hail.fill"] = Cloud,
        ["cloud.bolt.rain.fill"] = Lightning,
        ["moon.fill"] = Moon,
        ["moon.stars.fill"] = Moon,
        ["thermometer.medium"] = Gauge,
        ["location.fill"] = "",
        ["mappin.circle.fill"] = "",

        // Stats
        ["arrow.down.circle.fill"] = Download,
        ["arrow.up.circle.fill"] = Upload,
        ["arrow.down.doc.fill"] = Download,
        ["arrow.up.doc.fill"] = Upload,
        ["speedometer"] = Gauge,

        // Tray
        ["doc.on.doc"] = "",
        ["doc.on.doc.fill"] = "",
        ["folder.fill"] = "",
        ["trash.fill"] = "",
        ["trash"] = "\uE74D",
        ["tray.and.arrow.down"] = "\uE896",

        // Apps (the uninstaller): the tab, an app without an icon of its own, and the sort.
        ["xmark.app"] = "\uE74D",
        ["app"] = "\uE71D",
        ["arrow.up.arrow.down"] = "\uE8CB",
        // The side notches: the edges (DockLeft, DockRight), the lip, and where along the edge it sits.
        ["sidebar.left"] = "\uE90C",
        ["sidebar.right"] = "\uE90D",
        ["capsule.portrait.fill"] = "\uEA3B",
        ["arrow.up.and.down"] = "\uE8CB",
        // Window sets (ViewAll).
        ["rectangle.3.group"] = "\uE8A9",

        // Tasks
        ["checklist"] = "\uE9D5",
        ["circle"] = "\uEA3A",

        // Draw: the inking pen, a plain square, and a line thickness
        ["scribble.variable"] = "\uE76D",
        ["scribble"] = "\uEDC6",
        ["rectangle"] = "\uE739",
        ["lineweight"] = "\uE8E9",
        // The pointer tools: a light bulb for the spotlight, Zoom In for the magnifier, the touch pointer for the laser
        ["flashlight.on.fill"] = "\uE82F",
        ["plus.magnifyingglass"] = "\uE8A3",
        ["laser.burst"] = "\uE7C9",

        // Clipboard
        ["doc.on.clipboard"] = "\uE77F",

        // Calculator
        ["plus.forwardslash.minus"] = "\uE8EF",
        ["textformat.123"] = "\uE8EF",
        ["clock.arrow.circlepath"] = "\uE81C",

        // Voice notes and the mirror
        ["qrcode"] = "\uED14",
        // The audience view: its switch (People), questions (Message) and the poll (bar chart).
        ["person.3.fill"] = "\uE716",
        ["questionmark.bubble"] = "\uE8BD",
        ["chart.bar.fill"] = "\uE9D2",
        // The disk map's tab (PieSingle).
        ["chart.pie.fill"] = "\uEB05",
        // The deck's settings.
        ["photo"] = "\uEB9F",
        // Share's Photos source and its permission: the same picture as the deck's photo.
        ["photo.on.rectangle"] = "\uEB9F",
        // The Units and Converter tabs.
        ["ruler"] = "\uED5E",
        ["scope"] = "\uE81D",
        ["highlighter"] = "\uE7E6",
        // Currency: the tab's symbol (Segoe's PaymentCard, the nearest to money it has) and the keypad's delete (Backspace).
        ["dollarsign.circle"] = "\uE8C7",
        ["delete.left"] = "\uE750",
        // Today: a birthday. Segoe has no present, so a filled star (FavoriteStarFill).
        ["gift.fill"] = "\uE735",
        // Today: the sun on the horizon, as the sun.
        ["sun.horizon.fill"] = Sun,
        ["scalemass.fill"] = "\uE7C1",
        ["drop.fill"] = "\uEB42",
        ["square.dashed"] = "\uE7A8",
        ["clock.fill"] = "\uE823",
        ["bolt.fill"] = "\uE945",
        ["powerplug.fill"] = "\uE83E",
        ["gauge.with.dots.needle.50percent"] = "\uEC4A",
        ["angle"] = "\uE7AD",
        ["fuelpump.fill"] = "\uEC0A",
        ["waveform.path"] = "\uE9D9",
        ["arrow.up.forward.app"] = "\uE8A7",
        ["arrow.up.left.and.arrow.down.right"] = "\uE740",
        // The Passwords tab.
        ["minus"] = Remove,
        ["arrow.clockwise"] = "\uE72C",
        // The Share tab.
        ["folder.badge.person.crop"] = "\uE72D",
        // All tabs.
        ["square.grid.3x3"] = "\uF0E2",
        // The Translation tab.
        ["translate"] = "\uE8C1",
        ["arrow.left.arrow.right"] = "\uE8AB",
        ["keyboard"] = "\uE765",
        ["hand.raised.fill"] = "\uE768",
        ["hand.thumbsup"] = "\uE8E1",
        ["terminal.fill"] = "\uE756",
        ["lock.fill"] = "\uE72E",
        ["arrow.up.right"] = "\uE8A7",
        ["waveform"] = "\uE720",
        ["mic"] = "\uE720",
        ["mic.fill"] = "\uE720",
        ["stop.fill"] = "\uE71A",
        ["person.crop.square.fill"] = "\uE77B",
        ["camera.fill"] = "\uE722",
        ["arrow.triangle.2.circlepath.camera"] = "\uE89E",
        ["magnifyingglass"] = "",
        ["square.and.arrow.up"] = "",

        // Teleprompter
        ["tortoise.fill"] = Remove,
        ["hare.fill"] = Add,
        ["textformat.size"] = "",
        ["textformat.size.larger"] = "",
        ["textformat.size.smaller"] = "",
        ["square.and.pencil"] = "",

        // Keep awake: a cup (Cafe), repeat for "until I stop", and a monitor for the screen.
        ["cup.and.saucer.fill"] = "\uEC32",
        ["cup.and.heat.waves.fill"] = "\uEC32",
        ["infinity"] = "\uE8EE",
        ["display"] = "\uE7F4",
        ["lightbulb.fill"] = "\uE82F",
        ["gamecontroller.fill"] = "\uE7FC",
        ["house.fill"] = "\uE80F",
        ["person.2.badge.key.fill"] = "\uE8D7",

        // Presentation mode: a slide show, hidden icons, the taskbar, and Accessibility's unlock.
        ["play.rectangle.fill"] = "\uE786",
        ["eye.slash"] = "\uED1A",
        ["dock.rectangle"] = "\uE90E",
        ["menubar.dock.rectangle"] = "\uE90E",
        ["menubar.rectangle"] = "\uE700",
        ["wifi"] = "\uE701",
        ["wand.and.stars"] = "\uE771",
        ["folder.badge.plus"] = "\uE8F4",
        ["rectangle.lefthalf.inset.filled"] = "\uE90C",
        ["rectangle.split.2x1"] = "\uE80A",
        ["lock.open.fill"] = "\uE785",

        // Settings and the rest
        ["arrow.left.and.right"] = "",
        ["arrow.left.and.right.square"] = "",
        ["arrow.left.square"] = "",
        ["arrow.right.square"] = "",
        ["arrow.up.and.down.square"] = "",
        ["chevron.up"] = "",
        ["chevron.down"] = "",
        ["chevron.left"] = "",
        ["chevron.right"] = "",
        ["checkmark.circle.fill"] = "",
        ["info.circle.fill"] = "",
        ["plus"] = Add,
        ["plus.circle.fill"] = Add,
        ["xmark"] = "",
        ["power"] = "",
        ["sparkles"] = "",
        ["bubbles.and.sparkles"] = "",
        ["shippingbox.fill"] = "",
        // Code inbox
        ["checkmark"] = "\uE73E",
        ["envelope.open.fill"] = "\uE8C3",
        ["bell.fill"] = "\uEA8F",
        ["exclamationmark.shield.fill"] = "\uEA18",
        // Closed notch
        ["record.circle.fill"] = "\uE7C8",
        // The Capture tab.
        ["record.circle"] = "\uE7C8",
        ["rectangle.dashed"] = "\uE7A8",
        ["macwindow"] = "\uE7C4",
        ["film"] = "\uE8B2",
        ["photo.stack"] = "\uE8B9",
        ["cursorarrow"] = "\uE962",
        ["lock.shield.fill"] = "\uE72E",
        ["hourglass"] = "\uE823",
        ["arrowtriangle.up.fill"] = "\uEDDB",
        ["arrowtriangle.down.fill"] = "\uEDDC",
        // Decorations' celebrations: a nacho chip, and fireworks as a burst.
        ["triangle.fill"] = "\uEDDB",
        ["fireworks"] = Sun,
        ["battery.100percent"] = "\uE85A",
        ["battery.75percent"] = "\uE857",
        ["battery.50percent"] = "\uE855",
        ["battery.25percent"] = "\uE852",
        ["battery.0percent"] = "\uE850",
        ["battery.100percent.bolt"] = "\uE865",
        // The Display tab.
        ["laptopcomputer"] = "\uE7F8",
        ["desktopcomputer"] = "\uE977",
        ["circle.lefthalf.filled"] = "\uE793",
        ["arrow.uturn.backward"] = "\uE7A7",
        // Drawn by the views but missing until now, so they showed nothing on Windows.
        ["arrow.down.circle"] = Download,
        ["doc.text"] = "\uE8A5",
        ["doc.richtext"] = "\uEA90",
        ["doc"] = "\uE8A5",
        ["paperclip"] = "\uE723",
        // The tray's Select (Completed) and a shared file on the Share tab (Document).
        ["checkmark.circle"] = "\uE930",
        ["doc.fill"] = "\uE8A5",
        ["dot.radiowaves.left.and.right"] = "\uE701",
        ["exclamationmark.triangle.fill"] = "\uE7BA",
        ["info.circle"] = "\uE946",
        ["line.3.horizontal"] = "\uE700",
        ["mic.circle.fill"] = "\uE720",
        ["mic.slash.fill"] = "\uEC54",
        ["video.fill"] = "\uE714",
        ["plus.rectangle.on.rectangle"] = "\uE8C8",
        ["slider.horizontal.3"] = "\uE9E9",
        ["text.bubble"] = "\uE8BD",
        // Closed captions (Episode).
        ["captions.bubble"] = "\uE7F0",
        ["rectangle.bottomthird.inset.filled"] = "\uE7F0",
        // Uptime: its tab (Segoe's Health, a pulse) and a watch's status dot.
        ["waveform.path.ecg"] = "\uE95E",
        ["circle.fill"] = "\uEA3B",
        // Meeting minutes (People).
        ["person.2.wave.2.fill"] = "\uE716",
        // Live captions (Settings ▸ Presentation, the Presentation tab's card): the font and bold (Segoe's Font and Bold).
        ["textformat"] = "\uE8D2",
        ["bold"] = "\uE8DD"
    };
}
