// The Draw page: the computer's display in miniature, drawn on with the Draw chip's tools, and a laser pointed by tilting
// the phone. This script owns the tools, the pad, the slide behind it and the phone's tilt; the line to the computer is
// the draw hub, held by DrawPad (DeckHubLink, so it falls back to server-sent events where the phone won't open a
// WebSocket). Frames go out through DrawPad's Send, moves at most once an animation frame (the last place the finger got
// to), and come in through told(). Points go to the computer as shares of the display (0 to 1), so the pad only has to
// have the display's shape. What's drawn is also drawn here, faintly, so the finger can see its line. An ES module, which
// DrawPad imports the first time the page shows.

var TokenKey = 'notcho.deck.token';

/** How far the phone turns, in degrees, to sweep the laser across the display, and down it. */
var AirAcross = 40;
var AirDown = 28;

/** The picture of the slide behind the pad, fetched from the presenter module (the same the Slides page shows). */
var SlideWidth = 480;

function vibrate(ms) {
    if (navigator.vibrate) {
        try { navigator.vibrate(ms); } catch (e) { }
    }
}

function clamp(v) {
    return Math.max(0, Math.min(1, v));
}

/** The shortest turn from one compass heading to another, in degrees. */
function turn(from, to) {
    var d = to - from;
    while (d > 180) d -= 360;
    while (d < -180) d += 360;
    return d;
}

function DrawPage(root, dotnet, strings) {
    this.root = root;
    this.dotnet = dotnet;
    this.strings = strings || {};
    this.pad = root.querySelector('.drawpad-pad');
    this.ink = root.querySelector('.drawpad-ink');
    this.slide = root.querySelector('.drawpad-slide');
    this.toolsBar = root.querySelector('.drawpad-tools');
    this.screensPick = root.querySelector('.drawpad-screens');
    this.airButton = root.querySelector('.drawpad-air');
    this.ready = false;
    this.stopped = false;
    this.tools = [];
    this.screens = [];
    this.screen = null;          // the display drawn on now
    this.tool = null;            // the tool picked
    this.finger = null;          // the pointer drawing on the pad
    this.shapes = [];            // what's drawn, as it's shown here: { tool, points, lasts }
    this.current = null;         // the shape the finger is drawing
    this.pending = null;         // a move waiting for the next frame
    this.frame = 0;
    this.slideKey = null;        // the slide the picture shows
    this.slideUrl = null;
    this.air = null;             // the tilt the laser started from, while the button's held
    this.airPending = null;
    this.cleanups = [];
    this.live = false;           // the hub's line is up
    this.refusal = null;         // why drawing was refused, while it is
    this.listen();
    this.layout();
    this.showAirAvailability();
}

DrawPage.prototype.status = function (state, message) {
    this.root.dataset.state = state;
    try { this.dotnet.invokeMethodAsync('OnStatus', state, message || null); } catch (e) { }
};

/**
 * Where DrawPad's line to the hub stands (DeckLinkStatus): live, connecting, offline, unpaired, denied or gone. Only live
 * and told it's ready does the pad draw; a line that drops mid-stroke lets go of the finger.
 */
DrawPage.prototype.link = function (state) {
    this.live = state === 'live';
    if (this.live) {
        // Told it was ready before the line counted as live (the join's answer can beat it): the pick is said now.
        if (this.ready && this.tool) this.send({ t: 'tool', id: this.tool.id });
        if (this.ready) this.status('ready');
        else if (this.refusal !== null) this.status('denied', this.refusal);
        else this.status('connecting');
        return;
    }
    this.finger = null;
    this.current = null;
    this.pending = null;
    this.paint();
    if (state === 'connecting') this.status('connecting');
    else if (state === 'unpaired') this.status('unpaired');
    // Not allowed this page (Settings ▸ Paired Devices on the computer): said so, and tried again now and then, as it may be.
    else if (state === 'denied') this.status('denied', this.strings.notAllowed);
    else this.status('offline');
};

/** A frame for the computer, through DrawPad's Send (which sends what piles up meanwhile as one call); false when it can't go. */
DrawPage.prototype.send = function (frame) {
    if (!this.ready || !this.live || this.stopped) return false;
    try {
        this.dotnet.invokeMethodAsync('Send', JSON.stringify(frame)).catch(function () { });
    } catch (e) {
        return false;
    }
    return true;
};

DrawPage.prototype.onFrame = function (frame) {
    if (frame.t === 'denied') {
        this.ready = false;
        this.refusal = frame.message || this.strings.notAllowed || '';
        this.status('denied', frame.message);
        return;
    }
    if (frame.t === 'ready') {
        this.ready = true;
        this.refusal = null;
        this.tools = frame.tools || [];
        this.screens = frame.screens || [];
        this.drawTools();
        this.drawScreens();
        if (this.live) this.status('ready');
        // The pick made before a reconnect still holds here: the computer hears it again.
        if (this.tool) this.send({ t: 'tool', id: this.tool.id });
    }
    if (frame.t === 'ready' || frame.t === 'screen') {
        this.onScreen(frame.screen, frame.deck, frame.slide);
    }
};

