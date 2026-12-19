// Procedural cumbia for the Notcho video: 120 BPM, G major, 74 s. Writes music.wav
// Güiro on every beat, kick on 1 and 3, congas on 2 and 4, a root–fifth bass,
// accordion stabs on the off-beats and an accordion melody, a timbal fill into each scene cut.
const fs = require('fs');
const SR = 44100, DUR = 74, N = SR * DUR;
const BPM = 120, BEAT = 60 / BPM, BAR = BEAT * 4;
const L = new Float32Array(N), R = new Float32Array(N);

const midi = m => 440 * Math.pow(2, (m - 69) / 12);
const env = (t, a, d) => t < 0 ? 0 : t < a ? t / a : Math.exp(-(t - a) / d);
let seed = 1; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647 * 2 - 1;
const put = (i, v, pan = 0.5) => { if (i >= 0 && i < N) { L[i] += v * (1 - pan) * 2 * 0.5 * 2; R[i] += v * pan * 2 * 0.5 * 2; } };

// G  D  Em  C, two bars each (one cycle = 8 bars = 16 s)
const CHORDS = [[55, 59, 62], [54, 57, 62], [52, 55, 59], [52, 55, 60]];
const ROOTS = [43, 38, 40, 36];
const FIFTHS = [50, 45, 47, 43];
const chordAt = t => Math.floor(t / (BAR * 2)) % 4;

// sections (seconds)
const DRUMS_IN = 6, BASS_IN = 4, MELODY_IN = 12, BREAK = [40, 42], DROP_OUT = 66;
const CUTS = [6, 12, 18, 24, 30, 36, 42, 48, 54, 60];
const inBreak = t => t >= BREAK[0] && t < BREAK[1];

// ---- accordion voice: two reeds a few cents apart (musette), with bellows tremolo ----
function accordion(t0, dur, note, gain, pan = 0.5) {
  const s0 = Math.floor(t0 * SR), n = Math.floor((dur + 0.08) * SR);
  const f = midi(note), f1 = f * Math.pow(2, 7 / 1200), f2 = f * Math.pow(2, -7 / 1200);
  let p1 = 0, p2 = 0, p3 = 0, lp = 0;
  for (let j = 0; j < n; j++) {
    const t = j / SR;
    p1 = (p1 + f1 / SR) % 1; p2 = (p2 + f2 / SR) % 1; p3 = (p3 + f * 2 / SR) % 1;
    // reedy pulse waves, an octave reed underneath, softened by a low-pass
    const s = (p1 < 0.3 ? 1 : -1) + (p2 < 0.3 ? 1 : -1) + 0.4 * (p3 < 0.5 ? 1 : -1);
    lp += 0.18 * (s - lp);
    const a = t < 0.012 ? t / 0.012 : t < dur ? 1 : Math.max(0, 1 - (t - dur) / 0.08);
    const trem = 1 + 0.12 * Math.sin(2 * Math.PI * 5.5 * t);
    put(s0 + j, lp * a * trem * gain, pan);
  }
}

// ---- pad (soft, under everything) ----
{
  let lpL = 0, lpR = 0; const ph = new Float64Array(32);
  for (let i = 0; i < N; i++) {
    const t = i / SR; const c = CHORDS[chordAt(t)];
    let sl = 0, sr = 0, k = 0;
    for (const n of [...c, c[0] + 12]) for (const d of [-0.08, 0.08]) {
      ph[k] = (ph[k] + midi(n) * Math.pow(2, d / 12) / SR) % 1;
      const s = 2 * (ph[k] - Math.floor(ph[k] + 0.5));
      if (d < 0) sl += s; else sr += s; k++;
    }
    const a = 0.03 + 0.05 * Math.min(1, t / 6);
    lpL += a * (sl - lpL); lpR += a * (sr - lpR);
    const fade = Math.min(1, t / 2) * (t > DUR - 3 ? Math.max(0, (DUR - t) / 3) : 1);
    const g = (t < DRUMS_IN || t >= DROP_OUT ? 0.018 : 0.009) * fade;
    L[i] += lpL * g; R[i] += lpR * g;
  }
}

// ---- kick on 1 and 3 ----
const kick = (t0, gain = 0.8) => {
  const s0 = Math.floor(t0 * SR); let ph = 0;
  for (let j = 0; j < SR * 0.35; j++) {
    const t = j / SR; ph += (50 + 90 * Math.exp(-t * 30)) / SR;
    put(s0 + j, Math.sin(2 * Math.PI * ph) * Math.exp(-t * 9) * gain * 0.5);
  }
};

