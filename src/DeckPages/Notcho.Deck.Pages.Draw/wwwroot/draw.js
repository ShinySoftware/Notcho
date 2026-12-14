// The Draw page: the computer's display in miniature, drawn on with the Draw chip's tools, magnified where a finger
// touches it (Draw's loupe), and a laser pointed by tilting the phone. This script owns the tools, the pad, the slide
// behind it, the magnifier's zoom, lens and pin, and the phone's tilt; the line to the computer is
// the draw hub, held by DrawPad (DeckHubLink, so it falls back to server-sent events where the phone won't open a
// WebSocket). Frames go out through DrawPad's Send, moves at most once an animation frame (the last place the finger got
// to), and come in through told(). Points go to the computer as shares of the display (0 to 1), so the pad only has to
// have the display's shape. What's drawn is also drawn here, faintly, so the finger can see its line. An ES module, which
// DrawPad imports the first time the page shows.

var TokenKey = 'notcho.deck.token';

/** Where the phone keeps its magnifier's zoom and lens, so the next visit starts where this one left off. */
var ZoomKey = 'notcho.deck.draw.zoom';
var LensKey = 'notcho.deck.draw.lens';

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

/** A number kept between two others. */
function within(v, min, max) {
    return Math.max(min, Math.min(max, v));
}

/** A number the phone remembered, or null when it has none (or can't say: a private window). */
function remembered(key) {
    try {
        var v = parseFloat(localStorage.getItem(key));
        return isFinite(v) ? v : null;
    } catch (e) {
        return null;
    }
}

function remember(key, value) {
    try { localStorage.setItem(key, String(value)); } catch (e) { }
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
    this.zoomLabel = root.querySelector('.drawpad-zoom');
    this.pinButton = root.querySelector('.drawpad-pin');
    this.whyNote = root.querySelector('.drawpad-magnify-why');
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
    this.magnifier = null;       // the computer's magnifier: whether it can, why not, where it starts and how far it goes
    this.magnifying = false;     // Magnify is picked rather than a tool
    this.zoom = null;            // the loupe's zoom and lens, the phone's own once the computer has said where to start
    this.lens = null;
    this.loupe = null;           // where the loupe is on the display (shares), while it shows
    this.loupePending = null;    // a move of the loupe waiting for the next frame
    this.pinned = false;         // the loupe stays where it is when the finger lifts
    this.fingers = {};           // the fingers on the pad while magnifying, by pointer id
    this.lensFinger = null;      // the finger that moves the loupe
    this.pinch = null;           // two fingers pinching: how far apart they started, and the zoom then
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
    // The computer puts the loupe away when the line goes: here too.
    this.fingers = {};
    this.lensFinger = null;
    this.pinch = null;
    this.loupe = null;
    this.loupePending = null;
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
        this.onMagnifier(frame.magnifier || null);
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
        var picked = !self.magnifying && self.tool && self.tool.id === tool.id;
        button.className = 'drawpad-tool' + (picked ? ' on' : '');
        button.setAttribute('role', 'radio');
        button.setAttribute('aria-checked', picked ? 'true' : 'false');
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
    if (this.magnifier) {
        // The computer's loupe, after the tools: marked when the computer can't magnify, and a tap says why.
        var magnify = document.createElement('button');
        magnify.className = 'drawpad-tool drawpad-magnify' + (this.magnifying ? ' on' : '') + (this.magnifier.can ? '' : ' cant');
        magnify.setAttribute('role', 'radio');
        magnify.setAttribute('aria-checked', this.magnifying ? 'true' : 'false');
        var glass = document.createElement('span');
        glass.className = 'drawpad-glass';
        glass.setAttribute('aria-hidden', 'true');
        var label = document.createElement('span');
        label.textContent = this.strings.magnify || 'Magnify';
        magnify.appendChild(glass);
        magnify.appendChild(label);
        magnify.addEventListener('click', function () { self.pickMagnify(); });
        this.toolsBar.appendChild(magnify);
    }
    if (this.tool) this.send({ t: 'tool', id: this.tool.id });
};

