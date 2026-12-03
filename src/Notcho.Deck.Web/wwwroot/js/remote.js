// The Remote page: a touchpad, slide buttons and a keyboard for the computer the deck is on. This script owns
// the input socket and every touch, so a finger's movement never goes through Blazor: a move through interop
// would be an allocation and a render-loop hop per frame. Blazor draws the page and hears the status.
//
// The gesture rules are DeviceCloud's TouchpadGestures: nothing moves until a finger has gone past the slop
// (a tap that jiggled is still a tap), a hold is found by the clock (a still finger raises no events), and a
// second finger ends whatever the first was doing.
(function () {
    var Slop = 8;
    var TapMs = 250;
    var DragAfterTapMs = 350;
    var HoldMs = 500;
    var DragAfterTapReach = 60;
    var ScrollScale = 2.5;
    var TokenKey = 'notcho.deck.token';
    var ClearTypingAfterMs = 1500;

    var charCodes = {
        ' ': 'Space', '-': 'Minus', '=': 'Equal', '[': 'BracketLeft', ']': 'BracketRight', '\\': 'Backslash',
        ';': 'Semicolon', "'": 'Quote', ',': 'Comma', '.': 'Period', '/': 'Slash', '`': 'Backquote'
    };

    // ---------------------------------------------------------------------------------------------
    // Gestures
    // ---------------------------------------------------------------------------------------------

    function distance(a, b) {
        var dx = a.x - b.x, dy = a.y - b.y;
        return Math.sqrt(dx * dx + dy * dy);
    }

    /** Slow is precise and fast is far, the curve every touchpad has. */
    function accelerate(dx, dy, ms) {
        var speed = Math.sqrt(dx * dx + dy * dy) / Math.max(1, ms);
        var gain = 1.6 * (1 + Math.min(4, Math.max(0, (speed - 0.2) * 3)));
        return { dx: dx * gain, dy: dy * gain };
    }

    function Gestures() {
        this.fingers = 0;
        this.downAt = 0;
        this.start = null;
        this.last = null;
        this.lastAt = 0;
        this.moved = false;
        this.twoFinger = false;
        this.twoFingerAt = 0;
        this.twoStart = null;
        this.twoLast = null;
        this.twoMoved = false;
        this.lastTapAt = -1e9;
        this.lastTap = { x: 0, y: 0 };
        this.dragArmed = false;
        this.buttonDown = false;
    }

    Gestures.prototype.update = function (touches, now) {
        var events = [];
        if (touches.length >= 2) this.two(touches, now, events);
        else if (touches.length === 1) this.one(touches[0], now, events);
        else this.lifted(now, events);
        this.fingers = touches.length;
        return events;
    };

    Gestures.prototype.one = function (p, now, events) {
        if (this.twoFinger) return; // the finger left behind by a two-finger gesture does nothing until it lifts
        if (this.fingers === 0) {
            this.downAt = now;
            this.start = this.last = p;
            this.lastAt = now;
            this.moved = false;
            this.dragArmed = now - this.lastTapAt <= DragAfterTapMs && distance(p, this.lastTap) <= DragAfterTapReach;
            return;
        }
        if (!this.moved) {
            this.checkHold(now, events);
            if (distance(p, this.start) < Slop) return;
            this.moved = true;
            if (this.dragArmed && !this.buttonDown) {
                this.buttonDown = true;
                events.push({ t: 'btn', b: 0, down: true });
            }
            this.last = this.start; // the whole of it, so the start of the move isn't lost
        }
        var moved = accelerate(p.x - this.last.x, p.y - this.last.y, Math.max(8, now - this.lastAt));
        if (moved.dx !== 0 || moved.dy !== 0) events.push({ t: 'move', dx: moved.dx, dy: moved.dy });
        this.last = p;
        this.lastAt = now;
    };

    Gestures.prototype.tick = function (now) {
        var events = [];
        if (this.fingers === 1) this.checkHold(now, events);
        return events;
    };

    Gestures.prototype.checkHold = function (now, events) {
        if (this.twoFinger || this.moved || this.buttonDown || now - this.downAt < HoldMs) return;
        this.buttonDown = true;
        events.push({ t: 'btn', b: 0, down: true });
    };

    Gestures.prototype.two = function (touches, now, events) {
        var centre = { x: (touches[0].x + touches[1].x) / 2, y: (touches[0].y + touches[1].y) / 2 };
        if (!this.twoFinger) {
            if (this.buttonDown) {
                this.buttonDown = false;
                events.push({ t: 'btn', b: 0, down: false });
            }
            this.twoFinger = true;
            this.twoFingerAt = now;
            this.twoStart = this.twoLast = centre;
            this.twoMoved = false;
            return;
        }
        if (!this.twoMoved) {
            if (distance(centre, this.twoStart) < Slop) return;
            this.twoMoved = true;
            this.twoLast = this.twoStart;
        }
        // The page follows the fingers, as on a laptop's touchpad.
        var dx = -(centre.x - this.twoLast.x) * ScrollScale;
        var dy = -(centre.y - this.twoLast.y) * ScrollScale;
        if (dx !== 0 || dy !== 0) events.push({ t: 'wheel', dx: dx, dy: dy });
        this.twoLast = centre;
    };

    Gestures.prototype.lifted = function (now, events) {
        if (this.fingers === 0) return;
        if (this.twoFinger) {
            if (!this.twoMoved && now - this.twoFingerAt <= TapMs + 100) {
                events.push({ t: 'btn', b: 1, down: true });
                events.push({ t: 'btn', b: 1, down: false });
            }
            this.twoFinger = false;
            return;
        }
        if (this.buttonDown) {
            this.buttonDown = false;
            events.push({ t: 'btn', b: 0, down: false });
            return;
        }
        if (!this.moved && now - this.downAt <= TapMs) {
            events.push({ t: 'btn', b: 0, down: true });
            events.push({ t: 'btn', b: 0, down: false });
            this.lastTapAt = now;
            this.lastTap = this.start;
        }
    };

    // ---------------------------------------------------------------------------------------------
    // Text, not keystrokes
    // ---------------------------------------------------------------------------------------------

    /** What changed in the hidden box: characters taken back from the end, and what was typed after them. */
    function diff(before, after) {
        var common = 0;
        var limit = Math.min(before.length, after.length);
        while (common < limit && before.charCodeAt(common) === after.charCodeAt(common)) common++;
        // Never split a character made of two halves.
        if (common > 0) {
            var c = before.charCodeAt(common - 1);
            if (c >= 0xD800 && c <= 0xDBFF) common--;
        }
        return { backspaces: Array.from(before.slice(common)).length, inserted: after.slice(common) };
    }

    // ---------------------------------------------------------------------------------------------
    // The page
    // ---------------------------------------------------------------------------------------------

    var current = null;

    function Remote(root, dotnet) {
        this.root = root;
        this.dotnet = dotnet;
        this.socket = null;
        this.ready = false;
        this.stopped = false;
        this.backoff = 1000;
        this.retry = null;
        this.gestures = new Gestures();
        this.pointers = new Map();
        this.holdTimer = null;
        this.pendingMove = { dx: 0, dy: 0 };
        this.pendingWheel = { dx: 0, dy: 0 };
        this.frame = 0;
        this.mods = {};
        this.typed = '';
        this.clearTimer = null;
        this.os = 'mac';
        this.cleanups = [];
    }

    Remote.prototype.listen = function (target, name, handler, options) {
        var bound = handler.bind(this);
        target.addEventListener(name, bound, options);
        this.cleanups.push(function () { target.removeEventListener(name, bound, options); });
    };

    Remote.prototype.start = function () {
        var pad = this.root.querySelector('.pad');
        var self = this;
        ['pointerdown', 'pointermove', 'pointerup', 'pointercancel'].forEach(function (name) {
            self.listen(pad, name, self.onPointer);
        });
        var input = this.root.querySelector('.kbd-input');
        // One listener for every button, found by what it's marked with when it's pressed: Blazor redraws the
        // modifier buttons once it knows the computer's system, and handlers on the old ones would be lost.
        this.listen(this.root, 'click', function (e) {
            var target = e.target instanceof Element ? e.target : null;
            if (!target) return;
            var key = target.closest('[data-key]');
            var mod = target.closest('[data-mod]');
            if (key) self.pressButton(key);
            else if (mod) self.toggleMod(mod);
            else if (target.closest('[data-start]')) self.startShow();
            else if (target.closest('.kbd-toggle')) self.toggleKeyboard(input);
        });
        // Buttons keep the keyboard up: pressing one doesn't take the focus from the hidden box.
        this.listen(this.root, 'pointerdown', function (e) {
            var target = e.target instanceof Element ? e.target : null;
            if (target && target.closest('.strip button') && self.root.classList.contains('typing')) e.preventDefault();
        });
        if (input) {
            this.listen(input, 'input', function () { self.onInput(input); });
            this.listen(input, 'keydown', function (e) { self.onKeyDown(input, e); });
            this.listen(input, 'blur', function () { self.root.classList.remove('typing'); });
        }
        this.listen(document, 'visibilitychange', function () {
            if (document.hidden) self.releaseFingers();
            else if (!self.socket) self.connect();
        });
        this.connect();
    };

    Remote.prototype.stop = function () {
        this.stopped = true;
        clearTimeout(this.retry);
        clearTimeout(this.holdTimer);
        clearTimeout(this.clearTimer);
        this.releaseFingers();
        this.cleanups.forEach(function (c) { c(); });
        this.cleanups = [];
        if (this.socket) {
            try { this.socket.close(1000); } catch (e) { }
        }
        this.socket = null;
    };

    Remote.prototype.status = function (state, message) {
        this.root.dataset.state = state;
        try { this.dotnet.invokeMethodAsync('OnStatus', state, message || null, this.os); } catch (e) { }
    };

    Remote.prototype.connect = function () {
        if (this.stopped || this.socket) return;
        var token = null;
        try { token = localStorage.getItem(TokenKey); } catch (e) { }
        if (!token) {
            this.status('offline', 'This phone isn\'t paired.');
            return;
        }
        var self = this;
        var url = (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/api/input';
        var socket;
        try {
            socket = new WebSocket(url);
        } catch (e) {
            this.scheduleRetry();
            return;
        }
        this.socket = socket;
        this.status('connecting');
        socket.onopen = function () {
            socket.send(JSON.stringify({ t: 'auth', token: token }));
        };
        socket.onmessage = function (e) {
            var frame;
            try { frame = JSON.parse(e.data); } catch (x) { return; }
            if (frame.os) self.os = frame.os;
            if (frame.t === 'ready') {
                self.ready = true;
                self.backoff = 1000;
                self.status('ready');
            } else if (frame.t === 'denied') {
                self.ready = false;
                self.backoff = 1000;
                self.status('denied', frame.message);
            }
        };
        socket.onclose = function () {
            if (self.socket !== socket) return;
            self.socket = null;
            self.ready = false;
            if (self.stopped) return;
            self.status('offline', 'Can\'t reach Notcho. Is Remote on, and is this phone on the same Wi-Fi?');
            self.scheduleRetry();
        };
    };

    Remote.prototype.scheduleRetry = function () {
        var self = this;
        clearTimeout(this.retry);
        this.retry = setTimeout(function () { self.connect(); }, this.backoff);
        this.backoff = Math.min(this.backoff * 2, 10000);
    };

    Remote.prototype.send = function (frame) {
        if (!this.ready || !this.socket || this.socket.readyState !== 1) return false;
        this.socket.send(JSON.stringify(frame));
        return true;
    };

    // ---- The touchpad ---------------------------------------------------------------------------

    Remote.prototype.onPointer = function (e) {
        e.preventDefault();
        var pad = e.currentTarget;
        if (e.type === 'pointerdown') {
            try { pad.setPointerCapture(e.pointerId); } catch (x) { }
            this.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
            var self = this;
            clearTimeout(this.holdTimer);
            this.holdTimer = setTimeout(function () { self.apply(self.gestures.tick(performance.now())); }, HoldMs + 10);
        } else if (e.type === 'pointermove') {
            if (!this.pointers.has(e.pointerId)) return;
            this.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
        } else {
            this.pointers.delete(e.pointerId);
        }
        this.apply(this.gestures.update(Array.from(this.pointers.values()), performance.now()));
    };

    /** Moves and scrolls are gathered and sent once a frame; a button goes at once, after what's gathered. */
    Remote.prototype.apply = function (events) {
        for (var i = 0; i < events.length; i++) {
            var ev = events[i];
            if (ev.t === 'move') {
                this.pendingMove.dx += ev.dx;
                this.pendingMove.dy += ev.dy;
                this.schedule();
            } else if (ev.t === 'wheel') {
                this.pendingWheel.dx += ev.dx;
                this.pendingWheel.dy += ev.dy;
                this.schedule();
            } else {
                this.flush();
                this.send(ev);
                if (ev.down) vibrate(8);
            }
        }
    };

    Remote.prototype.schedule = function () {
        if (this.frame) return;
        var self = this;
        this.frame = requestAnimationFrame(function () {
            self.frame = 0;
            self.flush();
        });
    };

    Remote.prototype.flush = function () {
        var m = this.pendingMove, w = this.pendingWheel;
        if (m.dx !== 0 || m.dy !== 0) this.send({ t: 'move', dx: m.dx, dy: m.dy });
        if (w.dx !== 0 || w.dy !== 0) this.send({ t: 'wheel', dx: w.dx, dy: w.dy });
        this.pendingMove = { dx: 0, dy: 0 };
        this.pendingWheel = { dx: 0, dy: 0 };
    };

    /** The page hid or closed: whatever the fingers were holding is let go (the computer does too, on a drop). */
    Remote.prototype.releaseFingers = function () {
        this.pointers.clear();
        this.apply(this.gestures.update([], performance.now()));
    };

    // ---- Keys -----------------------------------------------------------------------------------

    Remote.prototype.heldMods = function () {
        var self = this;
        return ['shift', 'ctrl', 'alt', 'meta'].filter(function (m) { return self.mods[m]; });
    };

    Remote.prototype.clearMods = function () {
        this.mods = {};
        this.root.querySelectorAll('[data-mod]').forEach(function (b) { b.classList.remove('on'); });
    };

    Remote.prototype.toggleMod = function (button) {
        var mod = button.dataset.mod;
        this.mods[mod] = !this.mods[mod];
        button.classList.toggle('on', !!this.mods[mod]);
    };

    Remote.prototype.key = function (code, mods) {
        if (this.send({ t: 'key', code: code, mods: mods })) vibrate(10);
    };

    Remote.prototype.pressButton = function (button) {
        var fixed = button.dataset.mods ? button.dataset.mods.split(',') : [];
        var mods = fixed.concat(this.heldMods().filter(function (m) { return fixed.indexOf(m) < 0; }));
        this.key(button.dataset.key, mods);
        this.clearMods();
    };

    /** PowerPoint's own start on a Mac; F5, which PowerPoint, LibreOffice and most others share, elsewhere. */
    Remote.prototype.startShow = function () {
        if (this.os === 'mac') this.key('Enter', ['shift', 'meta']);
        else this.key('F5', []);
    };

    Remote.prototype.toggleKeyboard = function (input) {
        if (!input) return;
        if (this.root.classList.contains('typing')) {
            input.blur();
            this.root.classList.remove('typing');
            return;
        }
        this.root.classList.add('typing');
        input.value = '';
        this.typed = '';
        input.focus();
    };

    function codeFor(ch) {
        if (/^[a-z]$/i.test(ch)) return 'Key' + ch.toUpperCase();
        if (/^[0-9]$/.test(ch)) return 'Digit' + ch;
        return charCodes[ch] || null;
    }

    Remote.prototype.onInput = function (input) {
        var change = diff(this.typed, input.value);
        this.typed = input.value;
        for (var i = 0; i < change.backspaces; i++) this.key('Backspace', []);
        if (change.inserted.length > 0) {
            var mods = this.heldMods();
            var code = change.inserted.length === 1 ? codeFor(change.inserted) : null;
            // With a modifier held, a letter is a shortcut (⌘C), not text.
            if (mods.length > 0 && code) {
                this.key(code, mods);
                this.clearMods();
            } else {
                this.send({ t: 'text', s: change.inserted });
            }
        }
        // Kept short, so the next diff is too; the caret is always at the end anyway.
        var self = this;
        clearTimeout(this.clearTimer);
        this.clearTimer = setTimeout(function () {
            input.value = '';
            self.typed = '';
        }, ClearTypingAfterMs);
    };

    Remote.prototype.onKeyDown = function (input, e) {
        // What the box can't show: Return, a Backspace with nothing left in it, and a hardware keyboard's keys.
        var special = { Enter: 'Enter', Tab: 'Tab', Escape: 'Escape', ArrowLeft: 'ArrowLeft', ArrowRight: 'ArrowRight', ArrowUp: 'ArrowUp', ArrowDown: 'ArrowDown' };
        if (special[e.key]) {
            e.preventDefault();
            this.key(special[e.key], this.heldMods());
            this.clearMods();
        } else if (e.key === 'Backspace' && input.value === '') {
            e.preventDefault();
            this.key('Backspace', this.heldMods());
            this.clearMods();
        }
    };

    function vibrate(ms) {
        if (navigator.vibrate) {
            try { navigator.vibrate(ms); } catch (e) { }
        }
    }

    window.notchoRemote = {
        start: function (root, dotnet) {
            if (current) current.stop();
            current = new Remote(root, dotnet);
            current.start();
        },
        stop: function () {
            if (current) current.stop();
            current = null;
        }
    };
})();
