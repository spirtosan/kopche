// Generates the deck's feedback sounds as small 16-bit mono WAV files (original, synthesized — no licensing issues).
// Usage: node tools/sounds/generate.js [outDir]   (default: android/app/src/main/res/raw)
'use strict';
const fs = require('fs');
const path = require('path');

const RATE = 22050;
const out = process.argv[2] || path.join(__dirname, '..', '..', 'android', 'app', 'src', 'main', 'res', 'raw');

function wav(samples) {
  const data = Buffer.alloc(samples.length * 2);
  samples.forEach((s, i) => data.writeInt16LE(Math.round(Math.max(-1, Math.min(1, s)) * 32767), i * 2));
  const h = Buffer.alloc(44);
  h.write('RIFF', 0); h.writeUInt32LE(36 + data.length, 4); h.write('WAVE', 8);
  h.write('fmt ', 12); h.writeUInt32LE(16, 16); h.writeUInt16LE(1, 20); h.writeUInt16LE(1, 22);
  h.writeUInt32LE(RATE, 24); h.writeUInt32LE(RATE * 2, 28); h.writeUInt16LE(2, 32); h.writeUInt16LE(16, 34);
  h.write('data', 36); h.writeUInt32LE(data.length, 40);
  return Buffer.concat([h, data]);
}

/** Sine blip with a fast attack and exponential decay. */
function blip(freq, ms, { gain = 0.5, decay = 6, start = 0, into } = {}) {
  const n = Math.round(RATE * ms / 1000);
  const buf = into || new Float64Array(Math.round(RATE * (start + ms) / 1000));
  const off = Math.round(RATE * start / 1000);
  for (let i = 0; i < n; i++) {
    const t = i / RATE;
    const attack = Math.min(1, i / (RATE * 0.002));
    const env = attack * Math.exp(-decay * i / n);
    buf[off + i] += gain * env * Math.sin(2 * Math.PI * freq * t);
  }
  return buf;
}

function seq(parts, totalMs) {
  const buf = new Float64Array(Math.round(RATE * totalMs / 1000));
  for (const p of parts) blip(p.freq, p.ms, { ...p, into: buf });
  return buf;
}

/** Short mechanical click: filtered noise burst + a low thump. */
function click() {
  const n = Math.round(RATE * 0.03);
  const buf = new Float64Array(n);
  let lp = 0, seed = 12345;
  for (let i = 0; i < n; i++) {
    seed = (seed * 1103515245 + 12345) & 0x7fffffff;
    const noise = (seed / 0x7fffffff) * 2 - 1;
    lp += 0.35 * (noise - lp);
    const env = Math.exp(-i / (RATE * 0.004));
    buf[i] = 0.55 * env * lp + 0.35 * Math.exp(-i / (RATE * 0.008)) * Math.sin(2 * Math.PI * 180 * i / RATE);
  }
  return buf;
}

const sounds = {
  click: click(),
  toggle_on: seq([{ freq: 880, ms: 45, gain: 0.35 }, { freq: 1320, ms: 60, gain: 0.35, start: 50 }], 115),
  toggle_off: seq([{ freq: 660, ms: 60, gain: 0.3 }], 65),
  error: seq([{ freq: 220, ms: 70, gain: 0.45, decay: 3 }, { freq: 196, ms: 90, gain: 0.45, decay: 3, start: 95 }], 190),
  done: seq([{ freq: 1047, ms: 80, gain: 0.25 }, { freq: 1319, ms: 80, gain: 0.25, start: 60 }, { freq: 1568, ms: 140, gain: 0.25, start: 120 }], 265),
};

fs.mkdirSync(out, { recursive: true });
for (const [name, samples] of Object.entries(sounds)) {
  const file = path.join(out, `${name}.wav`);
  fs.writeFileSync(file, wav(samples));
  console.log(file, fs.statSync(file).size, 'bytes');
}
