// Ambilight debug panel. Speaks enough of the WebSocket protocol for the
// HyperTizen TV service to stream to it. No dependencies: node panel/server.mjs
import http from 'node:http';
import os from 'node:os';
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';

const TV_PORT = Number(process.env.TV_PORT || 8090); // open to the LAN, the TV connects here
const UI_PORT = Number(process.env.UI_PORT || 8091); // this computer only
const MAX_MESSAGE = 1 << 20;

const viewers = new Set();
const sources = new Map(); // socket -> address
const sse = (event, data) => `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`;
const publish = (event, data) => {
  const text = sse(event, data);
  // Drop frames for a stalled viewer instead of queueing them.
  for (const res of viewers) if (event !== 'frame' || res.writableLength < MAX_MESSAGE) res.write(text);
};
const status = () => ({ sources: [...sources.values()] });

function lanAddress() {
  const all = Object.values(os.networkInterfaces()).flat().filter(a => a.family === 'IPv4' && !a.internal);
  return (all.find(a => a.address.startsWith('192.168.')) || all[0])?.address;
}

function onMessage(text) {
  let msg;
  try { msg = JSON.parse(text); } catch { return; }
  if (msg?.command === 'image' && typeof msg.imagedata === 'string' && /^[A-Za-z0-9+/=]+$/.test(msg.imagedata)) {
    publish('frame', { image: msg.imagedata });
  } else if (msg?.command === 'clear') publish('clear', {});
}

function sendControl(socket, opcode, payload) {
  // Control frames only, so the payload is always under 126 bytes.
  socket.write(Buffer.concat([Buffer.from([0x80 | opcode, payload.length]), payload]));
}

function readFrames(socket, head) {
  let pending = head, parts = [], size = 0;
  const parse = () => {
    while (pending.length >= 2) {
      const fin = pending[0] & 0x80, opcode = pending[0] & 0x0f, masked = pending[1] & 0x80;
      let length = pending[1] & 0x7f, at = 2;
      if (length === 126) { if (pending.length < 4) return; length = pending.readUInt16BE(2); at = 4; }
      else if (length === 127) { if (pending.length < 10) return; length = Number(pending.readBigUInt64BE(2)); at = 10; }
      if (!masked || size + length > MAX_MESSAGE) return socket.destroy();
      if (pending.length < at + 4 + length) return;
      const mask = pending.subarray(at, at + 4);
      const body = Buffer.from(pending.subarray(at + 4, at + 4 + length));
      for (let i = 0; i < length; i++) body[i] ^= mask[i & 3];
      pending = pending.subarray(at + 4 + length);

      if (opcode === 8) { sendControl(socket, 8, body.subarray(0, 2)); return socket.end(); }
      if (opcode === 9) { sendControl(socket, 10, body.subarray(0, 125)); continue; }
      if (opcode === 10) continue;
      parts.push(body); size += length;
      if (fin) { onMessage(Buffer.concat(parts).toString()); parts = []; size = 0; }
    }
  };
  socket.on('data', chunk => { pending = Buffer.concat([pending, chunk]); parse(); });
  parse();
}

const tv = http.createServer((req, res) => res.writeHead(426).end('WebSocket only'));
tv.on('upgrade', (req, socket, head) => {
  socket.on('error', () => {});
  const key = req.headers['sec-websocket-key'];
  // Browsers send Origin, the TV service does not: keeps web pages from injecting frames.
  if (!key || req.headers.origin) return socket.destroy();
  const accept = createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
  socket.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${accept}\r\n\r\n`);
  sources.set(socket, socket.remoteAddress.replace('::ffff:', ''));
  publish('status', status());
  socket.on('close', () => { sources.delete(socket); publish('status', status()); });
  readFrames(socket, head);
});

const files = { '/': ['index.html', 'text/html'], '/leds.mjs': ['leds.mjs', 'text/javascript'] };
const ui = http.createServer(async (req, res) => {
  if (req.url === '/events') {
    res.writeHead(200, { 'Content-Type': 'text/event-stream', 'Cache-Control': 'no-store' });
    viewers.add(res);
    res.on('close', () => viewers.delete(res));
    res.write(sse('hello', { receiver: `ws://${lanAddress()}:${TV_PORT}` }) + sse('status', status()));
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
ui.listen(UI_PORT, '127.0.0.1', () => console.log(`Panel        http://localhost:${UI_PORT}`));