// ---- congas: a slap and open tones ----
const conga = (t0, open, gain, pan) => {
  const s0 = Math.floor(t0 * SR), f = open ? 210 : 330; let ph = 0, lp = 0;
  for (let j = 0; j < SR * 0.25; j++) {
    const t = j / SR; ph += f * (1 + 0.3 * Math.exp(-t * 40)) / SR;
    const n = rnd(); lp += 0.3 * (n - lp);
    const v = Math.sin(2 * Math.PI * ph) * Math.exp(-t * (open ? 14 : 30)) + (open ? 0 : (n - lp) * Math.exp(-t * 60) * 0.8);
    put(s0 + j, v * gain, pan);
  }
};

// ---- güiro: a ratcheting scrape of filtered noise ----
const guiro = (t0, dur, gain) => {
  const s0 = Math.floor(t0 * SR); let lp = 0, hp = 0, prev = 0;
  for (let j = 0; j < SR * dur; j++) {
    const t = j / SR; const n = rnd();
    lp += 0.55 * (n - lp); hp = lp - prev; prev = lp;
    const teeth = 0.5 + 0.5 * Math.sin(2 * Math.PI * 70 * t);          // ridges on the gourd
    const a = Math.min(1, t / 0.01) * Math.max(0, 1 - t / dur);
    put(s0 + j, hp * teeth * a * gain, 0.65);
  }
};

// ---- timbal fill: four 16ths into each cut ----
const timbal = (t0, gain = 0.25) => {
  for (let k = 0; k < 4; k++) {
    const s0 = Math.floor((t0 + k * BEAT / 4) * SR), f = 520 - k * 40; let ph = 0;
    for (let j = 0; j < SR * 0.12; j++) {
      const t = j / SR; ph += f / SR;
      put(s0 + j, (Math.sin(2 * Math.PI * ph) * 0.7 + rnd() * 0.5) * Math.exp(-t * 28) * gain * (0.7 + k * 0.1), 0.35);
    }
  }
};

for (let t = DRUMS_IN; t < DROP_OUT - 0.01; t += BEAT) {
  const b = Math.round((t - DRUMS_IN) / BEAT) % 4;
  // the güiro never stops: long scrape on the beat, two short ones after it
  guiro(t, BEAT * 0.4, 0.22); guiro(t + BEAT * 0.5, BEAT * 0.18, 0.15); guiro(t + BEAT * 0.75, BEAT * 0.18, 0.15);
  if (!inBreak(t)) {
    if (b === 0 || b === 2) kick(t);
    if (b === 1 || b === 3) conga(t, false, 0.22, 0.3);
    if (b === 2 || b === 3) conga(t + BEAT * 0.5, true, 0.25, 0.7);
  }
}
for (const c of CUTS) if (c > DRUMS_IN) timbal(c - BEAT);

// ---- bass: root on 1, fifth on 3, a pickup on the "and" of 4 ----
{
  const note = (t0, m, dur, gain) => {
    const s0 = Math.floor(t0 * SR), f = midi(m); let ph = 0, lp = 0;
    for (let j = 0; j < SR * dur; j++) {
      const t = j / SR; ph = (ph + f / SR) % 1;
      const s = Math.sin(2 * Math.PI * ph) + 0.35 * (1 - 4 * Math.abs(ph - 0.5));
      lp += 0.25 * (s - lp);
      put(s0 + j, lp * env(t, 0.005, 0.35) * Math.min(1, (dur - t) / 0.03) * gain);
    }
  };
  for (let t = BASS_IN; t < DROP_OUT - 0.01; t += BAR) if (!inBreak(t)) {
    const c = chordAt(t + 0.01), g = t < DRUMS_IN ? 0.25 : 0.38;
    note(t, ROOTS[c], BEAT * 0.9, g);
    note(t + BEAT * 2, FIFTHS[c], BEAT * 0.9, g);
    note(t + BEAT * 3.5, ROOTS[c] + 12, BEAT * 0.45, g * 0.8);
  }
}

// ---- accordion stabs on every off-beat ----
for (let t = DRUMS_IN; t < DROP_OUT - 0.01; t += BEAT) if (!inBreak(t)) {
  const c = CHORDS[chordAt(t + 0.01)];
  for (const n of c) accordion(t + BEAT * 0.5, BEAT * 0.28, n + 12, 0.018, 0.35);
}

