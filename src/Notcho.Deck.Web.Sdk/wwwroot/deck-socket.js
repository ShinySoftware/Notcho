// The one socket client every page shares (an ES module, imported by the pages' own modules). It builds the address,
// sends the device token as the first frame (a browser can't put it in a WebSocket's headers), and tries again after a
// drop, waiting longer each time. A page builds its frames on top of it and says what a close means for it.
//
// When the WebSocket won't open, it carries the same conversation over plain HTTP instead (the server's fallback for every
// socket module: POST /open with the token, an event stream down, POSTs of frames up), so the page never knows. iOS
// loads the page, its fetches and its event streams from a computer whose certificate was only accepted ("visit this
// website"), but refuses a WebSocket to it until the certificate is installed and trusted. The switch is made on an HTTPS
// page the first time a socket fails to open (on plain HTTP, after two), and kept for the rest of the visit (sessionStorage),
// so the next page goes straight to it.

const TokenKey = 'notcho.deck.token';

/** This visit's pages talk over HTTP: a WebSocket wouldn't open (sessionStorage, so a new visit tries the socket again). */
const FallbackKey = 'notcho.deck.fallback';

/**
 * A debug switch (localStorage, set by hand or by a test): '1' makes every page use the HTTP fallback from the start, as a
 * phone that can't open a WebSocket does.
 */
const ForceFallbackKey = 'notcho.deck.forceFallback';

/** Closed for good: the page's module is gone (hidden from phones, or its chip turned off), so trying again won't help (DeckSockets.GoneCode). */
export const GoneCode = 4404;

/** Not allowed this page: the phone hasn't been given its grant in Settings ▸ Paired Devices (DeckSockets.DeniedCode). Tried again, as it may be. */
export const DeniedCode = 4403;

/** The token isn't a paired phone's (DeckSockets.UnpairedCode, the socket's "policy violation"). */
const UnpairedCode = 1008;

/** Dropped without a word: the socket's "abnormal closure". */
const DroppedCode = 1006;

/** How long a socket may take to open before it's given up on and tried again, in milliseconds. */
const OpenTimeout = 8000;

/** The most frames one POST carries (DeckSockets.MaxBatch); more wait for the next. */
const MaxBatch = 64;

/** Failed socket opens on a plain HTTP page before the fallback is tried (an HTTPS page switches at the first). */
const HttpPageTries = 2;

function storage(kind) {
    try { return kind === 'local' ? window.localStorage : window.sessionStorage; } catch (e) { return null; }
}

function read(kind, key) {
    var store = storage(kind);
    try { return store ? store.getItem(key) : null; } catch (e) { return null; }
}

function write(kind, key, value) {
    var store = storage(kind);
    try { if (store) store.setItem(key, value); } catch (e) { }
}

/** Whether this page should start on the HTTP fallback: forced, or a WebSocket already failed this visit. */
function prefersHttp() {
    return read('local', ForceFallbackKey) === '1' || read('session', FallbackKey) === '1';
}

export class DeckSocket {
    /**
     * @param {string} path the module's socket route, /api/p/{module id} (like /api/p/remote)
     * @param {object} handlers what the page hears, each optional: unpaired() when there's no token, connecting() as
     *   a socket opens, open() once it has, frame(f) for each frame that parses, and closed(code), which returns
     *   whether to try again
     * @param {number} maxBackoffMs the longest wait between tries
     */
    constructor(path, handlers, maxBackoffMs) {
        this.path = path;
        this.handlers = handlers || {};
        this.maxBackoff = maxBackoffMs || 10000;
        this.socket = null;
        this.line = null;            // the HTTP fallback's line, while it's open or opening
        this.useHttp = prefersHttp();
        this.failedOpens = 0;
        this.stopped = false;
        this.backoff = 1000;
        this.retry = 0;
    }

    /** A socket (or the HTTP line) is open or on its way. */
    get active() {
        return this.socket !== null || this.line !== null;
    }

    get isOpen() {
        if (this.line !== null) return this.line.open && !this.line.ended;
        return this.socket !== null && this.socket.readyState === 1;
    }

    /** Whether it's talking over the HTTP fallback (for a page that wants to say so). */
    get overHttp() {
        return this.useHttp;
    }