// ---- The tools and the displays ------------------------------------------------------------

DrawPage.prototype.drawTools = function () {
    var self = this;
    var keep = this.tool && this.tools.find(function (t) { return t.id === self.tool.id; });
    this.tool = keep || this.tools.find(function (t) { return !t.points; }) || this.tools[0] || null;
    this.toolsBar.textContent = '';
    this.tools.forEach(function (tool) {
        var button = document.createElement('button');
        button.className = 'drawpad-tool' + (self.tool && self.tool.id === tool.id ? ' on' : '');
        button.setAttribute('role', 'radio');
        button.setAttribute('aria-checked', self.tool && self.tool.id === tool.id ? 'true' : 'false');
        var dot = document.createElement('span');
        dot.className = 'drawpad-dot' + (tool.points ? ' points' : '');
        dot.style.background = tool.colour;
        var name = document.createElement('span');
        name.textContent = tool.name;
        button.appendChild(dot);
        button.appendChild(name);
        button.addEventListener('click', function () { self.pick(tool); });
        self.toolsBar.appendChild(button);
    });
    if (this.tool) this.send({ t: 'tool', id: this.tool.id });
};

/** Another tool: what the last drew to stay only while held goes, here as on the screen. */
DrawPage.prototype.pick = function (tool) {
    if (this.tool && this.tool.id === tool.id) return;
    this.tool = tool;
    this.shapes = this.shapes.filter(function (s) { return s.lasts; });
    this.send({ t: 'tool', id: tool.id });
    this.drawTools();
    this.paint();
    vibrate(8);
};

DrawPage.prototype.drawScreens = function () {
    var self = this;
    this.screensPick.textContent = '';
    this.screens.forEach(function (s, i) {
        var option = document.createElement('option');
        option.value = s.id;
        option.textContent = s.name || (self.strings.mainDisplay + ' ' + (i + 1));
        self.screensPick.appendChild(option);
    });
    this.root.dataset.screens = String(this.screens.length);
};

DrawPage.prototype.onScreen = function (id, deck, slide) {
    var screen = this.screens.find(function (s) { return s.id === id; }) || this.screens[0] || null;
    var changed = !this.screen || !screen || this.screen.id !== screen.id;
    this.screen = screen;
    if (screen) this.screensPick.value = screen.id;
    if (changed) {
        // Another display: what was drawn here was drawn on the last one.
        this.shapes = [];
        this.layout();
    }
    this.showSlide(deck, slide);
};

/** The slide behind the pad, while the slide show fills the display drawn on; fetched with the token, as images need it. */
DrawPage.prototype.showSlide = function (deck, slide) {
    var key = deck && slide !== null && slide !== undefined ? deck + '-' + slide : null;
    if (key === this.slideKey) return;
    this.slideKey = key;
    if (!key) {
        this.setSlide(null);
        return;
    }
    var self = this;
    var token = null;
    try { token = localStorage.getItem(TokenKey); } catch (e) { }
    var name = deck + '-' + slide + '-' + SlideWidth + '.webp';
    fetch('/api/p/presenter/f/' + encodeURIComponent(name), { headers: token ? { Authorization: 'Bearer ' + token } : {} })
        .then(function (r) { return r.ok ? r.blob() : null; })
        .then(function (blob) {
            // Moved on while it came.
            if (self.slideKey !== key) return;
            self.setSlide(blob ? URL.createObjectURL(blob) : null);
        })
        .catch(function () { });
};

DrawPage.prototype.setSlide = function (url) {
    if (this.slideUrl) URL.revokeObjectURL(this.slideUrl);
    this.slideUrl = url;
    if (url) this.slide.src = url;
    else this.slide.removeAttribute('src');
    this.root.dataset.slide = url ? '1' : '0';
};

// ---- The pad ----------------------------------------------------------------------------------

/** The pad has the display's shape, as big as the room allows (fitted here: CSS can't hold a ratio under a capped height), and its ink its pixels. */
DrawPage.prototype.layout = function () {
    var w = this.screen ? this.screen.width : 16;
    var h = this.screen ? this.screen.height : 9;
    var room = this.pad.parentElement.getBoundingClientRect();
    var width = Math.max(1, Math.min(room.width, room.height * w / h));
    this.pad.style.width = width + 'px';
    this.pad.style.height = (width * h / w) + 'px';
    var box = this.pad.getBoundingClientRect();
    var ratio = window.devicePixelRatio || 1;
    this.ink.width = Math.max(1, Math.round(box.width * ratio));
    this.ink.height = Math.max(1, Math.round(box.height * ratio));
    this.paint();
};

