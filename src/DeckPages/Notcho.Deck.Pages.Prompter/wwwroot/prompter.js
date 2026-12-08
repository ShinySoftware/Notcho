// The Prompter page's Script mode: the notch's teleprompter script on the phone, in step with it. The computer sends the
// whole state on connecting and on every change, and where it is (a share of the script, 0 to 1, with how fast that share
// moves) up to ~15 times a second while it rolls; between those, this glides at that rate, so the text moves every frame.
// A finger on the script takes over: when it lets go (and the scroll has settled), the notch is sent there. This script
// owns the socket, draws the script's lines and the word being read, keeps the screen on while it rolls, and keeps the
// phone's own text size and mirroring. An ES module, which ScriptMode imports the first time the page shows.
import { DeckSocket, GoneCode } from '../Notcho.Deck.Web.Sdk/deck-socket.js';

var SizeKey = 'notcho.deck.prompter.size';
var MirrorKey = 'notcho.deck.prompter.mirror';
var MinSize = 18, MaxSize = 72, SizeStep = 4, DefaultSize = 34;
// How long a scroll must be still, after the finger lifts, before it counts as where to go (iOS keeps gliding).
var SettleMs = 180;

function Prompter(dotnet, scroller, text) {
    this.dotnet = dotnet;
    this.scroller = scroller;
    this.text = text;
    this.lines = [];
    this.script = null;
    this.word = null;
    this.p = 0;
    this.rate = 0;
    this.at = 0;
    this.running = false;
    this.listening = false;
    this.frame = 0;
    this.stopped = false;
    this.touching = false;
    this.userScrolling = false;
    this.startTop = 0;
    this.settle = 0;
    this.wakeLock = null;
    this.size = clamp(readNumber(SizeKey, DefaultSize), MinSize, MaxSize);
    this.mirrored = read(MirrorKey) === '1';
    this.socket = this.createSocket();

    var self = this;
    this.onVisible = function () {
        if (document.visibilityState !== 'visible') return;
        self.keepAwake();
        if (!self.socket.active) self.socket.connect();
    };
    this.onTouchStart = function () { self.grab(true); };
    this.onTouchEnd = function () { self.touching = false; self.settleLater(); };
    this.onPointerDown = function (e) { if (e.pointerType === 'mouse') self.grab(true); };
    this.onPointerUp = function (e) { if (e.pointerType === 'mouse') self.onTouchEnd(); };
    this.onWheel = function () { self.grab(false); self.settleLater(); };
    this.onScroll = function () { if (self.userScrolling && !self.touching) self.settleLater(); };
    document.addEventListener('visibilitychange', this.onVisible);
    scroller.addEventListener('touchstart', this.onTouchStart, { passive: true });
    scroller.addEventListener('touchend', this.onTouchEnd, { passive: true });
    scroller.addEventListener('touchcancel', this.onTouchEnd, { passive: true });
    scroller.addEventListener('pointerdown', this.onPointerDown);
    scroller.addEventListener('pointerup', this.onPointerUp);
    scroller.addEventListener('wheel', this.onWheel, { passive: true });
    scroller.addEventListener('scroll', this.onScroll, { passive: true });
    // Turned on its side, or the text size changed: the same share of the script, at the new layout.
    if (window.ResizeObserver) {
        this.resize = new ResizeObserver(function () { self.place(false); });
        this.resize.observe(scroller);
        this.resize.observe(text);
    }
    this.applyOptions();
}

Prompter.prototype.status = function (state) {
    this.dotnet.invokeMethodAsync('OnStatus', state).catch(function () { });
};

/** The teleprompter socket: tried again after a drop; closed for good when not paired, or when the page is hidden. */
Prompter.prototype.createSocket = function () {
    var self = this;
    return new DeckSocket('/api/p/teleprompter', {
        unpaired: function () { self.status('unpaired'); },
        connecting: function () { self.status('connecting'); },
        open: function () { self.socket.resetBackoff(); },
        frame: function (frame) {
            if (frame.t === 'state') self.onState(frame);
            else if (frame.t === 'pos') self.onPosition(frame);
        },
        closed: function (code) {
            self.setRunning(false, false);
            if (self.stopped) return false;
            self.status(code === 1008 ? 'unpaired' : code === GoneCode ? 'gone' : 'offline');
            // Closed for not being paired: no point trying again until it is.
            return code !== 1008;
        }
    }, 15000);
};

