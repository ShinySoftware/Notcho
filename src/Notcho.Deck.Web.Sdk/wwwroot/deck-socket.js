// The one socket client every page shares (an ES module, imported by the pages' own modules). It builds the address,
// sends the device token as the first frame (a browser can't put it in a WebSocket's headers), and tries again after a
// drop, waiting longer each time. A page builds its frames on top of it and says what a close means for it.

const TokenKey = 'notcho.deck.token';

/** Closed for good: the page's module is gone (hidden from phones, or its chip turned off), so trying again won't help (DeckSockets.GoneCode). */
export const GoneCode = 4404;

/** Not allowed this page: the phone hasn't been given its grant in Settings ▸ Paired Devices (DeckSockets.DeniedCode). Tried again, as it may be. */
export const DeniedCode = 4403;

/** How long a socket may take to open before it's given up on and tried again, in milliseconds. */
const OpenTimeout = 8000;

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
        this.stopped = false;
        this.backoff = 1000;
        this.retry = 0;
    }

    /** A socket is open or on its way. */
    get active() {
        return this.socket !== null;
    }

    get isOpen() {
        return this.socket !== null && this.socket.readyState === 1;
    }

    connect() {
        if (this.stopped || this.socket) return;
        var token = null;
        try { token = localStorage.getItem(TokenKey); } catch (e) { }
        if (!token) {
            this.call('unpaired');
            return;
        }
        var url = (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + this.path;
        var socket;
        try {
            socket = new WebSocket(url);
        } catch (e) {
            this.later();
            return;
        }
        var self = this;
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
            var again = self.handlers.closed ? self.handlers.closed(e.code) : true;
            if (again && !self.stopped && e.code !== GoneCode) self.later();
        };
    }

    /** Sends a frame if the socket is open; false when it isn't. */
    send(frame) {
        if (!this.isOpen) return false;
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
    }

    call(name, arg) {
        var handler = this.handlers[name];
        if (handler) handler(arg);
    }
}
