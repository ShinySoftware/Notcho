// A relative dial's wheel on the phone: an endless jog wheel spun with a thumb, each notch a step for the computer. The
// finger's movement never goes through Blazor: this script turns and draws the wheel, ticks the vibration motor at
// each notch, and hands DialTile the notches turned, one call at a time, adding up whatever turns while one is on its
// way, so a fast spin becomes a few requests rather than dozens. A canvas wider than tall is a thumb wheel seen from its
// edge, ribs passing under the finger (a dial card on a phone held upright); one at least half as tall as it is wide is a round jog wheel turned
// round its centre (a phone on its side, where the card is taller). An ES module, imported by DialTile.

/** A notch every rib of the thumb wheel: 36 a turn. */
var RibAngle = Math.PI / 18;

/** A notch every 15 degrees round the jog wheel: 24 a turn, about what a hardware jog wheel clicks. */
var Notch = Math.PI / 12;

/** A touch that moves less than this, in pixels, is a tap: the dial's press. */
var TapSlop = 8;

function vibrate(ms) {
    if (navigator.vibrate) {
        try { navigator.vibrate(ms); } catch (e) { }
    }
}

function Wheel(canvas, dotnet) {
    this.canvas = canvas;
    this.dotnet = dotnet;
    this.angle = 0;        // how far it's turned, for drawing
    this.carried = 0;      // turned since the last notch, in radians
    this.pending = 0;      // notches not yet sent
    this.sending = false;
    this.pointer = null;
    this.last = null;      // the finger's last x (thumb wheel) or angle (jog wheel)
    this.travel = 0;       // how far the finger went, for telling a tap from a turn
    this.cleanups = [];
    var self = this;
    var handler = function (e) { self.onPointer(e); };
    ['pointerdown', 'pointermove', 'pointerup', 'pointercancel'].forEach(function (name) {
        canvas.addEventListener(name, handler, { passive: false });
        self.cleanups.push(function () { canvas.removeEventListener(name, handler, { passive: false }); });
    });
    if (window.ResizeObserver) {
        var observer = new ResizeObserver(function () { self.draw(); });
        observer.observe(canvas);
        this.cleanups.push(function () { observer.disconnect(); });
    }
    this.draw();
}

Wheel.prototype.enabled = function () {
    var dial = this.canvas.closest ? this.canvas.closest('.dial') : null;
    return !dial || !dial.classList.contains('disabled');
};

/** Round when there's height for it, a thumb wheel otherwise. */
Wheel.prototype.round = function () {
    var box = this.canvas.getBoundingClientRect();
    return box.height >= box.width * 0.5;
};

Wheel.prototype.where = function (e) {
    var box = this.canvas.getBoundingClientRect();
    if (!this.round())
        return e.clientX;
    return Math.atan2(e.clientY - (box.top + box.height / 2), e.clientX - (box.left + box.width / 2));
};

/** The radius a thumb wheel's ribs turn on, in pixels: half its width. */
Wheel.prototype.radius = function () {
    return Math.max(20, this.canvas.getBoundingClientRect().width / 2);
};

Wheel.prototype.onPointer = function (e) {
    e.preventDefault();
    if (e.type === 'pointerdown') {
        if (this.pointer !== null || !this.enabled()) return;
        this.pointer = e.pointerId;
        try { this.canvas.setPointerCapture(e.pointerId); } catch (x) { }
        this.last = this.where(e);
        this.travel = 0;
        this.startX = e.clientX;
        this.startY = e.clientY;
        this.canvas.classList.add('turning');
        return;
    }
    if (e.pointerId !== this.pointer) return;
    if (e.type !== 'pointermove') {
        this.pointer = null;
        this.canvas.classList.remove('turning');
        if (e.type === 'pointerup' && this.travel < TapSlop) {
            vibrate(10);
            try { this.dotnet.invokeMethodAsync('OnWheelTap'); } catch (x) { }
        }
        return;
    }

    this.travel = Math.max(this.travel, Math.hypot(e.clientX - this.startX, e.clientY - this.startY));
    var now = this.where(e);
    var turned;
    var size;
    if (this.round()) {
        turned = now - this.last;
        // Across the left edge, atan2 jumps by a whole turn: take the short way round.
        if (turned > Math.PI) turned -= 2 * Math.PI;
        if (turned < -Math.PI) turned += 2 * Math.PI;
        size = Notch;
    } else {
        // Right is forward: the ribs roll the way the thumb goes.
        turned = (now - this.last) / this.radius();
        size = RibAngle;
    }
    this.last = now;
    this.angle += turned;
    this.carried += turned;
    var notches = Math.trunc(this.carried / size);
    this.carried -= notches * size;
    this.draw();
    if (notches !== 0) {
        vibrate(4);
        this.turn(notches);
    }
};

/** Sends the notches turned, one request at a time; what's turned meanwhile goes with the next. */
Wheel.prototype.turn = function (notches) {
    this.pending += notches;
    if (this.sending) return;
    var self = this;
    var next = function () {
        if (self.pending === 0 || self.stopped) {
            self.sending = false;
            return;
        }
        var send = self.pending;
        self.pending = 0;
        self.sending = true;
        Promise.resolve(self.dotnet.invokeMethodAsync('OnWheelTurn', send)).then(next, next);
    };
    next();
};

