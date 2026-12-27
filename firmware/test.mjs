// node firmware/test.mjs
// Checks that the ESP32 code gives the same LED values as the panel, on random layouts and settings.
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { ledPositions, limitPower, mapColors, smooth, ORDERS, STRIPS } from '../panel/leds.mjs';

let seed = 7; // fixed, so a failure can be repeated
const random = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
const int = (lo, hi) => lo + Math.floor(random() * (hi - lo + 1));
const SIDES = ['top', 'right', 'bottom', 'left'];
const CORNERS = ['top-left', 'top-right', 'bottom-right', 'bottom-left'];

const good = Array.from({ length: 300 }, (_, i) => {
  const count = SIDES.map(() => random() < .2 ? 0 : int(1, 120));
  if (!count.some(Boolean)) count[2] = 81;
  const total = count.reduce((a, b) => a + b);
  const gaps = SIDES.map(() => random() < .5 ? [0, 0] : [int(0, 40), int(0, 40)]);
  const samples = SIDES.map(() => random() < .1 ? 0 : int(1, 32));
  if (!samples.some(Boolean)) samples[2] = 8;
  const pixels = Array.from({ length: samples.reduce((a, b) => a + b) * 3 }, () => int(0, 255));
  const s = {
    brightness: int(0, 100), saturation: int(0, 200), gamma: 1 + random() * 2, smoothing: i % 3 ? int(1, 1000) : 0, blackLevel: int(0, 64),
    red: int(0, 100), green: int(0, 100), blue: int(0, 100), group: int(1, 9), rgbw: random() < .5,
  };
  return { count, gaps, inches: int(32, 85), corner: int(0, 3), clockwise: random() < .5, offset: int(0, total - 1), strip: Object.keys(STRIPS)[s.rgbw ? 0 : int(1, 3)], limitMa: int(100, 4000), order: int(0, 5), s, dt: int(1, 100), data: [65, 71, 1, ...samples, ...pixels] };
});
const withData = data => ({ ...good[0], data });
const frame = good[0].data;
const bad = [[], frame.slice(0, 6), frame.slice(0, -1), [...frame, 0], [66, ...frame.slice(1)], [65, 71, 2, ...frame.slice(3)], [65, 71, 1, 0, 0, 0, 0], [65, 71, 1, 255, 255, 255, 255, 1, 2, 3]].map(withData);
const tooLong = { ...good[0], count: [300, 300, 300, 300] };
const cases = [...good, ...bad, tooLong];

const input = [cases.length, ...cases.flatMap(c => [
  ...c.count, ...c.gaps.flat(), c.inches, c.corner, Number(c.clockwise), c.offset,
  c.s.brightness, c.s.saturation, c.s.gamma, c.s.smoothing, c.s.blackLevel, c.s.red, c.s.green, c.s.blue, c.s.group, Number(c.s.rgbw),
  STRIPS[c.strip].ma, c.limitMa, c.order, c.dt, c.data.length, ...c.data,
])].join(' ');

// The panel's answer: sample the same edges, then use its own code
function expected(c) {
  const layout = Object.fromEntries(SIDES.map((side, i) => [side, c.count[i]]));
  const spots = ledPositions({ ...layout, gaps: Object.fromEntries(SIDES.map((side, i) => [side, c.gaps[i]])), inches: c.inches, corner: CORNERS[c.corner], clockwise: c.clockwise, offset: c.offset });
  const raw = spots.map(p => {
    const side = SIDES.indexOf(p.side), n = c.data[3 + side];
    if (!n) return [0, 0, 0];
    const start = 7 + 3 * c.data.slice(3, 3 + side).reduce((a, b) => a + b, 0);
    const x = Math.max(0, Math.min(n - 1, (side % 2 ? p.y : p.x) * n - .5)), i = Math.floor(x), j = Math.min(n - 1, i + 1);
    return [0, 1, 2].map(k => c.data[start + i * 3 + k] * (1 - x + i) + c.data[start + j * 3 + k] * (x - i));
  });
  const target = mapColors(raw, c.s);
  return limitPower(smooth(target.map(() => [0, 0, 0, 0]), target, c.dt, c.s.smoothing), c);
}

const dir = mkdtempSync(join(tmpdir(), 'afterglow-'));
try {
  const program = join(dir, 'test');
  execFileSync('c++', ['-std=c++11', '-O1', '-Wall', '-Wextra', '-Werror', '-fsanitize=undefined', '-fno-sanitize-recover=all', fileURLToPath(new URL('test.cpp', import.meta.url)), '-o', program], { stdio: 'inherit' });
  const run = spawnSync(program, { input, encoding: 'utf8', maxBuffer: 1 << 28, timeout: 20000 });
  assert.equal(run.status, 0, run.stderr);
  const lines = run.stdout.trim().split('\n');
  assert.equal(lines.length, cases.length);

  let worst = 0;
  good.forEach((c, i) => {
    const [n, ...values] = lines[i].split(' ').map(Number), { leds, ma } = expected(c), want = leds.flat();
    assert.equal(n, want.length / 4, `case ${i}: LED count`);
    want.forEach((v, k) => { worst = Math.max(worst, Math.abs(v - values[k])); });
    assert.ok(worst < .25, `case ${i}: differs by ${worst}`);
    assert.ok(Math.abs(values[want.length] - ma) < .1 && ma <= Math.max(c.limitMa, n) + .001, `case ${i}: current`);
    const wire = values.slice(want.length + 1);
    const bytes = leds.flatMap(led => [...[...ORDERS[c.order]].map(k => led['RGB'.indexOf(k)]), ...(c.s.rgbw ? [led[3]] : [])]);
    assert.equal(wire.length, bytes.length, `case ${i}: bytes on the wire`);
    bytes.forEach((v, k) => assert.ok(Math.abs(wire[k] - v) <= .51, `case ${i}: wire byte ${k}`));
  });
  bad.forEach((_, i) => assert.equal(lines[good.length + i], 'bad frame', `bad frame ${i} was accepted`));
  assert.equal(lines.at(-1), '0 0.000', 'a layout over the limit gives no LEDs');
  console.log(`ok, ${good.length} layouts, largest difference ${worst.toFixed(4)} of 255`);
} finally { rmSync(dir, { recursive: true }); }