Prompter.prototype.onState = function (frame) {
    var script = frame.script || '';
    if (script !== this.script) {
        this.script = script;
        this.draw(script);
    }
    this.setRunning(!!frame.running, !!frame.listening);
    this.dotnet.invokeMethodAsync('OnState', this.running, this.listening, !!frame.canListen, frame.speed || 0, frame.fontSize || 0, script.trim().length > 0).catch(function () { });
    this.status('live');
    this.onPosition(frame);
};

Prompter.prototype.onPosition = function (frame) {
    this.p = clamp(frame.p || 0, 0, 1);
    this.rate = frame.rate || 0;
    this.at = performance.now();
    this.mark(frame.w === undefined || frame.w === null ? null : { line: frame.wLine || 0, start: frame.wStart || 0, length: frame.wLength || 0 });
    // The voice moves a line at a time: glide there, as the notch does. Rolling, the frame loop has it.
    if (!this.running) this.place(this.listening);
};

Prompter.prototype.setRunning = function (running, listening) {
    var was = this.running;
    this.running = running;
    this.listening = listening;
    this.keepAwake();
    if (running && !was) this.loop();
};

/** Each frame while it rolls: where the computer said, moved on at its rate for the time since. */
Prompter.prototype.loop = function () {
    var self = this;
    if (this.frame) return;
    var tick = function () {
        self.frame = 0;
        if (!self.running || self.stopped) return;
        self.place(false);
        self.frame = requestAnimationFrame(tick);
    };
    this.frame = requestAnimationFrame(tick);
};

/** The share of the script it's at now: the last place, plus the glide since while it rolls. */
Prompter.prototype.now = function () {
    if (!this.running || this.rate <= 0) return this.p;
    return clamp(this.p + this.rate * (performance.now() - this.at) / 1000, 0, 1);
};

/** Scrolls the phone's copy to where the notch is; never while a finger has it. */
Prompter.prototype.place = function (smooth) {
    if (this.userScrolling) return;
    var max = this.scroller.scrollHeight - this.scroller.clientHeight;
    if (max <= 0) return;
    var top = Math.round(this.now() * max);
    if (smooth && this.scroller.scrollTo) this.scroller.scrollTo({ top: top, behavior: 'smooth' });
    else this.scroller.scrollTop = top;
};

/** A finger (or a wheel) took the script: the notch's place stops moving it until it lets go. */
Prompter.prototype.grab = function (touch) {
    if (!this.userScrolling) this.startTop = this.scroller.scrollTop;
    this.userScrolling = true;
    if (touch) this.touching = true;
    clearTimeout(this.settle);
};

Prompter.prototype.settleLater = function () {
    var self = this;
    clearTimeout(this.settle);
    this.settle = setTimeout(function () { self.seek(); }, SettleMs);
};

/** Let go and still: the notch goes where the phone's copy is now. A tap that didn't move it sends nothing. */
Prompter.prototype.seek = function () {
    if (this.touching) return;
    this.userScrolling = false;
    var top = this.scroller.scrollTop;
    var max = this.scroller.scrollHeight - this.scroller.clientHeight;
    if (max <= 0 || Math.abs(top - this.startTop) < 2) {
        this.place(false);
        return;
    }
    var p = clamp(top / max, 0, 1);
    // Carried on from here until the computer confirms, so it doesn't snap back for a frame.
    this.p = p;
    this.at = performance.now();
    this.socket.send({ t: 'do', do: 'seek', p: Math.round(p * 100000) / 100000 });
};

/** The script's lines, split as the computer splits them, so the word's line and character land on the same text. */
Prompter.prototype.draw = function (script) {
    var lines = script.replace(/\r\n/g, '\n').replace(/\r/g, '\n').split('\n');
    this.text.textContent = '';
    this.lines = [];
    for (var i = 0; i < lines.length; i++) {
        var p = document.createElement('p');
        // An empty line keeps its height, as on the notch.
        p.textContent = lines[i].length > 0 ? lines[i] : ' ';
        p.setAttribute('data-text', lines[i]);
        this.text.appendChild(p);
        this.lines.push(p);
    }
    this.word = null;
};

/** The word being read marked, and the lines before it greyed. Only the lines that change are drawn again. */
Prompter.prototype.mark = function (word) {
    var was = this.word;
    if (same(was, word)) return;
    this.word = word;
    // A word appearing or going greys or un-greys everything before it: every line. Moving, only those between.
    var both = !!was && !!word;
    var from = both ? Math.min(was.line, word.line) : 0;
    var to = both ? Math.max(was.line, word.line) : this.lines.length - 1;
    for (var i = Math.max(0, from); i <= to && i < this.lines.length; i++) this.drawLine(i);
};

