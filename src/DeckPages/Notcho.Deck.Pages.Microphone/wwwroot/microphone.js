// The Microphone page's script: the phone's microphone sent to the computer, for Dictation or the Assistant. It owns the
// socket, the button and the audio, so a press is the browser's own gesture (which a microphone and audio need on a
// phone) and the audio never goes through Blazor. The audio worklet (microphone-worklet.js) brings the microphone down to
// 16 kHz, 16-bit mono and hands it over a fifth of a second at a time, which goes up as base64 in an "audio" frame. Held
// to talk, or tapped on and off; the meter follows the level straight in the page's style. Blazor draws the page and
// hears where things stand. An ES module, which MicrophonePad imports the first time the page shows.
import { DeckSocket, DeniedCode } from '../Notcho.Deck.Web.Sdk/deck-socket.js';

var Worklet = './_content/Notcho.Deck.Pages.Microphone/microphone-worklet.js';

/** How long the microphone stays open after talking, so the next press doesn't lose its first word to opening it. */
var WarmMs = 20000;

/** How long a flush may take before the stop goes anyway. */
var FlushMs = 300;

var InputKey = 'notcho.deck.mic.input';
var ModeKey = 'notcho.deck.mic.mode';

function Mic(dotnet, button, meter) {
    this.dotnet = dotnet;
    this.button = button;
    this.meter = meter;
    this.input = read(InputKey);
    this.mode = read(ModeKey) === 'toggle' ? 'toggle' : 'hold';
    this.ready = false;          // the socket is open and the status has come
    this.talk = 'idle';          // idle, starting, talking, ending
    this.stopped = false;
    this.context = null;
    this.stream = null;
    this.node = null;
    this.warm = 0;
    this.flushed = null;
    this.socket = this.createSocket();
    var self = this;
    this.onDown = function (e) { self.down(e); };
    this.onUp = function (e) { self.up(e); };
    this.onVisible = function () {
        if (document.visibilityState !== 'visible') {
            // Asleep or in the background: nothing goes on being heard.
            self.end();
            self.closeMic();
        } else if (!self.socket.active) {
            self.socket.connect();
        }
    };
    button.addEventListener('pointerdown', this.onDown);
    button.addEventListener('pointerup', this.onUp);
    button.addEventListener('pointercancel', this.onUp);
    button.addEventListener('contextmenu', prevent);
    document.addEventListener('visibilitychange', this.onVisible);
}

Mic.prototype.call = function (name) {
    var args = Array.prototype.slice.call(arguments, 1);
    try { this.dotnet.invokeMethodAsync.apply(this.dotnet, [name].concat(args)).catch(function () { }); } catch (e) { }
};

Mic.prototype.createSocket = function () {
    var self = this;
    return new DeckSocket('/api/p/microphone', {
        unpaired: function () { self.call('OnConnection', 'unpaired'); },
        connecting: function () { self.call('OnConnection', 'connecting'); },
        open: function () { self.socket.resetBackoff(); },
        frame: function (frame) {
            if (frame.t === 'status') {
                self.ready = true;
                self.call('OnStatus', JSON.stringify(frame));
            } else if (frame.t === 'talking') {
                if (self.talk === 'starting') self.setTalk('talking', null);
            } else if (frame.t === 'stopped') {
                self.halt(frame.why || null);
            }
        },
        closed: function (code) {
            self.ready = false;
            self.halt(null);
            if (self.stopped) return false;
            self.call('OnConnection', code === 1008 ? 'unpaired' : code === DeniedCode ? 'denied' : 'offline');
            return code !== 1008;
        }
    }, 10000);
};

Mic.prototype.setTalk = function (state, why) {
    this.talk = state;
    this.button.dataset.talk = state;
    if (state === 'idle') this.level(0);
    this.call('OnTalk', state, why);
};

/** The button down: talking starts (held), or starts or stops (tapped). */
Mic.prototype.down = function (e) {
    e.preventDefault();
    if (this.mode === 'toggle') {
        if (this.talk === 'idle') this.begin();
        else this.end();
        return;
    }
    try { this.button.setPointerCapture(e.pointerId); } catch (x) { }
    this.begin();
};

Mic.prototype.up = function (e) {
    e.preventDefault();
    if (this.mode === 'hold') this.end();
};

/** Starts talking: the microphone opened (inside the press, as a phone wants), then the computer asked to listen. */
Mic.prototype.begin = function () {
    if (this.talk !== 'idle' || !this.ready || !this.input || this.button.disabled) return;
    var self = this;
    this.setTalk('starting', null);
    if (navigator.vibrate) {
        try { navigator.vibrate(15); } catch (e) { }
    }
    this.openMic().then(function (ok) {
        if (!ok || self.talk !== 'starting') {
            if (self.talk === 'starting') self.setTalk('idle', null);
            return;
        }
        clearTimeout(self.warm);
        self.node.port.postMessage('talk');
        self.socket.send({ t: 'start', input: self.input });
    });
};

/** Stops talking: what's left in the worklet goes first, then the stop. */
Mic.prototype.end = function () {
    if (this.talk === 'idle' || this.talk === 'ending') return;
    var self = this;
    this.talk = 'ending';
    // Still opening the microphone: nothing was asked of the computer yet, and now won't be.
    if (!this.node) {
        this.socket.send({ t: 'stop' });
        this.setTalk('idle', null);
        return;
    }
    var done = false;
    var finish = function () {
        if (done) return;
        done = true;
        self.flushed = null;
        self.socket.send({ t: 'stop' });
        self.setTalk('idle', null);
        self.coolDown();
    };
    this.flushed = finish;
    this.node.port.postMessage('flush');
    setTimeout(finish, FlushMs);
};

