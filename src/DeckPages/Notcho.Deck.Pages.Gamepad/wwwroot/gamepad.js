// The Gamepad page's socket: the controller Shiny's GamepadView draws, sent to the computer as a whole every time it
// changes, and the games' rumble played back on the phone. Blazor hears the controller from GamepadView and hands each
// state here; this script owns the socket, so a stick's movement is sent at most once a frame (buttons at once, so a
// tap shorter than a frame is never lost), and tells Blazor where the computer stands. An ES module, which GamepadPad
// imports the first time the page shows.
import { DeckSocket } from '../Notcho.Deck.Web.Sdk/deck-socket.js';

var RumbleSafetyMs = 3000;

function Pad(dotnet) {
    this.dotnet = dotnet;
    this.socket = this.createSocket();
    this.stopped = false;
    this.ready = false;
    this.frame = 0;
    this.pending = null;
    this.last = null;
    this.wakeLock = null;
    var self = this;
    this.onVisible = function () {
        if (document.visibilityState === 'visible') {
            self.keepAwake();
            if (!self.socket.active) self.socket.connect();
        } else {
            // Asleep or in the background: nothing should stay held on the computer.
            self.release();
        }
    };
    document.addEventListener('visibilitychange', this.onVisible);
}

Pad.prototype.status = function (state, player, message, kind, rumble) {
    this.dotnet.invokeMethodAsync('OnStatus', state, player || 0, message || null, kind || null, !!rumble).catch(function () { });
};

/** The gamepad socket: refused but kept open (denied, or all four players taken), and tried again after a drop. */
Pad.prototype.createSocket = function () {
    var self = this;
    return new DeckSocket('/api/p/gamepad', {
        unpaired: function () { self.status('unpaired'); },
        open: function () { self.socket.resetBackoff(); },
        frame: function (frame) {
            if (frame.t === 'ready') {
                self.ready = true;
                self.status('ready', frame.player, null, frame.kind, frame.rumble);
                // Whatever is held now, so a reconnect mid-game picks up where the thumbs are.
                if (self.last) self.sendNow(self.last);
            } else if (frame.t === 'denied') {
                self.ready = false;
                self.status(frame.why === 'full' ? 'full' : 'denied', 0, frame.message, frame.kind, false);
            } else if (frame.t === 'rumble') {
                self.rumble(frame.strong || 0, frame.weak || 0);
            }
        },
        closed: function (code) {
            self.ready = false;
            self.rumble(0, 0);
            if (self.stopped) return false;
            // Closed for not being paired: no point trying again until it is.
            self.status(code === 1008 ? 'unpaired' : 'offline');
            return code !== 1008;
        }
    }, 15000);
};

/** A controller state from Blazor: buttons at once, stick and trigger movement once a frame. */
Pad.prototype.state = function (buttons, lx, ly, rx, ry, lt, rt, now) {
    var frame = { t: 'pad', b: buttons, a: [round(lx), round(ly), round(rx), round(ry), round(lt), round(rt)] };
    this.last = frame;
    if (now) {
        this.sendNow(frame);
        return;
    }
    this.pending = frame;
    if (this.frame) return;
    var self = this;
    this.frame = requestAnimationFrame(function () {
        self.frame = 0;
        if (self.pending) self.sendNow(self.pending);
    });
};

Pad.prototype.sendNow = function (frame) {
    this.pending = null;
    if (this.frame) {
        cancelAnimationFrame(this.frame);
        this.frame = 0;
    }
    if (!this.ready) return;
    this.socket.send(frame);
};

/** Lets go of everything: the phone is going to sleep, or the page is closing. */
Pad.prototype.release = function () {
    this.last = { t: 'pad', b: 0, a: [0, 0, 0, 0, 0, 0] };
    this.sendNow(this.last);
    this.rumble(0, 0);
};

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
    this.release();
    this.stopped = true;
    document.removeEventListener('visibilitychange', this.onVisible);
    if (this.wakeLock) {
        try { this.wakeLock.release(); } catch (e) { }
        this.wakeLock = null;
    }
    this.socket.close();
};

function round(v) {
    return Math.round((v || 0) * 1000) / 1000;
}

var current = null;

export function start(dotnet) {
    if (current) current.stop();
    current = new Pad(dotnet);
    current.keepAwake();
    current.socket.connect();
}

export function state(buttons, lx, ly, rx, ry, lt, rt, now) {
    if (current) current.state(buttons, lx, ly, rx, ry, lt, rt, now);
}

export function stop() {
    if (current) current.stop();
    current = null;
}