Wheel.prototype.draw = function () {
    var canvas = this.canvas;
    var box = canvas.getBoundingClientRect();
    var ratio = window.devicePixelRatio || 1;
    var w = Math.max(1, Math.round(box.width * ratio));
    var h = Math.max(1, Math.round(box.height * ratio));
    if (canvas.width !== w) canvas.width = w;
    if (canvas.height !== h) canvas.height = h;
    var g = canvas.getContext('2d');
    if (!g) return;
    g.setTransform(ratio, 0, 0, ratio, 0, 0);
    g.clearRect(0, 0, box.width, box.height);
    var mark = canvas.dataset.mark || '#FFC93C';
    var alpha = this.enabled() ? 1 : 0.45;
    if (this.round())
        this.drawRound(g, box.width, box.height, mark, alpha);
    else
        this.drawStrip(g, box.width, box.height, mark, alpha);
};

/** A thumb wheel from its edge: a dark cylinder, its ribs bunching at the ends, the mark at the middle. */
Wheel.prototype.drawStrip = function (g, w, h, mark, alpha) {
    var r = w / 2;
    var radius = Math.min(h / 2.4, 14);
    g.globalAlpha = alpha;
    var shade = g.createLinearGradient(0, 0, w, 0);
    shade.addColorStop(0, '#0A0705');
    shade.addColorStop(0.5, '#3A2C22');
    shade.addColorStop(1, '#0A0705');
    g.fillStyle = shade;
    roundRect(g, 0.5, 2, w - 1, h - 4, radius);
    g.fill();

    var start = this.angle % RibAngle;
    for (var a = start - Math.PI / 2; a <= Math.PI / 2; a += RibAngle) {
        var facing = Math.cos(a);
        if (facing > 0.08) {
            var x = r + r * 0.94 * Math.sin(a);
            g.strokeStyle = 'rgba(255, 245, 225, ' + (0.10 + 0.55 * facing) + ')';
            g.lineWidth = 1 + 1.8 * facing;
            g.beginPath();
            g.moveTo(x, 7);
            g.lineTo(x, h - 7);
            g.stroke();
        }
    }

    g.fillStyle = mark;
    roundRect(g, r - 2, 0, 4, 8, 2);
    g.fill();
    roundRect(g, r - 2, h - 8, 4, 8, 2);
    g.fill();
    g.strokeStyle = 'rgba(255, 255, 255, 0.10)';
    g.lineWidth = 1;
    roundRect(g, 0.5, 2, w - 1, h - 4, radius);
    g.stroke();
    g.globalAlpha = 1;
};

/** A round jog wheel: a rim of ticks, a dished face and a dimple for the thumb, all turning with the finger. */
Wheel.prototype.drawRound = function (g, w, h, mark, alpha) {
    var cx = w / 2;
    var cy = h / 2;
    var r = Math.min(w, h) / 2 - 3;
    g.globalAlpha = alpha;
    var face = g.createRadialGradient(cx - r * 0.25, cy - r * 0.3, r * 0.1, cx, cy, r);
    face.addColorStop(0, '#4A382B');
    face.addColorStop(0.7, '#241A13');
    face.addColorStop(1, '#0A0705');
    g.fillStyle = face;
    g.beginPath();
    g.arc(cx, cy, r, 0, 2 * Math.PI);
    g.fill();

    for (var i = 0; i < 24; i++) {
        var a = this.angle + i * Notch;
        g.strokeStyle = i % 6 === 0 ? 'rgba(255, 245, 225, 0.75)' : 'rgba(255, 245, 225, 0.30)';
        g.lineWidth = i % 6 === 0 ? 2.5 : 1.5;
        g.beginPath();
        g.moveTo(cx + Math.cos(a) * (r - 3), cy + Math.sin(a) * (r - 3));
        g.lineTo(cx + Math.cos(a) * (r - 11), cy + Math.sin(a) * (r - 11));
        g.stroke();
    }

    var d = this.angle - Math.PI / 2;
    g.fillStyle = 'rgba(0, 0, 0, 0.55)';
    g.beginPath();
    g.arc(cx + Math.cos(d) * r * 0.58, cy + Math.sin(d) * r * 0.58, Math.max(6, r * 0.14), 0, 2 * Math.PI);
    g.fill();

    g.strokeStyle = 'rgba(255, 255, 255, 0.10)';
    g.lineWidth = 1;
    g.beginPath();
    g.arc(cx, cy, r * 0.32, 0, 2 * Math.PI);
    g.stroke();

    // The mark at the top, where a notch lines up.
    g.fillStyle = mark;
    roundRect(g, cx - 2, cy - r - 3, 4, 9, 2);
    g.fill();
    g.globalAlpha = 1;
};

function roundRect(g, x, y, w, h, r) {
    g.beginPath();
    g.moveTo(x + r, y);
    g.arcTo(x + w, y, x + w, y + h, r);
    g.arcTo(x + w, y + h, x, y + h, r);
    g.arcTo(x, y + h, x, y, r);
    g.arcTo(x, y, x + w, y, r);
    g.closePath();
}

Wheel.prototype.stop = function () {
    this.stopped = true;
    this.cleanups.forEach(function (c) { c(); });
    this.cleanups = [];
};

/** Starts a wheel on a canvas; the result is handed back to stop it. */
export function start(canvas, dotnet) {
    return new Wheel(canvas, dotnet);
}

/** Redraws a wheel (its colour or whether it can be turned changed). */
export function redraw(wheel) {
    if (wheel) wheel.draw();
}

export function stop(wheel) {
    if (wheel) wheel.stop();
}
