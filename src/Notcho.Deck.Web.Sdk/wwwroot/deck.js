// The few things Blazor can't do on its own, for the app and every page. A classic script (not a module), loaded
// before Blazor, so the content security policy needs nothing inline. Pages' own scripts are modules they load
// themselves; the socket they share is deck-socket.js.

// The deck is served over plain HTTP on the local network, and browsers only give crypto.subtle to secure
// pages (HTTPS or localhost). .NET's WebAssembly runtime won't start without it, though all it uses it for
// is a SHA-256 of its own settings, as a cache key. So where it's missing, a SHA-256 digest stands in for
// it. Nothing in the deck uses cryptography otherwise; the token travels in a header.
(function () {
    if (!globalThis.crypto || globalThis.crypto.subtle)
        return;

    var K = [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
    ];

    function sha256(bytes) {
        var length = bytes.length;
        var padded = new Uint8Array(((length + 9 + 63) >> 6) << 6);
        padded.set(bytes);
        padded[length] = 0x80;
        var view = new DataView(padded.buffer);
        view.setUint32(padded.length - 8, Math.floor(length / 0x20000000));
        view.setUint32(padded.length - 4, (length << 3) >>> 0);

        var h = [0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19];
        var w = new Uint32Array(64);
        for (var offset = 0; offset < padded.length; offset += 64) {
            for (var i = 0; i < 16; i++)
                w[i] = view.getUint32(offset + i * 4);
            for (i = 16; i < 64; i++) {
                var s0 = ((w[i - 15] >>> 7) | (w[i - 15] << 25)) ^ ((w[i - 15] >>> 18) | (w[i - 15] << 14)) ^ (w[i - 15] >>> 3);
                var s1 = ((w[i - 2] >>> 17) | (w[i - 2] << 15)) ^ ((w[i - 2] >>> 19) | (w[i - 2] << 13)) ^ (w[i - 2] >>> 10);
                w[i] = (w[i - 16] + s0 + w[i - 7] + s1) >>> 0;
            }
            var a = h[0], b = h[1], c = h[2], d = h[3], e = h[4], f = h[5], g = h[6], k = h[7];
            for (i = 0; i < 64; i++) {
                var S1 = ((e >>> 6) | (e << 26)) ^ ((e >>> 11) | (e << 21)) ^ ((e >>> 25) | (e << 7));
                var t1 = (k + S1 + ((e & f) ^ (~e & g)) + K[i] + w[i]) >>> 0;
                var S0 = ((a >>> 2) | (a << 30)) ^ ((a >>> 13) | (a << 19)) ^ ((a >>> 22) | (a << 10));
                var t2 = (S0 + ((a & b) ^ (a & c) ^ (b & c))) >>> 0;
                k = g; g = f; f = e; e = (d + t1) >>> 0; d = c; c = b; b = a; a = (t1 + t2) >>> 0;
            }
            h[0] = (h[0] + a) >>> 0; h[1] = (h[1] + b) >>> 0; h[2] = (h[2] + c) >>> 0; h[3] = (h[3] + d) >>> 0;
            h[4] = (h[4] + e) >>> 0; h[5] = (h[5] + f) >>> 0; h[6] = (h[6] + g) >>> 0; h[7] = (h[7] + k) >>> 0;
        }

        var out = new Uint8Array(32);
        var outView = new DataView(out.buffer);
        for (i = 0; i < 8; i++)
            outView.setUint32(i * 4, h[i]);
        return out.buffer;
    }

    function toBytes(data) {
        if (data instanceof ArrayBuffer)
            return new Uint8Array(data);
        return new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
    }

    var subtle = {
        digest: function (algorithm, data) {
            var name = typeof algorithm === 'string' ? algorithm : algorithm && algorithm.name;
            if (String(name).toUpperCase() !== 'SHA-256')
                return Promise.reject(new Error('Only SHA-256 is available on this page.'));
            return Promise.resolve(sha256(toBytes(data)));
        }
    };
    try {
        Object.defineProperty(globalThis.crypto, 'subtle', { value: subtle, configurable: true });
    } catch (e) { }
})();

window.notchoDeck = {
    /** Scrolls the bar's selected page tab into view, when there are more tabs than fit across the phone. */
    showSelectedTab: function () {
        var tab = document.querySelector('.bar-tabs button.on');
        if (tab)
            tab.scrollIntoView({ block: 'nearest', inline: 'center', behavior: 'smooth' });
    },

    /**
     * Calls back into .NET with the screen's shape now and whenever it changes (turned, folded, unfolded, a window
     * resized): wide (room for two pages side by side, or a rail beside one), and how a fold splits it, if it does:
     * "columns" (two screens side by side, or a foldable open like a book), "rows" (a foldable half shut like a laptop),
     * or "" (none, or a browser that can't tell: only Chromium has viewport segments, so Safari never says).
     */
    watchLayout: function (dotnet) {
        var wide = matchMedia('(min-width: 1024px) and (min-height: 600px)');
        var columns = matchMedia('(horizontal-viewport-segments: 2)');
        var rows = matchMedia('(vertical-viewport-segments: 2)');
        function report() {
            var fold = columns.matches ? 'columns' : rows.matches ? 'rows' : '';
            dotnet.invokeMethodAsync('OnLayout', wide.matches, fold);
        }
        [wide, columns, rows].forEach(function (query) {
            if (query.addEventListener) query.addEventListener('change', report);
        });
        report();
    },

    /** Calls back into .NET whenever the page becomes visible again: the phone woke, or the tab came back. */
    watchVisibility: function (dotnet) {
        document.addEventListener('visibilitychange', function () {
            if (!document.hidden)
                dotnet.invokeMethodAsync('OnVisible');
        });
    },

    /** A short tap of the vibration motor, where the browser has one (not iOS Safari). */
    vibrate: function (ms) {
        if (navigator.vibrate)
            navigator.vibrate(ms);
    },

    /** Keeps a drag that started on an element going to it even once the finger leaves it. */
    capture: function (element, pointerId) {
        try { element.setPointerCapture(pointerId); } catch (e) { }
    },

    width: function (element) {
        return element ? element.getBoundingClientRect().width : 0;
    },

    /** The browser's language, as a tag like "fr-CA". */
    language: function () {
        return navigator.language || 'en';
    },

    /** Marks the page as being in the language the deck chose, for screen readers and hyphenation. */
    setLanguage: function (tag) {
        document.documentElement.lang = tag;
    },

    /** A name for this device, from what the browser says it is. */
    deviceName: function () {
        var ua = navigator.userAgent || '';
        if (/iPad/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1)) return 'iPad';
        if (/iPhone/.test(ua)) return 'iPhone';
        if (/Android/.test(ua)) return /Mobile/.test(ua) ? 'Android phone' : 'Android tablet';
        if (/Windows/.test(ua)) return 'Windows browser';
        if (/Macintosh/.test(ua)) return 'Mac browser';
        if (/Linux/.test(ua)) return 'Linux browser';
        return 'Browser';
    },

    /** The pairing code from a scanned QR code (#pair=123456), taken off the address so a reload doesn't reuse it. */
    takePairCode: function () {
        var match = /[#&]pair=(\d{6})/.exec(location.hash || '');
        if (!match) return null;
        history.replaceState(null, '', location.pathname + location.search);
        return match[1];
    },

    getItem: function (key) {
        try { return localStorage.getItem(key); } catch (e) { return null; }
    },

    setItem: function (key, value) {
        try {
            if (value === null) localStorage.removeItem(key);
            else localStorage.setItem(key, value);
        } catch (e) { }
    }
};