/** Another tool: what the last drew to stay only while held goes, here as on the screen. */
DrawPage.prototype.pick = function (tool) {
    var same = this.tool && this.tool.id === tool.id;
    if (this.magnifying) this.stopMagnifying();
    else if (same) return;
    this.tool = tool;
    // Back from Magnify to the same tool: it's still held, and so is what it drew.
    if (!same) this.shapes = this.shapes.filter(function (s) { return s.lasts; });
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
    if (!this.ready) return;
    if (this.magnifying) {
        this.onLensPointer(e);
        return;
    }
    if (!this.tool) return;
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
    if (this.loupePending) {
        this.sendLoupe(this.loupePending);
        this.loupePending = null;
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
    if (this.loupe) this.paintLoupe(g, w, h, scale);
};

/** The loupe as it sits on the screen: a ring of its lens's size where it is, its zoom beside it, a pin when pinned. */
DrawPage.prototype.paintLoupe = function (g, w, h, scale) {
    var x = this.loupe.x * w, y = this.loupe.y * h;
    var r = Math.max(10, this.lens * scale);
    var ratio = window.devicePixelRatio || 1;
    g.save();
    g.fillStyle = 'rgba(255, 255, 255, 0.10)';
    g.strokeStyle = 'rgba(255, 255, 255, 0.9)';
    g.lineWidth = 2 * ratio;
    if (this.pinned) g.setLineDash([6 * ratio, 4 * ratio]);
    g.beginPath();
    g.arc(x, y, r, 0, Math.PI * 2);
    g.fill();
    g.stroke();
    g.setLineDash([]);
    g.beginPath();
    g.arc(x, y, 2.5 * ratio, 0, Math.PI * 2);
    g.fillStyle = '#fff';
    g.fill();
    g.font = '600 ' + (12 * ratio) + 'px -apple-system, system-ui, sans-serif';
    g.textAlign = 'center';
    g.shadowColor = 'rgba(0, 0, 0, 0.8)';
    g.shadowBlur = 4 * ratio;
    var above = y - r - 4 * ratio > 14 * ratio;
    g.textBaseline = above ? 'bottom' : 'top';
    g.fillText(this.zoomText(), x, above ? y - r - 4 * ratio : y + r + 4 * ratio);
    g.restore();
};

// ---- The magnifier ----------------------------------------------------------------------------

/**
 * What the computer says of its magnifier, with every ready: whether it can, why not, where to start and how far to go.
 * The phone's own zoom and lens (remembered from last time) are kept to its range; a loupe showing when it no longer can
 * is let go here, as the computer shows nothing.
 */
DrawPage.prototype.onMagnifier = function (magnifier) {
    this.magnifier = magnifier;
    if (!magnifier) {
        if (this.magnifying) this.stopMagnifying();
        return;
    }
    var zoom = this.zoom !== null ? this.zoom : remembered(ZoomKey);
    var lens = this.lens !== null ? this.lens : remembered(LensKey);
    this.zoom = within(zoom !== null ? zoom : magnifier.zoom, magnifier.minZoom, magnifier.maxZoom);
    this.lens = within(lens !== null ? lens : magnifier.lens, magnifier.minLens, magnifier.maxLens);
    if (!magnifier.can) {
        this.loupe = null;
        this.loupePending = null;
        this.pinned = false;
    }
    this.showMagnify();
    this.paint();
};

/** Magnify picked: the pad moves the loupe from now on. A computer that can't magnify says why instead. */
DrawPage.prototype.pickMagnify = function () {
    if (!this.magnifier) return;
    if (!this.magnifying) {
        this.magnifying = true;
        // A shape half drawn goes, as picking another tool lets go of it.
        this.current = null;
        this.pending = null;
        this.finger = null;
        this.showMagnify();
        this.drawTools();
        this.paint();
    }
    if (this.magnifier.can) vibrate(8);
    else this.flashWhy();
};

/** Back to a tool: the loupe goes, pinned or not. */
DrawPage.prototype.stopMagnifying = function () {
    this.magnifying = false;
    this.pinned = false;
    this.fingers = {};
    this.lensFinger = null;
    this.pinch = null;
    this.hideLoupe();
    this.showMagnify();
};

/** data-magnify, which the controls and the notes follow: "on" (magnifying), "off" (picked, but it can't), or nothing. */
DrawPage.prototype.showMagnify = function () {
    var state = !this.magnifying ? '' : this.magnifier && this.magnifier.can ? 'on' : 'off';
    this.root.dataset.magnify = state;
    if (this.whyNote) this.whyNote.textContent = this.magnifier && this.magnifier.why ? this.magnifier.why : (this.strings.cantMagnify || '');
    if (this.zoomLabel && this.zoom !== null) this.zoomLabel.textContent = this.zoomText();
    if (this.pinButton) {
        this.pinButton.classList.toggle('on', this.pinned);
        this.pinButton.setAttribute('aria-pressed', this.pinned ? 'true' : 'false');
    }
};

DrawPage.prototype.zoomText = function () {
    return (Math.round(this.zoom * 10) / 10) + '×';
};

DrawPage.prototype.flashWhy = function () {
    vibrate([20, 40, 20]);
    if (!this.whyNote) return;
    this.whyNote.classList.remove('flash');
    void this.whyNote.offsetWidth;
    this.whyNote.classList.add('flash');
};

/** How far apart the two fingers on the pad are, in CSS pixels. */
DrawPage.prototype.spread = function () {
    var at = Object.keys(this.fingers).map(function (id) { return this.fingers[id]; }, this);
    if (at.length < 2) return 0;
    return Math.hypot(at[0].x - at[1].x, at[0].y - at[1].y);
};

/**
 * A finger on the pad while magnifying: the first moves the loupe there and lifting puts it away (unless pinned); a
 * second pinches to zoom, the loupe staying where it is.
 */
DrawPage.prototype.onLensPointer = function (e) {
    if (!this.magnifier || !this.magnifier.can) {
        if (e.type === 'pointerdown') this.flashWhy();
        return;
    }
    var spot = { x: e.clientX, y: e.clientY };
    if (e.type === 'pointerdown') {
        try { this.pad.setPointerCapture(e.pointerId); } catch (x) { }
        this.fingers[e.pointerId] = spot;
        var count = Object.keys(this.fingers).length;
        if (count === 1) {
            this.lensFinger = e.pointerId;
            this.moveLoupe(this.share(e));
            vibrate(6);
        } else if (count === 2) {
            this.pinch = { spread: this.spread(), zoom: this.zoom };
        }
        return;
    }
    if (!(e.pointerId in this.fingers)) return;
    if (e.type === 'pointermove') {
        this.fingers[e.pointerId] = spot;
        if (this.pinch) {
            var spread = this.spread();
            if (this.pinch.spread > 0 && spread > 0) this.setZoom(Math.round(this.pinch.zoom * spread / this.pinch.spread * 10) / 10);
        } else if (e.pointerId === this.lensFinger) {
            this.moveLoupe(this.share(e));
        }
        return;
    }
    // Lifted, or the system took the touch.
    delete this.fingers[e.pointerId];
    if (e.pointerId === this.lensFinger) this.lensFinger = null;
    var left = Object.keys(this.fingers).length;
    if (left < 2) this.pinch = null;
    if (left > 0) return;
    this.lensFinger = null;
    if (!this.pinned) this.hideLoupe();
};

/** The loupe to a spot: here at once, to the computer once a frame. */
DrawPage.prototype.moveLoupe = function (at) {
    this.loupe = at;
    this.loupePending = at;
    this.schedule();
    this.paint();
};

DrawPage.prototype.sendLoupe = function (at) {
    this.send({ t: 'magnify', x: at.x, y: at.y, zoom: this.zoom, lens: this.lens });
};

DrawPage.prototype.hideLoupe = function () {
    this.loupePending = null;
    if (!this.loupe) return;
    this.loupe = null;
    this.send({ t: 'hide' });
    this.paint();
};

/** The loupe's zoom, kept to the computer's range and remembered; a loupe showing changes with it. */
DrawPage.prototype.setZoom = function (zoom) {
    if (!this.magnifier) return;
    var next = within(zoom, this.magnifier.minZoom, this.magnifier.maxZoom);
    if (next === this.zoom) return;
    this.zoom = next;
    remember(ZoomKey, next);
    this.restyled();
};

/** The loupe's size (its radius, in the display's points), kept to the computer's range and remembered. */
DrawPage.prototype.setLens = function (lens) {
    if (!this.magnifier) return;
    var next = within(lens, this.magnifier.minLens, this.magnifier.maxLens);
    if (next === this.lens) return;
    this.lens = next;
    remember(LensKey, next);
    this.restyled();
};

DrawPage.prototype.restyled = function () {
    this.showMagnify();
    if (this.loupe) {
        this.loupePending = this.loupe;
        this.schedule();
    }
    this.paint();
};

/** A tap on a zoom or lens button: a step of the computer's, from the nearest step. */
DrawPage.prototype.step = function (what, by) {
    if (!this.magnifier) return;
    if (what === 'zoom') {
        var zs = this.magnifier.zoomStep || 0.5;
        this.setZoom(Math.round(this.zoom / zs) * zs + by * zs);
    } else {
        var ls = this.magnifier.lensStep || 10;
        this.setLens(Math.round(this.lens / ls) * ls + by * ls);
    }
    vibrate(6);
};

/** Pin: the loupe stays where it is when the finger lifts; unpinned with no finger down, it goes. */
DrawPage.prototype.togglePin = function () {
    this.pinned = !this.pinned;
    this.showMagnify();
    if (!this.pinned && Object.keys(this.fingers).length === 0) this.hideLoupe();
    this.paint();
    vibrate(8);
};

// ---- The air laser ----------------------------------------------------------------------------

/** How long a held button waits for the phone's first tilt reading before saying it isn't getting any, in ms. */
var AirSilence = 1500;

/**
 * Whether the phone can tilt to point, as data-air, which the button and the note under it follow: "https" when the page
 * isn't secure (the browser won't say how the phone is turned on a plain HTTP page), "ask" when iOS wants a tap to allow
 * motion first, "none" when the browser has no orientation at all, else "yes".
 */
DrawPage.prototype.showAirAvailability = function () {
    var air;
    if (!window.isSecureContext) air = 'https';
    else if (typeof window.DeviceOrientationEvent === 'undefined') air = 'none';
    else if (typeof DeviceOrientationEvent.requestPermission === 'function') air = 'ask';
    else air = 'yes';
    this.root.dataset.air = air;
};

/** A tap on the button while it can't point: iOS's question (only a tap may ask it), or the reason why not, flashed. */
DrawPage.prototype.airTap = function () {
    var self = this;
    var air = this.root.dataset.air;
    if (air === 'ask') {
        DeviceOrientationEvent.requestPermission()
            .then(function (answer) { self.root.dataset.air = answer === 'granted' ? 'yes' : 'refused'; })
            .catch(function () { self.root.dataset.air = 'refused'; });
        return;
    }
    if (air === 'yes') return;
    vibrate([20, 40, 20]);
    var note = this.root.querySelector('p.air-' + air);
    if (note) {
        note.classList.remove('flash');
        void note.offsetWidth;
        note.classList.add('flash');
    }
};

DrawPage.prototype.airDown = function (e) {
    // Only a button that points keeps the press to itself: otherwise the tap goes on to be a click (airTap).
    if (this.root.dataset.air !== 'yes' || !this.ready) return;
    e.preventDefault();
    var self = this;
    this.airHeld = true;
    this.airButton.classList.add('on');
    this.air = { start: null };
    // A browser that has orientation events but never sends one (a desktop, or motion turned off): said so, not silence.
    clearTimeout(this.airWatch);
    this.airWatch = setTimeout(function () {
        if (self.airHeld && self.air && !self.air.start) {
            self.airUp();
            self.root.dataset.air = 'none';
        }
    }, AirSilence);
    vibrate(8);
};

DrawPage.prototype.airUp = function () {
    clearTimeout(this.airWatch);
    if (!this.airHeld) return;
    this.airHeld = false;
    this.air = null;
    this.airPending = null;
    this.airButton.classList.remove('on');
    this.send({ t: 'hide' });
    // The computer has one pointer from the phone: a loupe the laser took the place of comes back.
    if (this.loupe) this.sendLoupe(this.loupe);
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
    this.on(this.airButton, 'click', function () { self.airTap(); });
    ['pointerup', 'pointercancel', 'pointerleave'].forEach(function (name) {
        self.on(self.airButton, name, function () { self.airUp(); });
    });
    this.root.querySelectorAll('.drawpad-step').forEach(function (button) {
        self.on(button, 'click', function () { self.step(button.dataset.step, parseInt(button.dataset.by, 10) || 0); });
    });
    if (this.pinButton) this.on(this.pinButton, 'click', function () { self.togglePin(); });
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

/**
 * Starts the page: the strings it shows come as plain arguments (the display's name, the not-allowed message, Magnify's
 * name, and what to say when the computer can't magnify and didn't say why).
 */
export function start(root, dotnet, mainDisplay, notAllowed, magnify, cantMagnify) {
    if (current) current.stop();
    current = new DrawPage(root, dotnet, { mainDisplay: mainDisplay, notAllowed: notAllowed, magnify: magnify, cantMagnify: cantMagnify });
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
