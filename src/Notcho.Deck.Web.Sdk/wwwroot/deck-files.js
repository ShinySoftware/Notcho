// A module's files (IDeckFiles) for the pages, an ES module like deck-socket.js: fetched with the device token (an <img>
// can't send it), kept as object URLs in memory for the session, and handed to the page by name. Nothing is kept on the
// phone past the page; the computer's own answer carries "private, max-age" for the browser's cache besides.

const TokenKey = 'notcho.deck.token';

export class DeckFiles {
    /**
     * @param {string} moduleId the module whose files these are (like presenter)
     * @param {number} keep how many pictures to hold before the oldest are let go
     * @param {number} parallel how many fetches run at once (the computer renders one picture at a time anyway)
     */
    constructor(moduleId, keep, parallel) {
        this.base = '/api/p/' + moduleId + '/f/';
        this.keep = keep || 200;
        this.parallel = parallel || 2;
        this.urls = new Map();
        this.pending = new Map();
        this.queue = [];
        this.running = 0;
    }

    /** The file's object URL, fetched the first time; null when the computer has none (404) or can't be reached. */
    get(name) {
        if (this.urls.has(name)) {
            // Used again: to the back of the line for letting go.
            var url = this.urls.get(name);
            this.urls.delete(name);
            this.urls.set(name, url);
            return Promise.resolve(url);
        }
        if (this.pending.has(name)) return this.pending.get(name);
        var self = this;
        var promise = new Promise(function (resolve) { self.queue.push({ name: name, resolve: resolve }); self.next(); });
        this.pending.set(name, promise);
        return promise;
    }

    next() {
        if (this.running >= this.parallel || this.queue.length === 0) return;
        var job = this.queue.shift();
        var self = this;
        this.running++;
        this.fetch(job.name).then(function (url) {
            self.running--;
            self.pending.delete(job.name);
            // Not kept when there was none: asked again later, it may be there (a deck just opened).
            if (url) self.remember(job.name, url);
            job.resolve(url);
            self.next();
        });
        this.next();
    }

    fetch(name) {
        var token = null;
        try { token = localStorage.getItem(TokenKey); } catch (e) { }
        if (!token) return Promise.resolve(null);
        return fetch(this.base + encodeURIComponent(name), { headers: { 'Authorization': 'Bearer ' + token } })
            .then(function (response) { return response.ok ? response.blob() : null; })
            .then(function (blob) { return blob ? URL.createObjectURL(blob) : null; })
            .catch(function () { return null; });
    }

    remember(name, url) {
        this.urls.set(name, url);
        while (this.urls.size > this.keep) {
            var oldest = this.urls.keys().next().value;
            URL.revokeObjectURL(this.urls.get(oldest));
            this.urls.delete(oldest);
        }
    }

    /** Lets every picture go (the page is going, or the notes were turned off on the computer). */
    clear() {
        this.urls.forEach(function (url) { URL.revokeObjectURL(url); });
        this.urls.clear();
        this.queue = [];
    }
}