DrawPage.prototype.share = function (e) {
    var box = this.pad.getBoundingClientRect();
    return { x: clamp((e.clientX - box.left) / Math.max(1, box.width)), y: clamp((e.clientY - box.top) / Math.max(1, box.height)) };
};

DrawPage.prototype.onPointer = function (e) {
    e.preventDefault();
    if (!this.ready || !this.tool) return;
    if (e.type === 'pointerdown') {
        if (this.finger !== null) return;
        this.finger = e.pointerId;
        try { this.pad.setPointerCapture(e.pointerId); } catch (x) { }
        var at = this.share(e);
        this.send({ t: 'down', x: at.x, y: at.y });
        this.current = { tool: this.tool, points: [at, at], lasts: this.tool.lasts, pointer: at };
        this.paint();
        vibrate(6);
        return;
    }
    if (e.pointerId !== this.finger) return;
    if (e.type === 'pointermove') {
        this.pending = this.share(e);
        this.schedule();
        return;
    }
    // Lifted, or the system took the touch.
    this.flush();
    this.finger = null;
    this.send({ t: 'up' });
    var done = this.current;
    this.current = null;
    if (done && !done.tool.points && this.isShape(done)) this.shapes.push(done);
    this.paint();
};

/** Moves go once a frame, however many the finger makes. */
DrawPage.prototype.schedule = function () {
    var self = this;
    if (this.frame) return;
    this.frame = requestAnimationFrame(function () {
        self.frame = 0;
        self.flush();
    });
};

DrawPage.prototype.flush = function () {
    if (this.pending && this.current) {
        var at = this.pending;
        this.send({ t: 'move', x: at.x, y: at.y });
        if (this.current.tool.kind === 'Pen') this.current.points.push(at);
        else this.current.points[1] = at;
        this.current.pointer = at;
        this.paint();
    }
    this.pending = null;
    if (this.airPending) {
        this.send({ t: 'point', x: this.airPending.x, y: this.airPending.y });
        this.airPending = null;
    }
};

/** Anything but a pen needs a drag to be a shape, as on the computer. */
DrawPage.prototype.isShape = function (shape) {
    if (shape.tool.kind === 'Pen') return true;
    var a = shape.points[0], b = shape.points[shape.points.length - 1];
    return Math.abs(a.x - b.x) + Math.abs(a.y - b.y) > 0.01;
};

DrawPage.prototype.clear = function () {
    this.shapes = [];
    this.send({ t: 'clear' });
    this.paint();
    vibrate(12);
};

/** What's drawn, as it is on the screen: each tool's line scaled from the display's points to the pad's pixels. */
DrawPage.prototype.paint = function () {
    var g = this.ink.getContext('2d');
    var w = this.ink.width, h = this.ink.height;
    g.clearRect(0, 0, w, h);
    var scale = this.screen ? w / this.screen.width : 1;
    var all = this.current ? this.shapes.concat([this.current]) : this.shapes;
    all.forEach(function (shape) {
        var tool = shape.tool;
        var p = shape.points;
        g.save();
        g.strokeStyle = tool.colour;
        g.fillStyle = tool.colour;
        g.lineCap = 'round';
        g.lineJoin = 'round';
        if (tool.points) {
            // A pointer leaves nothing: just a dot where the finger is.
            var at = shape.pointer || p[p.length - 1];
            g.globalAlpha = 0.85;
            g.beginPath();
            g.arc(at.x * w, at.y * h, Math.max(6, Math.min(tool.width, 40) * scale), 0, Math.PI * 2);
            g.fill();
            g.restore();
            return;
        }
        g.lineWidth = Math.max(1.5, tool.width * scale);
        var a = { x: p[0].x * w, y: p[0].y * h };
        var b = { x: p[p.length - 1].x * w, y: p[p.length - 1].y * h };
        g.beginPath();
        if (tool.kind === 'Pen') {
            g.moveTo(a.x, a.y);
            for (var i = 1; i < p.length; i++) g.lineTo(p[i].x * w, p[i].y * h);
            g.stroke();
        } else if (tool.kind === 'Arrow') {
            var angle = Math.atan2(b.y - a.y, b.x - a.x);
            var head = Math.max(8, g.lineWidth * 3);
            g.moveTo(a.x, a.y);
            g.lineTo(b.x, b.y);
            g.stroke();
            g.beginPath();
            g.moveTo(b.x, b.y);
            g.lineTo(b.x - head * Math.cos(angle - 0.45), b.y - head * Math.sin(angle - 0.45));
            g.lineTo(b.x - head * Math.cos(angle + 0.45), b.y - head * Math.sin(angle + 0.45));
            g.closePath();
            g.fill();
        } else if (tool.kind === 'Circle') {
            g.ellipse((a.x + b.x) / 2, (a.y + b.y) / 2, Math.abs(b.x - a.x) / 2, Math.abs(b.y - a.y) / 2, 0, 0, Math.PI * 2);
            g.stroke();
        } else {
            g.strokeRect(Math.min(a.x, b.x), Math.min(a.y, b.y), Math.abs(b.x - a.x), Math.abs(b.y - a.y));
        }
        g.restore();
    });
};