    connect() {
        if (this.stopped || this.active) return;
        var token = read('local', TokenKey);
        if (!token) {
            this.call('unpaired');
            return;
        }
        if (this.useHttp) {
            this.openLine(token);
            return;
        }
        var url = (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + this.path;
        var socket;
        try {
            socket = new WebSocket(url);
        } catch (e) {
            this.failedToOpen();
            this.later();
            return;
        }
        var self = this;
        var opened = false;
        this.socket = socket;
        this.call('connecting');
        // A socket can sit opening for ever (a network that drops it without a word, a certificate the phone won't take
        // for a socket): given up on after a while and tried again, rather than Connecting until the page is left.
        clearTimeout(this.opening);
        this.opening = setTimeout(function () {
            if (self.socket === socket && socket.readyState === 0) {
                try { socket.close(); } catch (e) { }
            }
        }, OpenTimeout);
        socket.onopen = function () {
            opened = true;
            self.failedOpens = 0;
            clearTimeout(self.opening);
            self.call('open');
            socket.send(JSON.stringify({ t: 'auth', token: token }));
        };
        socket.onmessage = function (e) {
            var frame;
            try { frame = JSON.parse(e.data); } catch (x) { return; }
            self.call('frame', frame);
        };
        socket.onclose = function (e) {
            if (self.socket !== socket) return;
            self.socket = null;
            clearTimeout(self.opening);
            // Never opened: maybe the phone won't open a WebSocket here at all. Switched to HTTP, it's tried again at
            // once, still Connecting, as if nothing happened.
            if (!opened && self.failedToOpen()) {
                if (!self.stopped) self.connect();
                return;
            }
            var again = self.handlers.closed ? self.handlers.closed(e.code) : true;
            if (again && !self.stopped && e.code !== GoneCode) self.later();
        };
    }

    /** A socket that never opened: true when that's made it switch to the HTTP fallback (for the rest of the visit). */
    failedToOpen() {
        this.failedOpens++;
        if (this.useHttp) return false;
        if (location.protocol !== 'https:' && this.failedOpens < HttpPageTries) return false;
        this.useHttp = true;
        write('session', FallbackKey, '1');
        return true;
    }

    /** Sends a frame if the socket (or the HTTP line) is open; false when it isn't. */
    send(frame) {
        if (!this.isOpen) return false;
        if (this.line !== null) {
            this.line.queue.push(frame);
            this.schedulePost(this.line);
            return true;
        }
        this.socket.send(JSON.stringify(frame));
        return true;
    }

    /** The computer answered: the next drop starts waiting from a second again. */
    resetBackoff() {
        this.backoff = 1000;
    }

    later() {
        var self = this;
        clearTimeout(this.retry);
        this.retry = setTimeout(function () { self.connect(); }, this.backoff);
        this.backoff = Math.min(this.backoff * 2, this.maxBackoff);
    }

    /** Closes for good: the page is going away. */
    close() {
        this.stopped = true;
        clearTimeout(this.retry);
        clearTimeout(this.opening);
        if (this.socket) {
            try { this.socket.close(1000); } catch (e) { }
        }
        this.socket = null;
        if (this.line) {
            var line = this.line;
            this.line = null;
            this.hangUp(line);
        }
    }

    call(name, arg) {
        var handler = this.handlers[name];
        if (handler) handler(arg);
    }

    // ---- The HTTP fallback ------------------------------------------------------------------------

    url(what, line) {
        return this.path + what + (line && line.session ? '?s=' + encodeURIComponent(line.session) : '');
    }

    headers(line) {
        return { Authorization: 'Bearer ' + line.token };
    }

    /** POST /open with the token: a session, then its stream. Refused, it closes as the socket would have. */
    openLine(token) {
        var self = this;
        var line = { token: token, session: null, open: false, ended: false, queue: [], posting: false, flush: 0, resumes: 0, abort: new AbortController() };
        this.line = line;
        this.call('connecting');
        fetch(this.url('/open'), { method: 'POST', headers: this.headers(line), cache: 'no-store', signal: line.abort.signal })
            .then(function (r) {
                if (!r.ok) {
                    self.endLine(line, r.status === 401 ? UnpairedCode : r.status === 404 ? GoneCode : r.status === 403 ? DeniedCode : DroppedCode);
                    return null;
                }
                return r.json();
            })
            .then(function (answer) {
                if (!answer || line.ended) return;
                line.session = answer.session;
                self.stream(line);
            })
            .catch(function () { self.endLine(line, DroppedCode); });
    }

    /**
     * The module's frames, read off the event stream as they come (fetch rather than EventSource, which can't send the
     * token): one frame per event, and a close event with the socket's code when the computer ends it. A stream that
     * drops without one is opened again once for the same session, which the computer keeps a while for just that.
     */
    stream(line) {
        var self = this;
        fetch(this.url('/stream', line), { headers: this.headers(line), cache: 'no-store', signal: line.abort.signal })
            .then(function (r) {
                if (!r.ok || !r.body) {
                    self.endLine(line, r.status === 401 ? UnpairedCode : DroppedCode);
                    return null;
                }
                if (!line.open) {
                    line.open = true;
                    self.failedOpens = 0;
                    self.call('open');
                }
                return self.read(line, r.body.getReader());
            })
            .then(function (closedWith) {
                if (line.ended) return;
                if (closedWith !== null && closedWith !== undefined) {
                    self.endLine(line, closedWith);
                    return;
                }
                // Dropped, not closed: the same session again, once, before it counts as a drop.
                if (line.resumes++ < 1) self.stream(line);
                else self.endLine(line, DroppedCode);
            })
            .catch(function () {
                if (line.ended) return;
                if (line.resumes++ < 1) self.stream(line);
                else self.endLine(line, DroppedCode);
            });
    }

    /** Reads events until the stream ends: the close event's code, or null for a stream that just ended. */
    read(line, reader) {
        var self = this;
        var decoder = new TextDecoder();
        var buffer = '';
        var name = 'message';
        var data = [];
        function event() {
            if (data.length === 0) {
                name = 'message';
                return null;
            }
            var text = data.join('\n');
            var kind = name;
            name = 'message';
            data = [];
            if (kind === 'close') return parseInt(text, 10) || DroppedCode;
            var frame;
            try { frame = JSON.parse(text); } catch (x) { return null; }
            line.resumes = 0;
            self.call('frame', frame);
            return null;
        }
        function pump() {
            return reader.read().then(function (chunk) {
                if (chunk.done || line.ended) return null;
                buffer += decoder.decode(chunk.value, { stream: true });
                var end;
                while ((end = buffer.indexOf('\n')) >= 0) {
                    var text = buffer.slice(0, end).replace(/\r$/, '');
                    buffer = buffer.slice(end + 1);
                    if (text === '') {
                        var closed = event();
                        if (closed !== null) return closed;
                    } else if (text.charAt(0) === ':') {
                        // A keep-alive.
                    } else if (text.indexOf('event:') === 0) {
                        name = text.slice(6).trim();
                    } else if (text.indexOf('data:') === 0) {
                        data.push(text.slice(5).replace(/^ /, ''));
                    }
                }
                return pump();
            });
        }
        return pump();
    }

    /** Frames go up once an animation frame (or at once, behind a hidden page), as many as piled up, in one POST. */
    schedulePost(line) {
        var self = this;
        if (line.flush || line.posting) return;
        var go = function () {
            line.flush = 0;
            self.post(line);
        };
        line.flush = document.hidden || typeof requestAnimationFrame !== 'function' ? setTimeout(go, 0) : requestAnimationFrame(go);
    }

    /** One POST at a time, in order; what piles up meanwhile goes in the next. */
    post(line) {
        var self = this;
        if (line.posting || line.ended || line.queue.length === 0) return;
        var batch = line.queue.splice(0, MaxBatch);
        line.posting = true;
        var headers = this.headers(line);
        headers['Content-Type'] = 'application/json';
        fetch(this.url('/send', line), { method: 'POST', headers: headers, body: JSON.stringify(batch), cache: 'no-store', signal: line.abort.signal })
            .then(function (r) {
                line.posting = false;
                // Over the limit: the computer ends the stream with its code. Gone: the session ended under it.
                if (r.status === 410) self.endLine(line, DroppedCode);
                else if (r.ok || r.status === 413) self.schedulePost(line);
                else self.endLine(line, r.status === 401 ? UnpairedCode : DroppedCode);
            })
            .catch(function () {
                line.posting = false;
                self.endLine(line, DroppedCode);
            });
    }

    /** The line's over: closed as the socket would have been, and tried again unless the page says not to. */
    endLine(line, code) {
        if (line.ended) return;
        line.ended = true;
        try { line.abort.abort(); } catch (e) { }
        if (this.line !== line) return;
        this.line = null;
        // The session's never had a stream from here if it never opened; one that did is told to let go.
        if (line.session && code === DroppedCode) this.hangUp(line);
        var again = this.handlers.closed ? this.handlers.closed(code) : true;
        if (again && !this.stopped && code !== GoneCode) this.later();
    }

    /** Ends the session on the computer now, rather than when it's gone unstreamed a while. */
    hangUp(line) {
        line.ended = true;
        try { line.abort.abort(); } catch (e) { }
        if (!line.session) return;
        try {
            fetch(this.url('/stream', line), { method: 'DELETE', headers: this.headers(line), cache: 'no-store', keepalive: true }).catch(function () { });
        } catch (e) { }
    }
}
