// The Gamepad page's browser side: a game's rumble played on the phone, the screen kept on while the page shows, and
// Blazor told when the page is hidden, so nothing stays held on the computer. The controller itself goes to the computer
// on the gamepad hub, from Blazor (GamepadPad). An ES module, which GamepadPad imports the first time the page shows.

var RumbleSafetyMs = 3000;

function Pad(dotnet) {
    this.dotnet = dotnet;
    this.wakeLock = null;
    var self = this;
    this.onVisible = function () {
        if (document.visibilityState === 'visible') {
            self.keepAwake();
        } else {
            // Asleep or in the background: nothing should stay held on the computer.
            self.rumble(0, 0);
            self.dotnet.invokeMethodAsync('OnHidden').catch(function () { });
        }
    };
    document.addEventListener('visibilitychange', this.onVisible);
}

/**
 * A game's rumble, on the phone's motor where the browser has one (Android; iPhones can't vibrate from a page). One
 * motor stands for both, the heavy one counting more; the strength is how much of each beat it's on. A rumble lasts
 * until the game stops it, or a few seconds at most, so a game that never stops can't buzz the phone forever.
 */
Pad.prototype.rumble = function (strong, weak) {
    if (!navigator.vibrate) return;
    var level = Math.max(strong, weak * 0.6);
    try {
        if (level <= 0.02) {
            navigator.vibrate(0);
            return;
        }
        var beat = 50, on = Math.max(8, Math.round(beat * level)), pattern = [];
        for (var t = 0; t < RumbleSafetyMs; t += beat) pattern.push(on, beat - on);
        navigator.vibrate(pattern);
    } catch (e) { }
};

/** The screen kept on while the page is shown: a controller that sleeps mid-level is no controller. */
Pad.prototype.keepAwake = function () {
    var self = this;
    if (!navigator.wakeLock || this.wakeLock) return;
    navigator.wakeLock.request('screen').then(function (lock) {
        self.wakeLock = lock;
        lock.addEventListener('release', function () { self.wakeLock = null; });
    }).catch(function () { });
};

Pad.prototype.stop = function () {
    this.rumble(0, 0);
    document.removeEventListener('visibilitychange', this.onVisible);
    if (this.wakeLock) {
        try { this.wakeLock.release(); } catch (e) { }
        this.wakeLock = null;
    }
};

var current = null;

export function start(dotnet) {
    if (current) current.stop();
    current = new Pad(dotnet);
    current.keepAwake();
}

export function rumble(strong, weak) {
    if (current) current.rumble(strong || 0, weak || 0);
}

export function stop() {
    if (current) current.stop();
    current = null;
}
