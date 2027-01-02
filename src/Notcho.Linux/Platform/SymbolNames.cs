namespace Notcho.Linux;

/// <summary>
/// The app's SF Symbol names as freedesktop icon names, each with fallbacks for themes that lack the
/// first. Symbolic icons are tinted to the colour asked for; a weather symbol asked for in colour tries
/// the theme's full-colour icon first.
/// </summary>
static class SymbolNames
{
    static readonly Dictionary<string, string[]> Symbolic = new()
    {
        ["arrow.down.circle.fill"] = ["go-down-symbolic"],
        // The side notches and window sets.
        ["sidebar.left"] = ["view-dual-symbolic", "sidebar-show-symbolic"],
        ["sidebar.right"] = ["sidebar-show-right-symbolic", "view-dual-symbolic"],
        ["capsule.portrait.fill"] = ["media-record-symbolic"],
        ["arrow.up.and.down"] = ["object-flip-vertical-symbolic"],
        ["rectangle.3.group"] = ["view-grid-symbolic", "window-new-symbolic"],
        ["arrow.up.circle.fill"] = ["go-up-symbolic"],
        ["arrow.down.doc.fill"] = ["document-save-symbolic", "go-down-symbolic"],
        ["arrow.up.doc.fill"] = ["document-send-symbolic", "go-up-symbolic"],
        ["arrow.left.and.right"] = ["object-flip-horizontal-symbolic", "view-dual-symbolic"],
        ["arrow.left.and.right.square"] = ["object-flip-horizontal-symbolic", "view-dual-symbolic"],
        ["arrow.up.and.down.square"] = ["object-flip-vertical-symbolic"],
        ["arrow.left.square"] = ["go-previous-symbolic"],
        ["arrow.right.square"] = ["go-next-symbolic"],
        ["backward.end.fill"] = ["media-skip-backward-symbolic"],
        ["backward.fill"] = ["media-skip-backward-symbolic"],
        ["forward.fill"] = ["media-skip-forward-symbolic"],
        ["play.fill"] = ["media-playback-start-symbolic"],
        ["pause.fill"] = ["media-playback-pause-symbolic"],
        ["hare.fill"] = ["media-seek-forward-symbolic"],
        ["tortoise.fill"] = ["media-seek-backward-symbolic"],
        ["calendar"] = ["x-office-calendar-symbolic", "office-calendar-symbolic"],
        ["calendar.badge.plus"] = ["appointment-new-symbolic", "x-office-calendar-symbolic"],
        ["camera.viewfinder"] = ["camera-photo-symbolic"],
        ["checkmark.circle.fill"] = ["emblem-ok-symbolic", "object-select-symbolic"],
        ["chevron.down"] = ["pan-down-symbolic", "go-down-symbolic"],
        ["chevron.up"] = ["pan-up-symbolic", "go-up-symbolic"],
        ["chevron.left"] = ["pan-start-symbolic", "go-previous-symbolic"],
        ["chevron.right"] = ["pan-end-symbolic", "go-next-symbolic"],
        ["cpu"] = ["utilities-system-monitor-symbolic", "computer-symbolic"],
        ["sportscourt.fill"] = ["applications-games-symbolic", "input-gaming-symbolic"],
        ["newspaper.fill"] = ["x-office-document-symbolic", "text-x-generic-symbolic"],
        ["dot.radiowaves.up.forward"] = ["application-rss+xml-symbolic", "network-wireless-symbolic"],
        // Social, GitHub, Stocks and Contacts.
        ["bubble.left.and.bubble.right.fill"] = ["chat-symbolic", "user-available-symbolic", "mail-message-new-symbolic"],
        ["bubble.left"] = ["mail-reply-sender-symbolic", "mail-message-new-symbolic"],
        ["arrow.2.squarepath"] = ["media-playlist-repeat-symbolic"],
        ["heart"] = ["emblem-favorite-symbolic"],
        ["at"] = ["avatar-default-symbolic", "system-users-symbolic"],
        ["tag"] = ["tag-symbolic", "bookmark-new-symbolic"],
        ["network"] = ["network-workgroup-symbolic", "network-wired-symbolic"],
        ["server.rack"] = ["network-server-symbolic", "network-wired-symbolic"],
        ["globe"] = ["web-browser-symbolic", "network-workgroup-symbolic"],
        ["key.fill"] = ["dialog-password-symbolic", "channel-secure-symbolic"],
        ["chevron.left.forwardslash.chevron.right"] = ["text-x-script-symbolic", "applications-engineering-symbolic"],
        ["arrow.triangle.pull"] = ["vcs-merge-request-symbolic", "emblem-shared-symbolic"],
        ["smallcircle.filled.circle"] = ["media-record-symbolic", "emblem-default-symbolic"],
        ["chart.line.uptrend.xyaxis"] = ["utilities-system-monitor-symbolic", "x-office-spreadsheet-symbolic"],
        ["person.crop.circle"] = ["avatar-default-symbolic", "system-users-symbolic"],
        ["phone.fill"] = ["call-start-symbolic"],
        ["message.fill"] = ["mail-message-new-symbolic"],
        ["envelope.fill"] = ["mail-unread-symbolic"],
        ["map.fill"] = ["mark-location-symbolic"],
        ["xmark.circle.fill"] = ["dialog-error-symbolic", "process-stop-symbolic"],
        ["arrow.triangle.2.circlepath"] = ["view-refresh-symbolic"],
        ["clock"] = ["alarm-symbolic", "appointment-soon-symbolic"],
        ["minus.circle"] = ["list-remove-symbolic"],
        ["questionmark.circle"] = ["dialog-question-symbolic", "help-about-symbolic"],
        ["externaldrive.fill"] = ["drive-harddisk-symbolic", "document-save-symbolic"],
        ["arrow.counterclockwise"] = ["edit-undo-symbolic", "view-refresh-symbolic"],
        ["folder"] = ["folder-symbolic"],
        ["doc.text"] = ["text-x-generic-symbolic", "document-edit-symbolic"],
        ["square.grid.2x2.fill"] = ["view-grid-symbolic", "view-app-grid-symbolic"],
        ["list.bullet"] = ["view-list-bullet-symbolic", "view-list-symbolic"],
        ["rectangle.lefthalf.inset.filled"] = ["sidebar-show-symbolic", "view-dual-symbolic"],
        ["paintpalette.fill"] = ["applications-graphics-symbolic", "preferences-color-symbolic"],
        ["link"] = ["insert-link-symbolic"],
        ["list.number"] = ["view-list-ordered-symbolic", "view-list-symbolic"],
        ["star"] = ["non-starred-symbolic", "starred-symbolic"],
        ["star.fill"] = ["starred-symbolic"],
        ["memorychip"] = ["utilities-system-monitor-symbolic", "computer-symbolic"],
        ["list.bullet.rectangle"] = ["view-list-symbolic", "utilities-system-monitor-symbolic"],
        ["cursorarrow.click"] = ["input-mouse-symbolic"],
        ["doc.on.clipboard"] = ["edit-paste-symbolic", "edit-copy-symbolic"],
        ["plus.forwardslash.minus"] = ["accessories-calculator-symbolic", "applications-science-symbolic"],
        ["textformat.123"] = ["accessories-calculator-symbolic", "format-text-symbolic"],
        ["clock.arrow.circlepath"] = ["document-open-recent-symbolic", "edit-undo-symbolic"],
        ["doc.on.doc"] = ["edit-copy-symbolic"],
        ["doc.on.doc.fill"] = ["edit-copy-symbolic"],
        ["folder.fill"] = ["folder-symbolic"],
        ["gearshape"] = ["emblem-system-symbolic", "preferences-system-symbolic"],
        ["gearshape.fill"] = ["emblem-system-symbolic", "preferences-system-symbolic"],
        ["info.circle.fill"] = ["dialog-information-symbolic"],
        ["location.fill"] = ["find-location-symbolic", "mark-location-symbolic"],
        ["mappin.circle.fill"] = ["mark-location-symbolic", "find-location-symbolic"],
        ["magnifyingglass"] = ["system-search-symbolic", "edit-find-symbolic"],
        ["music.note"] = ["audio-x-generic-symbolic"],
        ["pin"] = ["view-pin-symbolic"],
        ["pin.fill"] = ["view-pin-symbolic"],
        ["plus"] = ["list-add-symbolic"],
        ["plus.circle.fill"] = ["list-add-symbolic"],
        ["power"] = ["system-shutdown-symbolic"],
        // Keep awake. Few themes have a cup; an eye that's open is the nearest everywhere else.
        ["cup.and.saucer.fill"] = ["caffeine-cup-full-symbolic", "view-reveal-symbolic"],
        ["infinity"] = ["media-playlist-repeat-symbolic"],
        ["display"] = ["video-display-symbolic", "display-brightness-symbolic"],
        ["plus.rectangle.on.rectangle"] = ["video-display-symbolic", "list-add-symbolic"],
        ["arrow.down.circle"] = ["folder-download-symbolic", "go-down-symbolic"],
        ["lightbulb.fill"] = ["display-brightness-symbolic", "weather-clear-symbolic"],
        ["gamecontroller.fill"] = ["input-gaming-symbolic", "applications-games-symbolic"],
        ["person.2.badge.key.fill"] = ["dialog-password-symbolic", "system-users-symbolic"],
        // Presentation mode: a slide show, hidden icons, the dock, and Accessibility's unlock.
        ["play.rectangle.fill"] = ["x-office-presentation-symbolic", "media-playback-start-symbolic"],
        ["eye.slash"] = ["view-conceal-symbolic"],
        ["dock.rectangle"] = ["user-desktop-symbolic"],
        ["menubar.dock.rectangle"] = ["user-desktop-symbolic"],
        ["menubar.rectangle"] = ["open-menu-symbolic"],
        ["wifi"] = ["network-wireless-symbolic"],
        ["wand.and.stars"] = ["applications-graphics-symbolic"],
        ["folder.badge.plus"] = ["folder-new-symbolic"],
        ["text.viewfinder"] = ["edit-find-symbolic"],
        ["lock.open.fill"] = ["changes-allow-symbolic"],
        ["shippingbox.fill"] = ["package-x-generic-symbolic"],
        ["sparkles"] = ["starred-symbolic"],
        ["speedometer"] = ["power-profile-performance-symbolic", "preferences-system-time-symbolic"],
        ["speaker.slash.fill"] = ["audio-volume-muted-symbolic"],
        ["speaker.wave.1.fill"] = ["audio-volume-low-symbolic"],
        ["speaker.wave.2.fill"] = ["audio-volume-medium-symbolic"],
        ["speaker.wave.3.fill"] = ["audio-volume-high-symbolic"],
        ["square.and.pencil"] = ["document-edit-symbolic"],
        // The brightness slider's sun. The weather's (asked for in colour) is in Weather below.
        ["sun.max.fill"] = ["display-brightness-symbolic", "weather-clear-symbolic"],
        ["sun.min.fill"] = ["display-brightness-symbolic", "weather-clear-symbolic"],
        ["text.alignleft"] = ["format-justify-left-symbolic"],
        ["textformat"] = ["font-x-generic-symbolic", "preferences-desktop-font-symbolic"],
        ["textformat.size"] = ["preferences-desktop-font-symbolic", "font-x-generic-symbolic"],
        ["textformat.size.larger"] = ["zoom-in-symbolic"],
        ["textformat.size.smaller"] = ["zoom-out-symbolic"],
        ["timer"] = ["alarm-symbolic", "preferences-system-time-symbolic"],
        // Closed captions (Episode, live captions) and bold text.
        ["captions.bubble"] = ["media-view-subtitles-symbolic", "format-text-symbolic"],
        ["rectangle.bottomthird.inset.filled"] = ["media-view-subtitles-symbolic", "format-text-symbolic"],
        ["dot.radiowaves.left.and.right"] = ["network-wireless-symbolic", "media-record-symbolic"],
        ["bold"] = ["format-text-bold-symbolic"],
        ["trash.fill"] = ["user-trash-symbolic"],
        ["trash"] = ["user-trash-symbolic"],
        ["tray.and.arrow.down"] = ["folder-download-symbolic", "document-save-symbolic"],
        ["checklist"] = ["view-list-bullet-symbolic", "emblem-default-symbolic"],
        ["circle"] = ["radio-symbolic", "media-record-symbolic"],
        ["qrcode"] = ["qr-code-symbolic", "camera-web-symbolic"],
        // The deck's settings.
        ["hand.raised.fill"] = ["dialog-question-symbolic"],
        ["terminal.fill"] = ["utilities-terminal-symbolic"],
        ["lock.fill"] = ["changes-prevent-symbolic", "system-lock-screen-symbolic"],
        ["arrow.up.right"] = ["external-link-symbolic", "go-up-symbolic"],
        // Code inbox
        ["checkmark"] = ["object-select-symbolic"],
        ["envelope.open.fill"] = ["mail-read-symbolic", "mail-symbolic"],
        ["bell.fill"] = ["notifications-symbolic", "preferences-system-notifications-symbolic"],
        ["exclamationmark.shield.fill"] = ["security-low-symbolic", "dialog-warning-symbolic"],
        // Closed notch
        ["record.circle.fill"] = ["media-record-symbolic"],
        // The Capture tab.
        ["record.circle"] = ["media-record-symbolic"],
        ["rectangle.dashed"] = ["image-crop-symbolic", "edit-select-all-symbolic"],
        ["macwindow"] = ["window-new-symbolic", "focus-windows-symbolic"],
        ["film"] = ["video-x-generic-symbolic", "camera-video-symbolic"],
        ["photo.stack"] = ["image-x-generic-symbolic"],
        ["cursorarrow"] = ["input-mouse-symbolic"],
        ["lock.shield.fill"] = ["security-high-symbolic", "changes-prevent-symbolic"],
        ["hourglass"] = ["content-loading-symbolic", "preferences-system-time-symbolic"],
        ["arrowtriangle.up.fill"] = ["pan-up-symbolic", "go-up-symbolic"],
        ["arrowtriangle.down.fill"] = ["pan-down-symbolic", "go-down-symbolic"],
        // Decorations' celebrations: a nacho chip, and fireworks as a burst.
        ["triangle.fill"] = ["pan-up-symbolic", "go-up-symbolic"],
        ["fireworks"] = ["weather-clear-symbolic", "starred-symbolic"],
        ["battery.100percent"] = ["battery-level-100-symbolic", "battery-full-symbolic"],
        ["battery.75percent"] = ["battery-level-70-symbolic", "battery-good-symbolic"],
        ["battery.50percent"] = ["battery-level-50-symbolic", "battery-good-symbolic"],
        ["battery.25percent"] = ["battery-level-20-symbolic", "battery-low-symbolic"],
        ["battery.0percent"] = ["battery-level-0-symbolic", "battery-empty-symbolic"],
        ["battery.100percent.bolt"] = ["battery-level-100-charging-symbolic", "battery-full-charging-symbolic"],
        ["waveform"] = ["audio-input-microphone-symbolic"],
        ["mic"] = ["audio-input-microphone-symbolic"],
        ["mic.fill"] = ["audio-input-microphone-symbolic"],
        ["mic.slash.fill"] = ["microphone-disabled-symbolic", "audio-input-microphone-muted-symbolic"],
        ["video.fill"] = ["camera-web-symbolic", "camera-video-symbolic"],
        ["stop.fill"] = ["media-playback-stop-symbolic"],
        ["person.crop.square.fill"] = ["avatar-default-symbolic", "camera-web-symbolic"],
        ["camera.fill"] = ["camera-photo-symbolic"],
        ["arrow.triangle.2.circlepath.camera"] = ["camera-switch-symbolic", "view-refresh-symbolic"],
        ["tray.and.arrow.down.fill"] = ["folder-download-symbolic", "document-save-symbolic"],
        ["xmark"] = ["window-close-symbolic"],
        ["photo"] = ["image-x-generic-symbolic"],
        ["thermometer.medium"] = ["temperature-symbolic", "weather-severe-alert-symbolic"],
        // The Units and Converter tabs.
        ["highlighter"] = ["format-text-highlight-symbolic", "edit-symbolic"],
        ["scope"] = ["find-location-symbolic", "mark-location-symbolic"],
        ["ruler"] = ["view-continuous-symbolic", "format-justify-fill-symbolic"],
        ["scalemass.fill"] = ["weight-symbolic", "emblem-system-symbolic"],
        ["drop.fill"] = ["weather-showers-symbolic"],
        ["square.dashed"] = ["view-grid-symbolic", "image-crop-symbolic"],
        ["clock.fill"] = ["alarm-symbolic", "appointment-soon-symbolic"],
        ["bolt.fill"] = ["battery-full-charging-symbolic", "weather-storm-symbolic"],
        ["powerplug.fill"] = ["ac-adapter-symbolic", "battery-full-charging-symbolic"],
        ["gauge.with.dots.needle.50percent"] = ["power-profile-balanced-symbolic", "preferences-system-time-symbolic"],
        ["angle"] = ["object-rotate-right-symbolic"],
        ["fuelpump.fill"] = ["battery-good-symbolic"],
        ["waveform.path"] = ["audio-x-generic-symbolic"],
        ["arrow.up.forward.app"] = ["document-open-symbolic"],
        ["arrow.up.left.and.arrow.down.right"] = ["view-fullscreen-symbolic"],
        // The Passwords tab.
        ["minus"] = ["list-remove-symbolic"],
        ["arrow.clockwise"] = ["view-refresh-symbolic"],
        // The Share tab.
        ["folder.badge.person.crop"] = ["folder-remote-symbolic", "folder-publicshare-symbolic"],
        // All tabs.
        ["square.grid.3x3"] = ["view-app-grid-symbolic", "view-grid-symbolic"],
        ["slider.horizontal.3"] = ["preferences-other-symbolic", "emblem-system-symbolic"],
        // The Translation tab.
        ["translate"] = ["preferences-desktop-locale-symbolic", "accessories-dictionary-symbolic"],
        ["arrow.left.arrow.right"] = ["object-flip-horizontal-symbolic", "media-playlist-repeat-symbolic"],
        ["keyboard"] = ["input-keyboard-symbolic"],
        // The Display tab.
        ["laptopcomputer"] = ["computer-laptop-symbolic", "computer-symbolic"],
        ["circle.lefthalf.filled"] = ["contrast-symbolic", "preferences-color-symbolic"],
        ["arrow.uturn.backward"] = ["edit-undo-symbolic"]
    };

