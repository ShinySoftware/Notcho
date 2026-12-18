// The Microphone page's audio worklet: the phone's microphone, on the browser's audio thread, brought down to what the
// computer's speech models hear (16 kHz, 16-bit, mono) and handed to the page a fifth of a second at a time, with the
// level for the meter about twenty times a second. Each output sample is the average of the input samples it stands for,
// which keeps what's above 8 kHz from folding back into the speech. Only while the page says it's talking; a flush hands
// over whatever is left, so the last word isn't cut off.

var TargetRate = 16000;
var ChunkSamples = 3200;      // a fifth of a second at 16 kHz
var LevelEvery = 800;         // twenty levels a second

class Downsampler extends AudioWorkletProcessor {
    constructor() {
        super();
        this.step = sampleRate / TargetRate;
        this.talking = false;
        this.reset();
        var self = this;
        this.port.onmessage = function (e) {
            if (e.data === 'talk') {
                self.reset();
                self.talking = true;
            } else if (e.data === 'flush') {
                self.send();
                self.talking = false;
            }
        };
    }

    reset() {
        this.out = new Int16Array(ChunkSamples);
        this.filled = 0;
        this.sum = 0;
        this.count = 0;
        this.position = 0;
        this.squares = 0;
        this.levelCount = 0;
    }

    send() {
        if (this.filled === 0) return;
        var chunk = this.out.slice(0, this.filled);
        this.port.postMessage({ pcm: chunk.buffer }, [chunk.buffer]);
        this.out = new Int16Array(ChunkSamples);
        this.filled = 0;
    }

    process(inputs) {
        var input = inputs[0];
        if (!this.talking || !input || input.length === 0) return true;
        var channel = input[0];
        for (var i = 0; i < channel.length; i++) {
            this.sum += channel[i];
            this.count++;
            this.position += 1;
            if (this.position >= this.step) {
                this.position -= this.step;
                var sample = Math.max(-1, Math.min(1, this.sum / this.count));
                this.sum = 0;
                this.count = 0;
                this.out[this.filled++] = sample < 0 ? sample * 0x8000 : sample * 0x7fff;
                this.squares += sample * sample;
                if (++this.levelCount >= LevelEvery) {
                    this.port.postMessage({ level: Math.sqrt(this.squares / this.levelCount) });
                    this.squares = 0;
                    this.levelCount = 0;
                }
                if (this.filled === ChunkSamples) this.send();
            }
        }
        return true;
    }
}

registerProcessor('notcho-downsampler', Downsampler);
