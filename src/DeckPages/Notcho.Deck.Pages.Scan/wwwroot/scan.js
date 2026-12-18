// The Scan page's pictures: each one the camera (or the photo library) gives is made an upright JPEG no bigger than the
// computer needs to read it, shown as a thumbnail, and sent to the scan module one at a time over the resumable upload
// (deck-upload.js), progress, the upload's id and failures going to .NET (ScanPad). An ES module, which the page imports
// when it first shows.
import { DeckUpload } from '../Notcho.Deck.Web.Sdk/deck-upload.js';

const Module = 'scan';
// The longest side sent: plenty for text to be read, and a quarter of a phone camera's pixels or less.
const MaxSide = 3200;
const Quality = 0.9;

function Scans(dotnet) {
    this.dotnet = dotnet;
    this.queue = [];
    this.upload = null;
    this.urls = [];
    this.stopped = false;
    this.next = 0;
}

Scans.prototype.call = function (name) {
    var args = Array.prototype.slice.call(arguments, 1);
    this.dotnet.invokeMethodAsync.apply(this.dotnet, [name].concat(args)).catch(function () { });
};

/**
 * The files the input holds, each given a key and queued for where they go; .NET hears each one as it's ready (OnShot:
 * its key, its thumbnail's URL and where it goes), then its progress and how it went. Returns how many there were.
 */
Scans.prototype.take = function (input, maxBytes, destination) {
    var files = input && input.files ? Array.prototype.slice.call(input.files) : [];
    // The same picture chosen again still fires change.
    if (input) input.value = '';
    var self = this;
    files.forEach(function (file) {
        var key = 'shot-' + (++self.next);
        self.queue.push(prepare(file).then(function (prepared) {
            var url = URL.createObjectURL(prepared);
            self.urls.push(url);
            self.call('OnShot', key, url, destination);
            return { key: key, file: prepared, maxBytes: maxBytes };
        }));
    });
    this.pump();
    return files.length;
};

/** The next picture waiting, once the one before is in (or has failed). */
Scans.prototype.pump = function () {
    if (this.upload || this.stopped || this.queue.length === 0) return;
    var self = this;
    var waiting = this.queue.shift();
    this.upload = 'preparing';
    waiting.then(function (shot) {
        if (self.stopped) return;
        if (shot.maxBytes > 0 && shot.file.size > shot.maxBytes) {
            self.call('OnShotFailed', shot.key, 'tooBig');
            self.upload = null;
            self.pump();
            return;
        }
        // .NET tells the computer where this one goes first: the computer reads it when the last byte is in, and only
        // one picture is ever on its way, so each goes where it was taken for.
        self.dotnet.invokeMethodAsync('OnShotStarting', shot.key).catch(function () { }).then(function () {
            if (self.stopped) return;
            var upload = new DeckUpload(Module, shot.file, {
                progress: function (sent, total) { self.call('OnShotProgress', shot.key, sent, total); },
                done: function (id) { self.finished(upload); self.call('OnShotSent', shot.key, id); },
                failed: function (reason) { self.finished(upload); self.call('OnShotFailed', shot.key, reason); }
            });
            self.upload = upload;
            upload.start();
        });
    });
};

Scans.prototype.finished = function (upload) {
    if (this.upload === upload) this.upload = null;
    this.pump();
};

Scans.prototype.stop = function () {
    this.stopped = true;
    if (this.upload && this.upload !== 'preparing') this.upload.cancel();
    this.upload = null;
    this.queue = [];
    this.urls.forEach(function (url) { URL.revokeObjectURL(url); });
    this.urls = [];
};

/**
 * The picture turned the way it was held (its EXIF orientation applied, which the computer's text recognisers don't all
 * do), shrunk to MaxSide and made a JPEG; the file as it was when the browser can't (an older one, or a kind it can't
 * draw).
 */
function prepare(file) {
    if (!window.createImageBitmap || !file.type || file.type.indexOf('image/') !== 0) return Promise.resolve(file);
    return createImageBitmap(file, { imageOrientation: 'from-image' }).then(function (bitmap) {
        var scale = Math.min(1, MaxSide / Math.max(bitmap.width, bitmap.height));
        var width = Math.max(1, Math.round(bitmap.width * scale));
        var height = Math.max(1, Math.round(bitmap.height * scale));
        var canvas = document.createElement('canvas');
        canvas.width = width;
        canvas.height = height;
        canvas.getContext('2d').drawImage(bitmap, 0, 0, width, height);
        if (bitmap.close) bitmap.close();
        return new Promise(function (resolve) {
            canvas.toBlob(function (blob) {
                var name = (file.name || 'Scan').replace(/\.[^.]*$/, '') + '.jpg';
                resolve(blob ? new File([blob], name, { type: 'image/jpeg', lastModified: file.lastModified || Date.now() }) : file);
            }, 'image/jpeg', Quality);
        });
    }).catch(function () { return file; });
}

var current = null;

export function start(dotnet) {
    if (current) current.stop();
    current = new Scans(dotnet);
}

export function take(input, maxBytes, destination) {
    return current ? current.take(input, maxBytes, destination) : 0;
}

export function stop() {
    if (current) current.stop();
    current = null;
}
