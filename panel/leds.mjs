// Colour pipeline shared by the panel and its test. No DOM, no network.
export const DEFAULTS = {
  brightness: 80, saturation: 110, gamma: 2.2, smoothing: 120, blackLevel: 0,
  red: 100, green: 100, blue: 100, group: 1, rgbw: true,
};

// Seen from the front. The strip starts at `corner` and runs `clockwise` or not.
// offset is how many LEDs past that corner the first one sits.
export const LAYOUT = {
  top: 0, right: 0, bottom: 81, left: 0, corner: 'bottom-left', clockwise: false, offset: 0,
  inches: 55,
  // Bare centimetres at the ends of each side: [left, right] or [top, bottom].
  gaps: { top: [0, 0], right: [0, 0], bottom: [0, 0], left: [0, 0] },
};
// Length in cm of a side of a 16:9 screen
export const sideLength = (side, inches) => inches * 2.54 * (side === 'top' || side === 'bottom' ? 16 : 9) / Math.hypot(16, 9);
// The part of a side the strip covers, as 0-1 from its left or top end
export function covered(side, { gaps, inches }) {
  const [before, after] = gaps[side].map(cm => cm / sideLength(side, inches));
  const from = Math.min(1, before);
  return [from, Math.max(from, 1 - after)];
}
export const MAX_PER_SIDE = 300;

const AROUND = ['top', 'right', 'bottom', 'left'];
const FIRST_SIDE = { 'top-left': 0, 'top-right': 1, 'bottom-right': 2, 'bottom-left': 3 };

// Sides in the order the strip passes them.
export function sideOrder({ corner, clockwise }) {
  const first = FIRST_SIDE[corner];
  return [0, 1, 2, 3].map(i => AROUND[clockwise ? (first + i) % 4 : (first + 3 - i) % 4]);
}

// One { side, x, y, last } per LED in strip order; x and y are 0-1 from the screen's top left.
export function ledPositions(layout) {
  const flat = [];
  for (const side of sideOrder(layout)) {
    const [from, to] = covered(side, layout);
    for (let i = 0; i < layout[side]; i++) {
      const t = (i + .5) / layout[side];
      const along = from + (to - from) * ((side === 'top' || side === 'right') === layout.clockwise ? t : 1 - t);
      const [x, y] = { top: [along, 0], bottom: [along, 1], left: [0, along], right: [1, along] }[side];
      flat.push({ side, x, y, last: i === layout[side] - 1 });
    }
  }
  const n = flat.length;
  return flat.map((_, i) => flat[(i + layout.offset) % n]);
}

export const cornerBefore = (side, clockwise) =>
  Object.keys(FIRST_SIDE).find(corner => sideOrder({ corner, clockwise })[0] === side);

// The start is always a corner. With LEDs on only some sides, the real start is the corner before the
// first side that has any, so that is the one these give back.
export function chooseDirection(layout, corner, clockwise) {
  const first = sideOrder({ corner, clockwise }).find(side => layout[side]);
  return { corner: first ? cornerBefore(first, clockwise) : corner, clockwise, offset: 0 };
}
// Keeps the direction, unless only the other one has LEDs next to that corner.
export function chooseCorner(layout, corner, clockwise) {
  const leads = way => layout[sideOrder({ corner, clockwise: way })[0]] > 0;
  return chooseDirection(layout, corner, !leads(clockwise) && leads(!clockwise) ? !clockwise : clockwise);
}

// ma: current of one fully lit colour channel. wled: the type number WLED uses for it.
export const STRIPS = {
  'sk6812-rgbw': { name: 'SK6812 RGBW, 5 V', white: true, volts: 5, ma: 20, order: 'GRB', wled: 30 },
  ws2812b: { name: 'WS2812B or SK6812 RGB, 5 V', white: false, volts: 5, ma: 20, order: 'GRB', wled: 22 },
  ws2815: { name: 'WS2815, 12 V', white: false, volts: 12, ma: 12, order: 'GRB', wled: 22 },
  ws2811: { name: 'WS2811, 12 V (three LEDs per chip)', white: false, volts: 12, ma: 20, order: 'RGB', wled: 22 },
};
export const ORDERS = ['GRB', 'RGB', 'BRG', 'RBG', 'BGR', 'GBR']; // same numbering as WLED
export const HARDWARE = { strip: 'sk6812-rgbw', pin: null, order: 'GRB', limitMa: 850 };
const IDLE_MA = 1; // each chip draws this even when dark

// Dims everything evenly when the strip would draw more than the limit.
export function limitPower(leds, { strip, limitMa }) {
  const idle = leds.length * IDLE_MA;
  const wanted = leds.reduce((sum, c) => sum + c[0] + c[1] + c[2] + c[3], 0) / 255 * STRIPS[strip].ma;
  const scale = wanted > 0 && idle + wanted > limitMa ? Math.max(0, limitMa - idle) / wanted : 1;
  return { leds: scale < 1 ? leds.map(c => c.map(v => v * scale)) : leds, ma: idle + wanted * scale, scale };
}

const clamp = (v, lo = 0, hi = 255) => Math.min(hi, Math.max(lo, v));

// raw: one [r,g,b] screen colour (0-255) per LED, in strip order.
// Returns [r,g,b,w] linear LED drive values (0-255, not rounded).
export function mapColors(raw, s) {
  const n = raw.length;
  const gains = [s.red, s.green, s.blue];
  return raw.map((_, led) => {
    const start = led - (led % s.group);
    const end = Math.min(n, start + s.group);
    const c = [0, 0, 0];
    for (let i = start; i < end; i++) for (let k = 0; k < 3; k++) c[k] += raw[i][k] / (end - start);

    if (Math.max(...c) <= s.blackLevel) return [0, 0, 0, 0];
    const luma = 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
    const rgb = c.map((v, k) => {
      const saturated = clamp(luma + (v - luma) * s.saturation / 100);
      return clamp(255 * (saturated / 255) ** s.gamma * (s.brightness / 100) * (gains[k] / 100));
    });
    const w = s.rgbw ? Math.min(...rgb) : 0;
    return [rgb[0] - w, rgb[1] - w, rgb[2] - w, w];
  });
}

// Frame-rate independent smoothing; ms is the time constant. Big jumps, such as a cut to another
// scene, go up to four times as fast, so the light is calm without being late.
export function smooth(prev, next, dtMs, ms) {
  if (!prev || ms <= 0) return next;
  return next.map((c, i) => {
    const jump = Math.max(...c.map((v, k) => Math.abs(v - prev[i][k])));
    const a = 1 - Math.exp(-dtMs * (1 + 3 * Math.min(1, jump / 128)) / ms);
    return c.map((v, k) => prev[i][k] + (v - prev[i][k]) * a);
  });
}

// How a linear LED value looks on an sRGB-like monitor.
export const toScreen = ([r, g, b, w]) =>
  [r + w, g + w, b + w].map(v => Math.round(255 * (clamp(v) / 255) ** (1 / 2.2)));