/** The computer stopped hearing (or the socket went): nothing more is sent, and the page says why. */
Mic.prototype.halt = function (why) {
    if (this.node) this.node.port.postMessage('flush');
    this.flushed = null;
    if (this.talk !== 'idle') this.setTalk('idle', why);
    else if (why) this.call('OnTalk', 'idle', why);
    this.coolDown();
};

/** The microphone, opened once and kept a while after talking. Resolves false, having said why, when it can't be had. */
Mic.prototype.openMic = function () {
    var self = this;
    if (this.node) {
        if (this.context.state !== 'running') this.context.resume().catch(function () { });
        return Promise.resolve(true);
    }
    if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia || !window.AudioContext && !window.webkitAudioContext) {
        this.call('OnProblem', 'unsupported');
        return Promise.resolve(false);
    }
    // Made and resumed inside the press: a phone only lets a page make sound, or hear, from a tap.
    if (!this.context) {
        var Context = window.AudioContext || window.webkitAudioContext;
        this.context = new Context();
    }
    this.context.resume().catch(function () { });
    if (!this.context.audioWorklet) {
        this.call('OnProblem', 'unsupported');
        return Promise.resolve(false);
    }
    var constraints = { audio: { channelCount: 1, echoCancellation: true, noiseSuppression: true, autoGainControl: true } };
    return Promise.all([navigator.mediaDevices.getUserMedia(constraints), this.loadWorklet()])
        .then(function (results) {
            var stream = results[0];
            if (self.stopped) {
                stream.getTracks().forEach(function (t) { t.stop(); });
                return false;
            }
            self.stream = stream;
            var source = self.context.createMediaStreamSource(stream);
            var node = new AudioWorkletNode(self.context, 'notcho-downsampler', { numberOfInputs: 1, numberOfOutputs: 0, channelCount: 1 });
            node.port.onmessage = function (e) { self.heard(e.data); };
            source.connect(node);
            self.source = source;
            self.node = node;
            self.call('OnProblem', null);
            return true;
        })
        .catch(function (e) {
            self.call('OnProblem', e && (e.name === 'NotAllowedError' || e.name === 'SecurityError') ? 'blocked' : 'nomic');
            return false;
        });
};

Mic.prototype.loadWorklet = function () {
    if (!this.loading) this.loading = this.context.audioWorklet.addModule(Worklet);
    return this.loading;
};

/** From the worklet: a chunk of audio to send, a level for the meter, or the flush done. */
Mic.prototype.heard = function (data) {
    if (data.level !== undefined) {
        if (this.talk === 'talking' || this.talk === 'starting') this.level(data.level);
        return;
    }
    if (data.pcm) {
        if (this.talk !== 'idle') this.socket.send({ t: 'audio', audio: base64(new Uint8Array(data.pcm)) });
        if (this.talk === 'ending' && this.flushed) this.flushed();
    }
};

/** The meter, straight in the style: 0 to 1 on a decibel scale, as the computer's own meters read. */
Mic.prototype.level = function (rms) {
    var db = rms > 0 ? 20 * Math.log10(rms) : -100;
    var value = Math.max(0, Math.min(1, (db + 50) / 50));
    this.meter.style.setProperty('--level', value.toFixed(3));
    this.button.style.setProperty('--level', value.toFixed(3));
};

Mic.prototype.coolDown = function () {
    var self = this;
    clearTimeout(this.warm);
    this.warm = setTimeout(function () {
        if (self.talk === 'idle') self.closeMic();
    }, WarmMs);
};

/** Lets go of the microphone, so the phone's recording light goes out. */
Mic.prototype.closeMic = function () {
    clearTimeout(this.warm);
    if (this.stream) this.stream.getTracks().forEach(function (t) { t.stop(); });
    if (this.source) {
        try { this.source.disconnect(); } catch (e) { }
    }
    if (this.node) {
        try { this.node.port.close(); } catch (e) { }
    }
    this.stream = null;
    this.source = null;
    this.node = null;
    if (this.context) this.context.suspend().catch(function () { });
};

Mic.prototype.stop = function () {
    this.end();
    this.stopped = true;
    this.closeMic();
    if (this.context) this.context.close().catch(function () { });
    this.context = null;
    this.button.removeEventListener('pointerdown', this.onDown);
    this.button.removeEventListener('pointerup', this.onUp);
    this.button.removeEventListener('pointercancel', this.onUp);
    this.button.removeEventListener('contextmenu', prevent);
    document.removeEventListener('visibilitychange', this.onVisible);
    this.socket.close();
};

function prevent(e) {
    e.preventDefault();
}

function read(key) {
    try { return window.localStorage.getItem(key); } catch (e) { return null; }
}

function write(key, value) {
    try { window.localStorage.setItem(key, value); } catch (e) { }
}

function base64(bytes) {
    var text = '';
    for (var i = 0; i < bytes.length; i += 0x8000) text += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
    return btoa(text);
}

var current = null;

/** Starts the page: returns what it last talked to and how, "input|mode", for Blazor to show. */
export function start(dotnet, button, meter) {
    if (current) current.stop();
    current = new Mic(dotnet, button, meter);
    current.socket.connect();
    return (current.input || '') + '|' + current.mode;
}

export function setInput(id) {
    if (!current || current.input === id) return;
    current.end();
    current.input = id;
    write(InputKey, id);
}

export function setMode(mode) {
    if (!current) return;
    current.end();
    current.mode = mode === 'toggle' ? 'toggle' : 'hold';
    write(ModeKey, current.mode);
}

export function stop() {
    if (current) current.stop();
    current = null;
}