// ---- accordion melody: an 8-bar hook over G D Em C, [beat, note, beats] ----
const HOOK = [
  [0, 74, .5], [.5, 71, .5], [1, 74, .5], [1.5, 79, 1], [2.5, 78, .5], [3, 76, .5], [3.5, 74, .5],
  [4, 71, 1], [5, 74, .5], [5.5, 71, .5], [6, 69, 1.5],
  [8, 69, .5], [8.5, 66, .5], [9, 69, .5], [9.5, 74, 1], [10.5, 76, .5], [11, 74, .5], [11.5, 69, .5],
  [12, 66, 1], [13, 69, .5], [13.5, 66, .5], [14, 64, 1.5],
  [16, 67, .5], [16.5, 64, .5], [17, 67, .5], [17.5, 71, 1], [18.5, 69, .5], [19, 67, .5], [19.5, 71, .5],
  [20, 76, 1], [21, 74, .5], [21.5, 71, .5], [22, 67, 1.5],
  [24, 64, .5], [24.5, 67, .5], [25, 72, .5], [25.5, 76, 1], [26.5, 74, .5], [27, 72, .5], [27.5, 71, .5],
  [28, 69, 1], [29, 71, .5], [29.5, 72, .5], [30, 74, 1], [31, 69, .5], [31.5, 71, .5],
];
for (let c0 = MELODY_IN; c0 < DROP_OUT; c0 += BAR * 8)
  HOOK.map(([b, n, d]) => [c0 + b * BEAT, n, d])
    .filter(([t]) => t < DROP_OUT && !inBreak(t))
    .forEach(([t, n, d]) => accordion(t, d * BEAT * 0.92, n, 0.05, 0.55));

// ---- risers and the ending ----
const riser = (start, len, g) => {
  let lp = 0;
  for (let i = Math.floor(start * SR); i < (start + len) * SR && i < N; i++) {
    const p = (i / SR - start) / len, n = rnd(); lp += (0.02 + 0.5 * p * p) * (n - lp);
    put(i, (n - lp) * p * p * g, 0.5 + 0.4 * Math.sin(p * 20));
  }
};
riser(4, 2, 0.16); riser(BREAK[0], 2, 0.14); riser(DROP_OUT - 2, 2, 0.1);

// intro: a held G chord swelling in, and a quick run up as the hat drops out of the notch (≈2 s)
for (const n of [55, 59, 62, 67]) accordion(0.3, 3.6, n, 0.012);
[62, 66, 67, 71, 74, 79].forEach((n, k) => accordion(1.9 + k * BEAT / 4, k === 5 ? BEAT * 1.5 : BEAT * 0.22, n, 0.04, 0.55));

// final hit: a kick, one long güiro scrape and a held G chord on the accordion
kick(DROP_OUT + BEAT * 2, 1);
guiro(DROP_OUT + BEAT * 2, 0.5, 0.25);
for (const n of [67, 71, 74, 79]) accordion(DROP_OUT + BEAT * 2, 3.5, n, 0.03);

// ---- master: soft clip + normalise, fade the tail ----
let peak = 0;
for (let i = 0; i < N; i++) {
  const t = i / SR, f = t > DUR - 2.5 ? Math.max(0, (DUR - t) / 2.5) : 1;
  L[i] = Math.tanh(L[i] * 1.2) * f; R[i] = Math.tanh(R[i] * 1.2) * f;
  peak = Math.max(peak, Math.abs(L[i]), Math.abs(R[i]));
}
const norm = 0.89 / peak;
const buf = Buffer.alloc(44 + N * 4);
buf.write('RIFF', 0); buf.writeUInt32LE(36 + N * 4, 4); buf.write('WAVE', 8);
buf.write('fmt ', 12); buf.writeUInt32LE(16, 16); buf.writeUInt16LE(1, 20); buf.writeUInt16LE(2, 22);
buf.writeUInt32LE(SR, 24); buf.writeUInt32LE(SR * 4, 28); buf.writeUInt16LE(4, 32); buf.writeUInt16LE(16, 34);
buf.write('data', 36); buf.writeUInt32LE(N * 4, 40);
for (let i = 0; i < N; i++) {
  buf.writeInt16LE(Math.round(L[i] * norm * 32767), 44 + i * 4);
  buf.writeInt16LE(Math.round(R[i] * norm * 32767), 46 + i * 4);
}
fs.writeFileSync(__dirname + '/music.wav', buf);
console.log('music.wav written, peak', peak.toFixed(2));
