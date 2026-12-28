// Afterglow: ambilight panel. Speaks enough of the WebSocket protocol of the
// HyperTizen TV service for it to stream here. No dependencies: node panel/server.mjs
import dgram from 'node:dgram';
import http from 'node:http';
import { isIPv4 } from 'node:net';
import os from 'node:os';
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';

const TV_PORT = Number(process.env.TV_PORT || 8090); // open to the LAN, the TV connects here
const UI_PORT = Number(process.env.UI_PORT || 8091); // this computer only
const WLED_PORT = Number(process.env.WLED_PORT || 21324); // WLED's UDP realtime port
const WLED_HTTP = Number(process.env.WLED_HTTP || 80);
const WLED_MAX_LEDS = 367; // most that fit in one DRGBW packet
const WLED_TIMEOUT = 2; // seconds without data before WLED goes back to its own effect
const MAX_MESSAGE = 1 << 20;
const DEBUG = process.env.DEBUG === 'true'; // log everything the TV sends

const viewers = new Set();
const sources = new Map(); // socket -> address
const sse = (event, data) => `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`;
const publish = (event, data) => {
  const text = sse(event, data);
  // Drop frames for a stalled viewer instead of queueing them.
  for (const res of viewers) if (event !== 'frame' || res.writableLength < MAX_MESSAGE) res.write(text);
};
// The panel gets the whole message, the terminal only its start.
function debug(from, kind, raw = '') {
  if (!DEBUG) return;
  const time = new Date().toISOString().slice(11, 23);
  publish('log', { time, from, kind, raw });
  const preview = raw.slice(0, 160).replace(/[^\x20-\x7e]/g, '.') + (raw.length > 160 ? '…' : '');
  console.log(time, from, kind, raw ? `${raw.length} chars ${preview}` : '');
}
const status = () => ({ sources: [...sources.values()] });

function lanAddress() {
  const all = Object.values(os.networkInterfaces()).flat().filter(a => a.family === 'IPv4' && !a.internal);
  return (all.find(a => a.address.startsWith('192.168.')) || all[0])?.address;
}

function onMessage(text, from) {
  let msg;
  try { msg = JSON.parse(text); } catch { return debug(from, 'not JSON', text); }
  debug(from, String(msg?.command ?? 'unknown').slice(0, 40), text);
  if (msg?.command === 'image' && typeof msg.imagedata === 'string' && /^[A-Za-z0-9+/=]+$/.test(msg.imagedata)) {
    publish('frame', { image: msg.imagedata });
  } else if (msg?.command === 'clear') publish('clear', {});
}

function sendControl(socket, opcode, payload) {
  // Control frames only, so the payload is always under 126 bytes.
  socket.write(Buffer.concat([Buffer.from([0x80 | opcode, payload.length]), payload]));
}

function readFrames(socket, head, from) {
  let pending = head, parts = [], size = 0;
  const parse = () => {
    while (pending.length >= 2) {
      const fin = pending[0] & 0x80, opcode = pending[0] & 0x0f, masked = pending[1] & 0x80;
      let length = pending[1] & 0x7f, at = 2;
      if (length === 126) { if (pending.length < 4) return; length = pending.readUInt16BE(2); at = 4; }
      else if (length === 127) { if (pending.length < 10) return; length = Number(pending.readBigUInt64BE(2)); at = 10; }
      if (!masked || size + length > MAX_MESSAGE) { debug(from, 'dropped: bad or oversized frame'); return socket.destroy(); }
      if (pending.length < at + 4 + length) return;
      const mask = pending.subarray(at, at + 4);
      const body = Buffer.from(pending.subarray(at + 4, at + 4 + length));
      for (let i = 0; i < length; i++) body[i] ^= mask[i & 3];
      pending = pending.subarray(at + 4 + length);

      if (opcode === 8) { sendControl(socket, 8, body.subarray(0, 2)); return socket.end(); }
      if (opcode === 9) { sendControl(socket, 10, body.subarray(0, 125)); continue; }
      if (opcode === 10) continue;
      parts.push(body); size += length;
      if (fin) { onMessage(Buffer.concat(parts).toString(), from); parts = []; size = 0; }
    }
  };
  socket.on('data', chunk => { pending = Buffer.concat([pending, chunk]); parse(); });
  parse();
}