// ---- The air laser ----------------------------------------------------------------------------

/** Tilting needs the browser's orientation events, which iOS only gives a secure (HTTPS) page, and only once asked. */
DrawPage.prototype.showAirAvailability = function () {
    var can = typeof window.DeviceOrientationEvent !== 'undefined' && window.isSecureContext;
    this.root.dataset.air = can ? 'yes' : 'no';
};

DrawPage.prototype.airDown = function (e) {
    e.preventDefault();
    if (this.root.dataset.air !== 'yes' || !this.ready) return;
    var self = this;
    var asking = typeof DeviceOrientationEvent.requestPermission === 'function'
        ? DeviceOrientationEvent.requestPermission()
        : Promise.resolve('granted');
    this.airHeld = true;
    this.airButton.classList.add('on');
    asking.then(function (answer) {
        if (answer !== 'granted') {
            self.root.dataset.air = 'no';
            return;
        }
        // Still held once it was allowed: start from wherever the phone points now.
        if (self.airHeld) self.air = { start: null };
    }).catch(function () { self.root.dataset.air = 'no'; });
    vibrate(8);
};

DrawPage.prototype.airUp = function () {
    if (!this.airHeld) return;
    this.airHeld = false;
    this.air = null;
    this.airPending = null;
    this.airButton.classList.remove('on');
    this.send({ t: 'hide' });
};

/** The phone turned: the laser moves from the middle of the display, as far as the phone's turned since the button went down. */
DrawPage.prototype.onTilt = function (e) {
    if (!this.air || e.alpha === null || e.beta === null) return;
    if (!this.air.start) {
        this.air.start = { alpha: e.alpha, beta: e.beta };
        return;
    }
    var across = -turn(this.air.start.alpha, e.alpha) / AirAcross;
    var down = -(e.beta - this.air.start.beta) / AirDown;
    this.airPending = { x: clamp(0.5 + across), y: clamp(0.5 + down) };
    this.schedule();
};

// ---- Wiring ----------------------------------------------------------------------------------

DrawPage.prototype.on = function (target, name, handler, options) {
    target.addEventListener(name, handler, options);
    this.cleanups.push(function () { target.removeEventListener(name, handler, options); });
};

DrawPage.prototype.listen = function () {
    var self = this;
    var pointer = function (e) { self.onPointer(e); };
    ['pointerdown', 'pointermove', 'pointerup', 'pointercancel'].forEach(function (name) {
        self.on(self.pad, name, pointer, { passive: false });
    });
    this.on(this.root.querySelector('.drawpad-clear'), 'click', function () { self.clear(); });
    this.on(this.airButton, 'pointerdown', function (e) { self.airDown(e); }, { passive: false });
    ['pointerup', 'pointercancel', 'pointerleave'].forEach(function (name) {
        self.on(self.airButton, name, function () { self.airUp(); });
    });
    this.on(this.screensPick, 'change', function () { self.send({ t: 'screen', id: self.screensPick.value }); });
    this.on(window, 'deviceorientation', function (e) { self.onTilt(e); });
    this.on(window, 'resize', function () { self.layout(); });
    // The room the pad has settles after the page's first layout, and changes as the bar or the keyboard come and go.
    if (typeof ResizeObserver === 'function') {
        var watch = new ResizeObserver(function () { self.layout(); });
        watch.observe(this.pad.parentElement);
        this.cleanups.push(function () { watch.disconnect(); });
    }
};

DrawPage.prototype.stop = function () {
    this.stopped = true;
    this.airUp();
    if (this.frame) cancelAnimationFrame(this.frame);
    this.cleanups.forEach(function (c) { c(); });
    this.cleanups = [];
    this.setSlide(null);
};

var current = null;

/** Starts the page: the strings it shows come as plain arguments (the display's name, the not-allowed message). */
export function start(root, dotnet, mainDisplay, notAllowed) {
    if (current) current.stop();
    current = new DrawPage(root, dotnet, { mainDisplay: mainDisplay, notAllowed: notAllowed });
}

/** A frame from the computer, as DrawPad heard it from the hub (JSON). */
export function told(json) {
    if (!current) return;
    var frame;
    try { frame = JSON.parse(json); } catch (e) { return; }
    current.onFrame(frame);
}

/** Where DrawPad's line to the hub stands now. */
export function link(state) {
    if (current) current.link(state);
}

export function stop() {
    if (current) current.stop();
    current = null;
}
