// The few things the viewer can't do in Blazor alone. A classic script, loaded before Blazor, so the content security
// policy needs nothing inline.

// A share without a certificate (where the computer has none to give it) is plain HTTP on the local network, and
// browsers only give crypto.subtle to secure pages. .NET's WebAssembly runtime won't start without it, though all it
// uses it for is a SHA-256 of its own settings, as a cache key. So where it's missing, a SHA-256 digest stands in for
// it, as the Deck's phone app does (deck.js). Nothing in the viewer uses cryptography otherwise.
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

window.notchoViewer = (function () {
    // Set by the folder page when it opens the viewer: the list's own address, so Back to the list can be the
    // browser's Back (the list as it was left) rather than a new copy of it in the history.
    var FROM_LIST = "notcho-share-viewer-from";
    var watched = null;

    function onKey(e) {
        if (!watched || e.altKey || e.ctrlKey || e.metaKey) return;
        var target = e.target;
        // A slider (the seek bar, the volume) or a box keeps its own arrow keys.
        if (target && (target.tagName === "INPUT" || target.tagName === "TEXTAREA" || target.isContentEditable)) return;
        var key = e.key === "ArrowLeft" ? "Previous" : e.key === "ArrowRight" ? "Next" : e.key === "Escape" ? "Escape" : null;
        if (!key) return;
        e.preventDefault();
        watched.dotnet.invokeMethodAsync("OnKey", key).catch(function () { });
    }

    // The address's file changed under the viewer: typed, a link followed, or the browser's Back or Forward.
    function onHash() {
        if (watched) watched.dotnet.invokeMethodAsync("OnAddressChanged").catch(function () { });
    }

    function onTouchStart(e) {
        if (!watched || e.touches.length !== 1) { watched && (watched.start = null); return; }
        // The player's own controls take their touches (the seek bar is dragged sideways too).
        var on = e.target && e.target.closest ? e.target.closest(".shiny-media-bar, button, a, input") : null;
        watched.start = on ? null : { x: e.touches[0].clientX, y: e.touches[0].clientY };
    }

    function onTouchEnd(e) {
        if (!watched || !watched.start || e.changedTouches.length < 1) return;
        var dx = e.changedTouches[0].clientX - watched.start.x;
        var dy = e.changedTouches[0].clientY - watched.start.y;
        watched.start = null;
        // A swipe: far enough, and mostly sideways. Right to left is the next one, as a page turns.
        if (Math.abs(dx) < 60 || Math.abs(dx) < Math.abs(dy) * 1.5) return;
        watched.dotnet.invokeMethodAsync("OnKey", dx < 0 ? "Next" : "Previous").catch(function () { });
    }

    return {
        /** The page's words in the visitor's language, put in the page by the server. */
        strings: function () {
            var node = document.getElementById("strings");
            return node ? node.textContent : "{}";
        },

        /** Arrow keys and Esc anywhere on the page, and swipes over the stage, go to the viewer. */
        watch: function (dotnet, stage) {
            try {
                this.unwatch();
                watched = { dotnet: dotnet, stage: stage, start: null };
                document.addEventListener("keydown", onKey);
                window.addEventListener("hashchange", onHash);
                stage.addEventListener("touchstart", onTouchStart, { passive: true });
                stage.addEventListener("touchend", onTouchEnd, { passive: true });
            } catch (e) { }
        },

        unwatch: function () {
            try {
                if (!watched) return;
                document.removeEventListener("keydown", onKey);
                window.removeEventListener("hashchange", onHash);
                watched.stage.removeEventListener("touchstart", onTouchStart);
                watched.stage.removeEventListener("touchend", onTouchEnd);
                watched = null;
            } catch (e) { }
        },

        /** The address's fragment: the file shown. */
        hash: function () {
            return location.hash;
        },

        /**
         * The address names another file, in place of this one in the history (so Back still goes to the list). Not
         * Blazor's navigation: a change of fragment alone doesn't reach its LocationChanged.
         */
        show: function (fragment) {
            try { history.replaceState(history.state, "", fragment); } catch (e) { location.replace(fragment); }
        },

        title: function (text) {
            try { document.title = text; } catch (e) { }
        },

        /** Back to the list: the browser's Back when the list opened the viewer, else the list's address. */
        back: function (listUrl) {
            try {
                var wanted = new URL(listUrl, location.href).href;
                var from = sessionStorage.getItem(FROM_LIST);
                sessionStorage.removeItem(FROM_LIST);
                if (from === wanted && history.length > 1) {
                    history.back();
                    return;
                }
                location.replace(wanted);
            } catch (e) {
                location.href = listUrl;
            }
        },

        /** Signed out (the code changed, or the session ran out): the same address again, which asks for the code. */
        reload: function () {
            try { location.reload(); } catch (e) { }
        }
    };
})();
