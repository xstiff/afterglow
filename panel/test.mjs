// node panel/test.mjs
import assert from 'node:assert/strict';
import dgram from 'node:dgram';
import { readFileSync } from 'node:fs';
import http from 'node:http';
import net from 'node:net';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { ADDONS, isAddress } from './addons.mjs';
import { mapColors, smooth, toScreen, ledPositions, sideOrder, chooseCorner, chooseDirection, limitPower, HARDWARE, DEFAULTS, LAYOUT } from './leds.mjs';

// The Home Assistant card has its own copy of leds.mjs
assert.equal(readFileSync(new URL('../custom_components/afterglow/card/leds.mjs', import.meta.url), 'utf8'), readFileSync(new URL('./leds.mjs', import.meta.url), 'utf8'), 'copy panel/leds.mjs to the Home Assistant card');

// Add-ons: every entry has the parts docs/ADDONS.md asks for
const text = v => typeof v === 'string' && v.trim() === v && v.length > 0;
assert.equal(new Set(ADDONS.map(a => a.id)).size, ADDONS.length, 'two add-ons share an id');
for (const a of ADDONS) {
  const known = ['id', 'name', 'about', 'site', 'fields', 'open', 'connect', 'controls', 'waiting'];
  for (const key of Object.keys(a)) assert.ok(known.includes(key), `${a.id}: unknown part "${key}"`);
  assert.match(a.id, /^[a-z][a-z0-9-]{0,30}$/, `${a.id}: id`);
  assert.ok(!['tv', 'light', 'off', 'none', 'panel', 'addon', 'waiting'].includes(a.id), `${a.id}: this id has another meaning`);
  for (const key of ['name', 'about', 'waiting']) assert.ok(text(a[key]), `${a.id}: ${key} is missing`);
  if (a.site !== undefined) assert.match(a.site, /^https:\/\//, `${a.id}: site`);
  assert.ok(Array.isArray(a.fields), `${a.id}: fields must be a list`);
  for (const f of a.fields) {
    assert.match(f.key, /^[a-z][a-zA-Z0-9]*$/, `${a.id}: field key`);
    assert.ok(text(f.label), `${a.id}: field label`);
    if (f.check) assert.equal(typeof f.check(''), 'string', `${a.id}: check must return a text`);
  }
  for (const key of ['open', 'connect', 'controls']) if (a[key] !== undefined) assert.equal(typeof a[key], 'function', `${a.id}: ${key}`);
}
for (const good of ['192.168.1.60', '192.168.1.60:9000', 'ledfx.local', 'server']) assert.ok(isAddress(good), good);
for (const bad of ['', 'http://a', 'a/b', 'a b', 'a@b', '-a', 'a:']) assert.ok(!isAddress(bad), bad);

// LedFx: adds the strip once, starts an effect once, and corrects the LED count
{
  const calls = [], devices = {}, virtuals = {};
  const fake = http.createServer(async (q, r) => {
    let body = ''; for await (const part of q) body += part;
    const data = body && JSON.parse(body);
    if (q.method !== 'GET') calls.push(`${q.method} ${q.url}`);
    let answer = { status: 'success' };
    if (q.url === '/api/devices' && q.method === 'POST') {
      devices.afterglow = { id: 'afterglow', type: data.type, config: data.config };
      virtuals.afterglow = { id: 'afterglow', is_device: 'afterglow', active: false, effect: {}, last_effect: null, config: { frequency_min: 20, frequency_max: 15000 } };
      answer.device = devices.afterglow;
    } else if (q.url === '/api/schema') answer.effects = { energy: { id: 'energy', name: 'Energy', category: 'Classic', advanced_keys: ['diag'], schema: { properties: {
      diag: { type: 'boolean', default: false }, blur: { type: 'number', minimum: 0, maximum: 10, title: 'Blur', default: 4 }, sensitivity: { type: 'number', minimum: .3, maximum: .99, title: 'Sensitivity', default: .6 },
      color_lows: { type: 'color', gradient: false, title: 'Color Lows', default: 'red' }, mirror: { type: 'boolean', title: 'Mirror', default: true }, mixing_mode: { type: 'string', enum: ['additive', 'overlap'], title: 'Mixing', default: 'additive' } } } },
      plasma2d: { id: 'plasma2d', name: 'Plasma', category: 'Matrix', schema: {} } };
    else if (q.url === '/api/colors') Object.assign(answer, { colors: { builtin: { red: '#ff0000' } }, gradients: { builtin: {}, user: {} } });
    else if (q.url === '/api/virtuals' && q.method === 'POST') virtuals.afterglow.config = data.config;
    else if (q.url === '/api/devices/afterglow') Object.assign(devices.afterglow.config, data.config);
    else if (q.url.endsWith('/effects')) Object.assign(virtuals.afterglow, { active: true, effect: { type: data.type, config: { ...virtuals.afterglow.effect.config, ...data.config } } });
    else if (q.method === 'PUT') virtuals.afterglow.active = data.active;
    else answer = { status: 'success', devices, virtuals };
    r.end(JSON.stringify(answer));
  });
  await new Promise(done => fake.listen(0, '127.0.0.1', done));
  const ledfx = ADDONS.find(a => a.id === 'ledfx'), s = { address: `127.0.0.1:${fake.address().port}` };
  const connect = leds => ledfx.connect(s, { address: '192.168.1.50', port: 4048, leds });
  await connect(106);
  assert.deepEqual(calls.splice(0), ['POST /api/devices', 'POST /api/virtuals/afterglow/effects']);
  await connect(106);
  assert.deepEqual(calls.splice(0), [], 'nothing to change the second time');
  virtuals.afterglow.active = false;
  await connect(90);
  assert.deepEqual(calls.splice(0), ['PUT /api/devices/afterglow', 'PUT /api/virtuals/afterglow']);
  assert.deepEqual(devices.afterglow.config, { name: 'Afterglow', ip_address: '192.168.1.50', port: 4048, pixel_count: 90 });
  const controls = async () => Object.fromEntries((await ledfx.controls(s, { address: '192.168.1.50', port: 4048, leds: 90 })).map(c => [c.id, c]));
  let c = await controls();
  assert.deepEqual(Object.keys(c), ['effect', 'range', 'blur', 'sensitivity', 'color_lows', 'mirror', 'mixing_mode']);
  assert.deepEqual(c.effect.options, [['energy', 'Energy', 'Classic']], 'effects for LED panels are left out');
  assert.equal(c.color_lows.value, '#ff0000');
  assert.deepEqual([c.sensitivity.more, c.blur.more], [false, true]);
  for (const x of Object.values(c)) { assert.ok(['choice', 'range', 'switch', 'color'].includes(x.type), x.id); assert.equal(typeof x.set, 'function', x.id); }
  await c.range.set('130'); await c.sensitivity.set(.9);
  c = await controls();
  assert.deepEqual([c.range.value, c.sensitivity.value], [130, .9]);
  assert.deepEqual(virtuals.afterglow.config, { frequency_min: 20, frequency_max: 130 });
  await new Promise(done => { fake.close(done); fake.closeAllConnections(); });
  await assert.rejects(connect(90), /does not answer/);
}

// Colour pipeline
const plain = { ...DEFAULTS, brightness: 100, saturation: 100, gamma: 1, rgbw: false };
const raw = Array.from({ length: 81 }, (_, i) => [i, 0, 0]);
const reds = s => mapColors(raw, { ...plain, ...s }).map(c => Math.round(c[0]));
assert.deepEqual(reds({}), raw.map(c => c[0]));
assert.deepEqual(reds({ group: 3 }).slice(0, 4), [1, 1, 1, 4]);
assert.equal(reds({ blackLevel: 10 })[10], 0);
assert.deepEqual(mapColors([[200, 150, 100]], { ...plain, rgbw: true })[0].map(Math.round), [100, 50, 0, 100]);
assert.equal(smooth([[0, 0, 0, 0]], [[100, 0, 0, 0]], 100, 0)[0][0], 100);
assert.ok(Math.abs(smooth([[0, 0, 0, 0]], [[100, 0, 0, 0]], 100, 100)[0][0] - 63.2) < 0.1);
assert.deepEqual(toScreen([0, 0, 0, 255]), [255, 255, 255]);

// Layout: consecutive LEDs must be neighbours all the way round, from the chosen corner
assert.deepEqual(sideOrder(LAYOUT), ['bottom', 'right', 'top', 'left']);
const corners = { 'top-left': [0, 0], 'top-right': [1, 0], 'bottom-right': [1, 1], 'bottom-left': [0, 1] };
for (const [corner, [cx, cy]] of Object.entries(corners)) for (const clockwise of [true, false]) {
  const p = ledPositions({ ...LAYOUT, top: 40, right: 20, bottom: 40, left: 20, corner, clockwise });
  assert.equal(p.length, 120);
  assert.ok(Math.hypot(p[0].x - cx, p[0].y - cy) < .03, `${corner} starts at its corner`);
  p.forEach((a, i) => { const b = p[(i + 1) % 120]; assert.ok(Math.hypot(a.x - b.x, a.y - b.y) < .06, `${corner} ${clockwise} ${i}`); });
  const cross = (p[0].x - .5) * (p[5].y - .5) - (p[0].y - .5) * (p[5].x - .5);
  assert.equal(cross > 0, clockwise); // y points down, so positive is clockwise
}
assert.ok(ledPositions(LAYOUT)[0].x < .01 && ledPositions(LAYOUT)[80].x > .99);
assert.deepEqual(ledPositions({ ...LAYOUT, offset: 5 })[0], ledPositions(LAYOUT)[5]);
assert.deepEqual(ledPositions({ ...LAYOUT, offset: 5 })[80], ledPositions(LAYOUT)[4]);
assert.deepEqual(ledPositions({ ...LAYOUT, bottom: 0 }), []);

// Gaps: 10 cm bare at the left and 15 cm at the right of a 55 inch screen, 121.8 cm wide
for (const clockwise of [false, true]) {
  const p = ledPositions({ ...LAYOUT, clockwise, gaps: { ...LAYOUT.gaps, bottom: [10, 15] } });
  const xs = p.map(led => led.x * 121.76).sort((a, b) => a - b);
  assert.ok(xs[0] > 10 && xs[0] < 11 && xs[80] < 106.8 && xs[80] > 105.8);
  assert.equal(p[0].x < p[80].x, !clockwise);
}
assert.ok(ledPositions({ ...LAYOUT, gaps: { ...LAYOUT.gaps, bottom: [900, 900] } }).every(led => led.x >= 0 && led.x <= 1));

// Choosing the start: only corners, and always one the strip really starts at
const all = { top: 9, right: 5, bottom: 9, left: 5 }, bottomOnly = { top: 0, right: 0, bottom: 9, left: 0 };
for (const corner of Object.keys(corners)) for (const clockwise of [true, false]) {
  assert.deepEqual(chooseCorner(all, corner, clockwise), { corner, clockwise, offset: 0 });
  assert.deepEqual(chooseDirection(all, corner, clockwise), { corner, clockwise, offset: 0 });
}
assert.deepEqual(chooseCorner(bottomOnly, 'bottom-right', false), { corner: 'bottom-right', clockwise: true, offset: 0 });
assert.deepEqual(chooseCorner(bottomOnly, 'bottom-left', true), { corner: 'bottom-left', clockwise: false, offset: 0 });
assert.deepEqual(chooseDirection(bottomOnly, 'bottom-left', true), { corner: 'bottom-right', clockwise: true, offset: 0 });
assert.equal(ledPositions({ ...LAYOUT, ...bottomOnly, ...chooseCorner(bottomOnly, 'bottom-right', false) })[0].x > .9, true);

// Power limit: 100 white-channel LEDs at 20 mA plus 1 mA idle each want 2100 mA
const bright = Array.from({ length: 100 }, () => [0, 0, 0, 255]);
assert.equal(limitPower(bright, { ...HARDWARE, limitMa: 3000 }).ma, 2100);
const limited = limitPower(bright, { ...HARDWARE, limitMa: 1100 });
assert.ok(Math.abs(limited.ma - 1100) < 1e-6 && Math.abs(limited.leds[0][3] - 127.5) < 1e-6);
assert.equal(limitPower(bright, { ...HARDWARE, limitMa: 50 }).leds[0][3], 0);
assert.deepEqual(limitPower([[0, 0, 0, 0]], { ...HARDWARE, limitMa: 0 }), { leds: [[0, 0, 0, 0]], ma: 1, scale: 1 });

// Receiver: a fake TV streams in, the panel's event stream must carry it out
const server = spawn(process.execPath, [fileURLToPath(new URL('server.mjs', import.meta.url))],
  { env: { ...process.env, TV_PORT: '18090', UI_PORT: '18091', DEBUG: 'true', WLED_PORT: '18092', WLED_HTTP: '18093' }, stdio: ['ignore', 'pipe', 'inherit'] });
const watchdog = setTimeout(() => { server.kill(); console.error('timed out'); process.exit(1); }, 10000);
try {
  await new Promise(ready => {
    let log = '';
    server.stdout.on('data', d => { log += d; if (log.includes('Afterglow') && log.includes('receiver')) ready(); });
  });
  const events = (await fetch('http://127.0.0.1:18091/events')).body.getReader();
  let seen = '';
  const until = async text => { while (!seen.includes(text)) seen += Buffer.from((await events.read()).value).toString(); };

  const frame = (opcode, text, fin = true) => {
    const body = Buffer.from(text), mask = Buffer.from([1, 2, 3, 4]);
    const head = body.length < 126 ? Buffer.from([0, 0x80 | body.length]) : Buffer.from([0, 0xfe, body.length >> 8, body.length & 255]);
    head[0] = (fin ? 0x80 : 0) | opcode;
    return Buffer.concat([head, mask, body.map((v, i) => v ^ mask[i & 3])]);
  };
  const handshake = extra => `GET / HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n${extra}\r\n`;

  const tv = net.connect(18090, '127.0.0.1');
  tv.write(handshake(''));
  assert.match((await new Promise(r => tv.once('data', r))).toString(), /s3pPLMBiTxaQ9kYGzzhZRbK\+xOo=/);
  await until('"127.0.0.1"');

  const image = 'QUJD'.repeat(100);
  const message = JSON.stringify({ command: 'image', imagedata: image });
  const bytes = Buffer.concat([frame(1, message.slice(0, 200), false), frame(0, message.slice(200))]);
  tv.write(bytes.subarray(0, 90)); // split across TCP packets and WebSocket fragments
  setTimeout(() => tv.write(bytes.subarray(90)), 50);
  await until(image);
  tv.write(frame(1, '{"command":"clear"}'));
  await until('event: clear');
  assert.match(seen, /"kind":"connected"/);
  assert.ok(seen.includes(JSON.stringify(message)), 'debug log carries the full raw message');
  tv.write(frame(1, 'garbage'));
  await until('"kind":"not JSON","raw":"garbage"');

  const page = net.connect(18090, '127.0.0.1');
  page.on('error', () => {});
  const answer = new Promise(r => { page.once('data', () => r('accepted')); page.once('close', () => r('refused')); });
  page.write(handshake('Origin: http://evil.example\r\n'));
  assert.equal(await answer, 'refused');
  seen = '';
  tv.end(); // drops without a WebSocket close, like a TV being switched off
  await until('"sources":[]');

  // Strip output: a fake WLED must get one DRGBW packet, and only from the panel's own page
  const wled = dgram.createSocket('udp4');
  await new Promise(r => wled.bind(18092, '127.0.0.1', r));
  const post = (ip, body, origin) => fetch(`http://127.0.0.1:18091/strip?ip=${ip}`, { method: 'POST', body, headers: origin ? { Origin: origin } : {} }).then(r => r.status);
  const own = 'http://127.0.0.1:18091', pixels = Buffer.from([1, 2, 3, 4, 5, 6, 7, 8]);
  const packet = new Promise(r => wled.once('message', r));
  assert.equal(await post('127.0.0.1', pixels, own), 204);
  assert.deepEqual([...await packet], [3, 2, 1, 2, 3, 4, 5, 6, 7, 8]);
  assert.equal(await post('127.0.0.1', pixels, 'http://evil.example'), 403);
  assert.equal(await post('127.0.0.1', pixels), 403);
  assert.equal(await post('8.8.8.8', pixels, own), 400);
  assert.equal(await post('127.0.0.1', Buffer.alloc(3), own), 400);
  assert.equal(await post('127.0.0.1', Buffer.alloc(368 * 4), own), 413);
  wled.close();

  // Settings copied from WLED: only the strip's own, never the Wi-Fi details in the same file
  const config = { nw: { ins: [{ ssid: 'home' }] }, hw: { led: { total: 110, maxpwr: 3000, ins: [{ pin: [16], order: 1, type: 30 }] } } };
  const fake = http.createServer((q, r) => r.end(q.url === '/json/cfg' ? JSON.stringify(config) : '{}'));
  await new Promise(r => fake.listen(18093, '127.0.0.1', r));
  const copy = () => fetch('http://127.0.0.1:18091/wledcfg?ip=127.0.0.1').then(r => r.json());
  assert.deepEqual(await copy(), { ok: true, strips: 1, pin: 16, type: 30, order: 1, limitMa: 3000 });
  delete config.hw;
  assert.deepEqual(await copy(), { ok: false });
  fake.close(); fake.closeAllConnections();
  console.log('ok');
} finally { clearTimeout(watchdog); server.kill(); }
process.exit(0);
