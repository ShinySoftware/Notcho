// The Prompter page's Slides mode: the presenter module's socket, the slides' pictures and the deck uploads. Held by the
// page while it shows, whichever mode is on, so the page can turn to Slides mode when a show starts. Frames go to .NET as
// they came (PresenterLink parses them); pictures come back as object URLs; the screen is kept on while a show runs. An ES
// module, which the Prompter page imports the first time it shows with the presenter module on.
import { DeckSocket, GoneCode } from '../Notcho.Deck.Web.Sdk/deck-socket.js';
import { DeckFiles } from '../Notcho.Deck.Web.Sdk/deck-files.js';
import { DeckUpload } from '../Notcho.Deck.Web.Sdk/deck-upload.js';

const Module = 'presenter';

function Slides(dotnet) {
    this.dotnet = dotnet;
    this.stopped = false;
    this.showing = false;
    this.wakeLock = null;
    this.upload = null;
    this.files = new DeckFiles(Module, 120, 2);
    this.socket = this.createSocket();
    var self = this;
    this.onVisible = function () {
        if (document.visibilityState !== 'visible') return;
        self.keepAwake();
        if (!self.socket.active) self.socket.connect();
    };
    document.addEventListener('visibilitychange', this.onVisible);
}

Slides.prototype.call = function (name) {
    var args = Array.prototype.slice.call(arguments, 1);
    this.dotnet.invokeMethodAsync.apply(this.dotnet, [name].concat(args)).catch(function () { });
};

Slides.prototype.createSocket = function () {
    var self = this;
    return new DeckSocket('/api/p/' + Module, {
        unpaired: function () { self.call('OnStatus', 'unpaired'); },
        connecting: function () { self.call('OnStatus', 'connecting'); },
        open: function () { self.socket.resetBackoff(); },
        frame: function (frame) {
            if (frame.t === 'show') self.setShowing(true);
            else if (frame.t === 'idle') self.setShowing(false);
            // The notes switch turned off on the computer: its pictures go from the phone too.
            if ((frame.t === 'show' || frame.t === 'idle') && frame.notesOff) self.files.clear();
            self.call('OnStatus', 'live');
            self.call('OnFrame', JSON.stringify(frame));
        },
        closed: function (code) {
            self.setShowing(false);
            if (self.stopped) return false;
            self.call('OnStatus', code === 1008 ? 'unpaired' : code === GoneCode ? 'gone' : 'offline');
            return code !== 1008;
        }
    }, 15000);
};

Slides.prototype.setShowing = function (showing) {
    this.showing = showing;
    this.keepAwake();
};

/** The screen kept on while a show runs, so the notes don't go dark mid-talk. */
Slides.prototype.keepAwake = function () {
    var self = this;
    if (!this.showing || this.stopped) {
        this.releaseAwake();
        return;
    }
    if (!navigator.wakeLock || this.wakeLock || document.visibilityState !== 'visible') return;
    this.wakeLock = 'asking';
    navigator.wakeLock.request('screen').then(function (lock) {
        self.wakeLock = lock;
        lock.addEventListener('release', function () { if (self.wakeLock === lock) self.wakeLock = null; });
        if (!self.showing) self.releaseAwake();
    }).catch(function () { self.wakeLock = null; });
};

Slides.prototype.releaseAwake = function () {
    var lock = this.wakeLock;
    if (!lock || lock === 'asking') return;
    this.wakeLock = null;
    try { lock.release(); } catch (e) { }
};

/** An upload of the file the input holds, if it's within the computer's limit; progress, done and failure go to .NET. */
Slides.prototype.uploadFrom = function (input, maxBytes) {
    var file = input && input.files && input.files[0];
    if (!file) return false;
    var self = this;
    if (maxBytes > 0 && file.size > maxBytes) {
        input.value = '';
        self.call('OnUploadFailed', 'tooBig');
        return true;
    }
    if (this.upload) this.upload.cancel();
    var upload = new DeckUpload(Module, file, {
        progress: function (sent, total) { self.call('OnUploadProgress', sent, total); },
        done: function (id) { if (self.upload === upload) self.upload = null; self.call('OnUploadSent', id); },
        failed: function (reason) { if (self.upload === upload) self.upload = null; self.call('OnUploadFailed', reason); }
    });
    this.upload = upload;
    // The same file chosen again still fires change.
    input.value = '';
    upload.start();
    return true;
};

Slides.prototype.stop = function () {
    this.stopped = true;
    document.removeEventListener('visibilitychange', this.onVisible);
    this.releaseAwake();
    this.socket.close();
    this.files.clear();
    // An upload under way carries on in the background only while the page is open; it resumes if chosen again.
};

var current = null;

export function start(dotnet) {
    if (current) current.stop();
    current = new Slides(dotnet);
    current.socket.connect();
}

export function send(json) {
    return current ? current.socket.send(JSON.parse(json)) : false;
}

/** A picture's object URL, or null. */
export function picture(name) {
    return current ? current.files.get(name) : Promise.resolve(null);
}

/** The phone's text size for the notes, shared with Script mode. */
export function textSize() {
    var v = NaN;
    try { v = parseFloat(localStorage.getItem('notcho.deck.prompter.size')); } catch (e) { }
    return isFinite(v) ? v : 34;
}

export function setTextSize(size) {
    try { localStorage.setItem('notcho.deck.prompter.size', String(size)); } catch (e) { }
}

export function upload(input, maxBytes) {
    return current ? current.uploadFrom(input, maxBytes) : false;
}

export function cancelUpload() {
    if (current && current.upload) {
        current.upload.cancel();
        current.upload = null;
    }
}

/** Back to the top of the notes, for a new slide. */
export function scrollTop(element) {
    if (element) element.scrollTop = 0;
}

export function stop() {
    if (current) current.stop();
    current = null;
}