    /// <summary>The weather codes' symbols, by their freedesktop weather icon (the colour and the symbolic one).</summary>
    static readonly Dictionary<string, string> Weather = new()
    {
        ["sun.max.fill"] = "weather-clear",
        ["moon.fill"] = "weather-clear-night",
        ["moon.stars.fill"] = "weather-clear-night",
        ["cloud.sun.fill"] = "weather-few-clouds",
        ["cloud.moon.fill"] = "weather-few-clouds-night",
        ["cloud.fill"] = "weather-overcast",
        ["cloud.fog.fill"] = "weather-fog",
        ["cloud.drizzle.fill"] = "weather-showers-scattered",
        ["cloud.sun.rain.fill"] = "weather-showers-scattered",
        ["cloud.moon.rain.fill"] = "weather-showers-scattered",
        ["cloud.heavyrain.fill"] = "weather-showers",
        ["cloud.sleet.fill"] = "weather-freezing-rain",
        ["cloud.snow.fill"] = "weather-snow",
        ["cloud.bolt.rain.fill"] = "weather-storm",
        ["cloud.hail.fill"] = "weather-storm"
    };

    /// <summary>Candidate icon names, best first; a name ending in -symbolic is to be tinted.</summary>
    public static IEnumerable<string> For(string symbol, bool multicolor)
    {
        if (Weather.TryGetValue(symbol, out var weather) && (multicolor || !Symbolic.ContainsKey(symbol)))
        {
            if (multicolor)
                yield return weather;
            yield return weather + "-symbolic";
            // Sleet and night variants are missing from some themes.
            if (weather == "weather-freezing-rain")
                yield return "weather-showers-symbolic";
            if (weather.EndsWith("-night", StringComparison.Ordinal))
                yield return weather[..^"-night".Length] + "-symbolic";
        }

        if (Symbolic.TryGetValue(symbol, out var names))
        {
            foreach (var name in names)
                yield return name;
        }
    }
}
