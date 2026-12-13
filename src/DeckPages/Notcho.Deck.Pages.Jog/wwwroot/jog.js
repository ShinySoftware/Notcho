// The Jog page: a wheel turned with a finger, each notch a step for the computer, and the shuttle keys. This script owns
// the Remote page's input socket (the same module, so the same permission) and the wheel's turning, so a finger's
// movement never goes through Blazor. Blazor draws the page, says what a notch does (data-mode, data-coarse) and hears
// the status. An ES module, which JogPage imports the first time the page shows.
import { DeckSocket } from '../Notcho.Deck.Web.Sdk/deck-socket.js';

/** A notch every 15 degrees: 24 a turn, about what a hardware jog wheel clicks. */
var Notch = Math.PI / 12;

/** Pixels a notch scrolls, fine and coarse. */
var FineScroll = 30;
var CoarseScroll = 120;

function vibrate(ms) {
    if (navigator.vibrate) {
        try { navigator.vibrate(ms); } catch (e) { }
    }
}

function Jog(root, dotnet) {
    this.root = root;
    this.dotnet = dotnet;
    this.wheel = root.querySelector('.jog-wheel');
    this.dimple = root.querySelector('.jog-dimple');
    this.ready = false;
    this.stopped = false;
    this.pointer = null;   // the finger turning the wheel
    this.lastAngle = 0;    // where it was, in radians round the centre
    this.turned = 0;       // turned since the last notch
    this.shown = 0;        // the dimple's angle, for drawing
    this.cleanups = [];
    this.socket = this.createSocket();
    this.listen();
    this.socket.connect();
}

Jog.prototype.status = function (state, message) {
    this.root.dataset.state = state;
    try { this.dotnet.invokeMethodAsync('OnStatus', state, message || null); } catch (e) { }
};

/** The Remote page's socket: refused but kept open while the computer won't take input, and tried again after a drop. */
Jog.prototype.createSocket = function () {
    var self = this;
    return new DeckSocket('/api/p/remote', {
        unpaired: function () { self.status('unpaired'); },
        connecting: function () { self.status('connecting'); },
        frame: function (frame) {
            if (frame.t === 'ready') {
                self.ready = true;
                self.socket.resetBackoff();
                self.status('ready');
            } else if (frame.t === 'denied') {
                self.ready = false;
                self.socket.resetBackoff();
                self.status('denied', frame.message);
            }
        },
        closed: function () {
            self.ready = false;
            if (self.stopped) return false;
            self.status('offline');
            return true;
        }
    }, 10000);
};

Jog.prototype.send = function (frame) {
    if (!this.ready) return false;
    return this.socket.send(frame);
};

Jog.prototype.on = function (target, name, handler, options) {
    target.addEventListener(name, handler, options);
    this.cleanups.push(function () { target.removeEventListener(name, handler, options); });
};

Jog.prototype.listen = function () {
    var self = this;
    var turn = function (e) { self.onPointer(e); };
    ['pointerdown', 'pointermove', 'pointerup', 'pointercancel'].forEach(function (name) {
        self.on(self.wheel, name, turn, { passive: false });
    });
    // The shuttle keys: one press each, as tapped.
    this.on(this.root, 'click', function (e) {
        var button = e.target.closest ? e.target.closest('[data-key]') : null;
        if (!button) return;
        if (self.send({ t: 'key', code: button.dataset.key, mods: [] })) vibrate(10);
    });
};

/** The finger's angle round the wheel's centre, in radians. */
Jog.prototype.angle = function (e) {
    var box = this.wheel.getBoundingClientRect();
    return Math.atan2(e.clientY - (box.top + box.height / 2), e.clientX - (box.left + box.width / 2));
};

Jog.prototype.onPointer = function (e) {
    e.preventDefault();
    if (e.type === 'pointerdown') {
        if (this.pointer !== null) return;
        this.pointer = e.pointerId;
        try { this.wheel.setPointerCapture(e.pointerId); } catch (x) { }
        this.lastAngle = this.angle(e);
        this.turned = 0;
        this.wheel.classList.add('turning');
        return;
    }
    if (e.pointerId !== this.pointer) return;
    if (e.type !== 'pointermove') {
        this.pointer = null;
        this.wheel.classList.remove('turning');
        return;
    }

    var now = this.angle(e);
    var delta = now - this.lastAngle;
    // Across the left edge, atan2 jumps by a whole turn: take the short way round.
    if (delta > Math.PI) delta -= 2 * Math.PI;
    if (delta < -Math.PI) delta += 2 * Math.PI;
    this.lastAngle = now;
    this.turned += delta;
    this.shown += delta;
    this.dimple.style.transform = 'rotate(' + this.shown + 'rad)';

    while (Math.abs(this.turned) >= Notch) {
        var forward = this.turned > 0;
        this.turned -= forward ? Notch : -Notch;
        this.step(forward);
    }
};

/** One notch: clockwise is forward (the next frame, scrolling down or right). */
Jog.prototype.step = function (forward) {
    var coarse = this.root.dataset.coarse === '1';
    var mode = this.root.dataset.mode;
    var sent;
    if (mode === 'scroll') {
        var dy = (coarse ? CoarseScroll : FineScroll) * (forward ? 1 : -1);
        sent = this.send({ t: 'wheel', dx: 0, dy: dy });
    } else if (mode === 'sideways') {
        var dx = (coarse ? CoarseScroll : FineScroll) * (forward ? 1 : -1);
        sent = this.send({ t: 'wheel', dx: dx, dy: 0 });
    } else {
        sent = this.send({ t: 'key', code: forward ? 'ArrowRight' : 'ArrowLeft', mods: coarse ? ['shift'] : [] });
    }
    if (sent) vibrate(4);
};

Jog.prototype.stop = function () {
    this.stopped = true;
    this.cleanups.forEach(function (c) { c(); });
    this.cleanups = [];
    this.socket.close();
};

var current = null;

export function start(root, dotnet) {
    if (current) current.stop();
    current = new Jog(root, dotnet);
}

export function stop() {
    if (current) current.stop();
    current = null;
}