const tv = http.createServer((req, res) => res.writeHead(426).end('WebSocket only'));
tv.on('upgrade', (req, socket, head) => {
  socket.on('error', () => {});
  const from = socket.remoteAddress?.replace('::ffff:', '') ?? 'unknown';
  const key = req.headers['sec-websocket-key'];
  // Browsers send Origin, the TV service does not: keeps web pages from injecting frames.
  if (!key || req.headers.origin) { debug(from, 'refused', JSON.stringify(req.headers)); return socket.destroy(); }
  const accept = createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
  socket.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${accept}\r\n\r\n`);
  sources.set(socket, from);
  debug(from, 'connected', JSON.stringify(req.headers));
  publish('status', status());
  socket.on('end', () => socket.end()); // HTTP sockets stay half open otherwise
  socket.setKeepAlive(true, 10000); // notice a TV that lost power
  socket.on('close', () => { sources.delete(socket); publish('status', status()); debug(from, 'disconnected'); });
  readFrames(socket, head, from);
});

// --- Sending to WLED ---
const udp = dgram.createSocket('udp4');
udp.on('error', error => console.error('WLED send failed:', error.message));
const isLocalAddress = ip => isIPv4(ip) && /^(127|10|192\.168|172\.(1[6-9]|2\d|3[01]))\./.test(ip);

async function sendToStrip(req, res, ip) {
  const chunks = [];
  let size = 0;
  for await (const chunk of req) {
    size += chunk.length;
    if (size > WLED_MAX_LEDS * 4) return res.writeHead(413).end();
    chunks.push(chunk);
  }
  if (!size || size % 4) return res.writeHead(400).end();
  // DRGBW: protocol 3, timeout, then R G B W per LED
  udp.send(Buffer.concat([Buffer.from([3, WLED_TIMEOUT]), ...chunks]), WLED_PORT, ip, error => res.writeHead(error ? 502 : 204).end());
}

const askWled = async (ip, path) =>
  (await fetch(`http://${ip}:${WLED_HTTP}${path}`, { signal: AbortSignal.timeout(2500), redirect: 'error' })).json();
const sendJson = (res, data) =>
  res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' }).end(JSON.stringify(data));

// The strip settings from WLED's configuration, and nothing else from it
async function wledConfig(res, ip) {
  let found = { ok: false };
  try {
    const { led } = (await askWled(ip, '/json/cfg')).hw;
    const [first] = led.ins;
    found = {
      ok: true, strips: led.ins.length, pin: Number(first.pin[0]), type: Number(first.type),
      order: Number(first.order) & 15, limitMa: Number(led.maxpwr) || Number(first.maxpwr) || null, // the high bits only swap white
    };
  } catch { /* offline, or its settings are locked with a PIN */ }
  sendJson(res, found);
}

async function wledInfo(res, ip) {
  let info = { online: false };
  try {
    const r = await askWled(ip, '/json/info');
    info = { online: true, version: String(r.ver ?? 'unknown').slice(0, 30), signal: Number(r.wifi?.signal) || null, leds: Number(r.leds?.count) || 0, live: r.live === true, white: typeof r.leds?.rgbw === 'boolean' ? r.leds.rgbw : undefined };
  } catch { /* reported as offline */ }
  sendJson(res, info);
}

const hosts = [`localhost:${UI_PORT}`, `127.0.0.1:${UI_PORT}`];
const files = { '/': ['index.html', 'text/html'], '/leds.mjs': ['leds.mjs', 'text/javascript'], '/addons.mjs': ['addons.mjs', 'text/javascript'], '/icon.svg': ['icon.svg', 'image/svg+xml'] };
const ui = http.createServer(async (req, res) => {
  // Only this page may use the server, not other websites open in the browser.
  const origin = req.headers.origin;
  if (!hosts.includes(req.headers.host) || (origin && !hosts.some(h => origin === `http://${h}`))) return res.writeHead(403).end();
  const url = new URL(req.url, 'http://localhost');
  if (['/strip', '/wled', '/wledcfg'].includes(url.pathname)) {
    const ip = url.searchParams.get('ip') ?? '';
    if (!isLocalAddress(ip)) return res.writeHead(400).end();
    if (url.pathname === '/wled') return wledInfo(res, ip);
    if (url.pathname === '/wledcfg') return wledConfig(res, ip);
    if (req.method !== 'POST' || !origin) return res.writeHead(403).end();
    return sendToStrip(req, res, ip).catch(() => res.destroy());
  }
  if (req.url === '/events') {
    res.writeHead(200, { 'Content-Type': 'text/event-stream', 'Cache-Control': 'no-store' });
    viewers.add(res);
    res.on('close', () => viewers.delete(res));
    res.write(sse('hello', { debug: DEBUG, receiver: `ws://${lanAddress()}:${TV_PORT}` }) + sse('status', status()));
    return;
  }
  const file = files[req.url];
  if (!file) return res.writeHead(404).end();
  try {
    const body = await readFile(new URL(file[0], import.meta.url));
    res.writeHead(200, { 'Content-Type': `${file[1]}; charset=utf-8`, 'Cache-Control': 'no-store' }).end(body);
  } catch { res.writeHead(500).end(); }
});

tv.listen(TV_PORT, '0.0.0.0', () => console.log(`TV receiver  ws://${lanAddress()}:${TV_PORT}`));
ui.listen(UI_PORT, '127.0.0.1', () => console.log(`Afterglow    http://localhost:${UI_PORT}`));