Prompter.prototype.drawLine = function (index) {
    var p = this.lines[index];
    var text = p.getAttribute('data-text') || '';
    var word = this.word;
    p.classList.toggle('read', !!word && index < word.line);
    if (!word || index !== word.line || word.start >= text.length) {
        p.textContent = text.length > 0 ? text : ' ';
        return;
    }
    var end = Math.min(text.length, word.start + word.length);
    var mark = document.createElement('mark');
    mark.textContent = text.slice(word.start, end);
    p.textContent = '';
    p.appendChild(document.createTextNode(text.slice(0, word.start)));
    p.appendChild(mark);
    p.appendChild(document.createTextNode(text.slice(end)));
};

Prompter.prototype.command = function (name) {
    this.socket.send({ t: 'do', do: name });
};

/** The phone's own text size, a step bigger or smaller, kept on the phone. The place stays the same share. */
Prompter.prototype.textSize = function (step) {
    this.size = clamp(this.size + step * SizeStep, MinSize, MaxSize);
    write(SizeKey, String(this.size));
    this.applyOptions();
};

Prompter.prototype.mirror = function () {
    this.mirrored = !this.mirrored;
    write(MirrorKey, this.mirrored ? '1' : '0');
    this.applyOptions();
};

Prompter.prototype.applyOptions = function () {
    this.text.style.fontSize = this.size + 'px';
    this.place(false);
    this.dotnet.invokeMethodAsync('OnOptions', this.size, this.mirrored).catch(function () { });
};

/** The screen kept on while it rolls or follows the voice; let go once it stops, so a paused phone can sleep. */
Prompter.prototype.keepAwake = function () {
    var self = this;
    var wanted = (this.running || this.listening) && !this.stopped;
    if (!wanted) {
        this.releaseAwake();
        return;
    }
    if (!navigator.wakeLock || this.wakeLock || document.visibilityState !== 'visible') return;
    this.wakeLock = 'asking';
    navigator.wakeLock.request('screen').then(function (lock) {
        self.wakeLock = lock;
        lock.addEventListener('release', function () { if (self.wakeLock === lock) self.wakeLock = null; });
        // Stopped while it was asked for.
        if (!self.running && !self.listening) self.releaseAwake();
    }).catch(function () { self.wakeLock = null; });
};

Prompter.prototype.releaseAwake = function () {
    var lock = this.wakeLock;
    if (!lock || lock === 'asking') return;
    this.wakeLock = null;
    try { lock.release(); } catch (e) { }
};

Prompter.prototype.stop = function () {
    this.stopped = true;
    clearTimeout(this.settle);
    if (this.frame) cancelAnimationFrame(this.frame);
    this.frame = 0;
    document.removeEventListener('visibilitychange', this.onVisible);
    var s = this.scroller;
    s.removeEventListener('touchstart', this.onTouchStart);
    s.removeEventListener('touchend', this.onTouchEnd);
    s.removeEventListener('touchcancel', this.onTouchEnd);
    s.removeEventListener('pointerdown', this.onPointerDown);
    s.removeEventListener('pointerup', this.onPointerUp);
    s.removeEventListener('wheel', this.onWheel);
    s.removeEventListener('scroll', this.onScroll);
    if (this.resize) this.resize.disconnect();
    this.releaseAwake();
    this.socket.close();
};

function same(a, b) {
    if (!a || !b) return a === b;
    return a.line === b.line && a.start === b.start && a.length === b.length;
}

function clamp(v, min, max) {
    return Math.min(max, Math.max(min, isFinite(v) ? v : min));
}

function read(key) {
    try { return localStorage.getItem(key); } catch (e) { return null; }
}

function readNumber(key, fallback) {
    var v = parseFloat(read(key));
    return isFinite(v) ? v : fallback;
}

function write(key, value) {
    try { localStorage.setItem(key, value); } catch (e) { }
}

var current = null;

export function start(dotnet, scroller, text) {
    if (current) current.stop();
    current = new Prompter(dotnet, scroller, text);
    current.socket.connect();
}

export function command(name) {
    if (current) current.command(name);
}

export function textSize(step) {
    if (current) current.textSize(step);
}

export function mirror() {
    if (current) current.mirror();
}

export function stop() {
    if (current) current.stop();
    current = null;
}
