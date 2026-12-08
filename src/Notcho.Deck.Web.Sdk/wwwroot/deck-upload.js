// A small tus 1.0 client for a module's uploads (IDeckUploads at /api/p/{id}/u), an ES module like deck-socket.js: create
// with the file's size and name, PATCH it in 4 MB pieces with the device token, and when a piece fails (the phone locked,
// Wi-Fi dropped), ask the computer with HEAD how much it has and carry on from there, so 200 MB never starts again. The
// upload's address is kept for the session under the file's name, size and date, so choosing the same file after a reload
// resumes too.

const TokenKey = 'notcho.deck.token';
const Chunk = 4 * 1024 * 1024;
const Version = '1.0.0';
// Tries for one piece before giving up until the page is shown again; the waits double up to the last.
const Waits = [1000, 2000, 4000, 8000, 15000, 30000];

export class DeckUpload {
    /**
     * @param {string} moduleId the module that takes it (like presenter)
     * @param {File} file the file the phone picked
     * @param {object} handlers each optional: progress(sent, total), done(id) once every byte is in (id: the upload's,
     *   for the module's news of it), failed(reason) with unpaired, refused (403: the computer doesn't take them),
     *   tooBig (413), gone (the computer forgot it) or offline (it couldn't be reached for a while)
     */
    constructor(moduleId, file, handlers) {
        this.endpoint = '/api/p/' + moduleId + '/u';
        this.file = file;
        this.handlers = handlers || {};
        this.key = 'notcho.deck.upload.' + moduleId + '.' + file.name + '.' + file.size + '.' + (file.lastModified || 0);
        this.url = read(this.key);
        this.offset = 0;
        this.tries = 0;
        this.stopped = false;
        this.running = false;
        this.timer = 0;
        var self = this;
        // Back from the lock screen: try at once rather than waiting out the backoff.
        this.onVisible = function () {
            if (document.visibilityState === 'visible' && !self.running && !self.stopped) {
                clearTimeout(self.timer);
                self.tries = 0;
                self.run();
            }
        };
        document.addEventListener('visibilitychange', this.onVisible);
    }

    start() {
        this.run();
    }

    /** Stops, and tells the computer to throw away what it has. */
    cancel() {
        var url = this.url;
        this.finish();
        if (url) this.request('DELETE', url, {}).catch(function () { });
    }

    run() {
        if (this.stopped || this.running) return;
        this.running = true;
        var self = this;
        var step = this.url ? this.resume() : this.create();
        step.then(function (ok) { return ok ? self.send() : false; })
            .catch(function () { self.retry(); })
            .then(function () { self.running = false; });
    }

    /** A new upload on the computer; false when it's refused (and failed has been told). */
    create() {
        var self = this;
        var meta = 'filename ' + b64(this.file.name) + ',filetype ' + b64(this.file.type || 'application/octet-stream');
        return this.request('POST', this.endpoint, { 'Upload-Length': String(this.file.size), 'Upload-Metadata': meta }).then(function (r) {
            if (!self.refused(r)) return false;
            var location = r.headers.get('Location');
            if (r.status !== 201 || !location) throw new Error('create');
            self.url = new URL(location, window.location.href).pathname;
            self.offset = 0;
            write(self.key, self.url);
            return true;
        });
    }

    /** How much of an upload begun before the computer has; a new one when it's forgotten it. */
    resume() {
        var self = this;
        return this.request('HEAD', this.url, {}).then(function (r) {
            if (r.status === 404 || r.status === 410 || r.status === 403) {
                // Expired, revoked or another phone's: start over.
                remove(self.key);
                self.url = null;
                return self.create();
            }
            if (!self.refused(r)) return false;
            var offset = parseInt(r.headers.get('Upload-Offset'), 10);
            if (!r.ok || !isFinite(offset)) throw new Error('head');
            self.offset = offset;
            return true;
        });
    }

    /** The rest, a piece at a time. */
    send() {
        var self = this;
        self.progress();
        if (this.offset >= this.file.size) return Promise.resolve(this.done());
        var piece = this.file.slice(this.offset, Math.min(this.file.size, this.offset + Chunk));
        return this.request('PATCH', this.url, { 'Upload-Offset': String(this.offset), 'Content-Type': 'application/offset+octet-stream' }, piece).then(function (r) {
            if (r.status === 404 || r.status === 410) {
                remove(self.key);
                self.url = null;
                throw new Error('gone');
            }
            if (!self.refused(r)) return false;
            var offset = parseInt(r.headers.get('Upload-Offset'), 10);
            if (r.status !== 204 || !isFinite(offset)) throw new Error('patch');
            self.offset = offset;
            self.tries = 0;
            return self.stopped ? false : self.send();
        });
    }

    /** False, and failed told, for an answer that trying again won't change. */
    refused(r) {
        var reason = r.status === 401 ? 'unpaired' : r.status === 403 && !this.url ? 'refused' : r.status === 413 ? 'tooBig' : null;
        if (!reason) return true;
        this.fail(reason);
        return false;
    }

    retry() {
        if (this.stopped) return;
        if (this.tries >= Waits.length) {
            // Given up for now; the page being shown again (onVisible) tries once more.
            this.call('failed', 'offline');
            return;
        }
        var self = this;
        this.timer = setTimeout(function () { self.run(); }, Waits[this.tries++]);
    }

    done() {
        var id = this.url ? this.url.split('/').pop() : '';
        this.finish();
        this.call('done', id);
        return true;
    }

    fail(reason) {
        this.finish();
        this.call('failed', reason);
    }

    finish() {
        this.stopped = true;
        clearTimeout(this.timer);
        remove(this.key);
        document.removeEventListener('visibilitychange', this.onVisible);
    }

    progress() {
        this.call('progress', this.offset, this.file.size);
    }

    request(method, url, headers, body) {
        var token = null;
        try { token = localStorage.getItem(TokenKey); } catch (e) { }
        headers['Tus-Resumable'] = Version;
        headers['Authorization'] = 'Bearer ' + (token || '');
        return fetch(url, { method: method, headers: headers, body: body, cache: 'no-store' });
    }

    call(name, a, b) {
        var handler = this.handlers[name];
        if (handler) {
            try { handler(a, b); } catch (e) { }
        }
    }
}

function b64(text) {
    var bytes = new TextEncoder().encode(text);
    var binary = '';
    for (var i = 0; i < bytes.length; i++) binary += String.fromCharCode(bytes[i]);
    return btoa(binary);
}

function read(key) {
    try { return sessionStorage.getItem(key); } catch (e) { return null; }
}

function write(key, value) {
    try { sessionStorage.setItem(key, value); } catch (e) { }
}

function remove(key) {
    try { sessionStorage.removeItem(key); } catch (e) { }
}
