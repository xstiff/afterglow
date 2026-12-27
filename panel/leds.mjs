// Colour pipeline shared by the panel and its test. No DOM, no network.
export const DEFAULTS = {
  brightness: 80, saturation: 110, gamma: 2.2, smoothing: 120, blackLevel: 0,
  red: 100, green: 100, blue: 100, group: 1, rgbw: true,
};

// Seen from the front. The strip starts at `corner` and runs `clockwise` or not.
// offset is how many LEDs past that corner the first one sits.
export const LAYOUT = {
  top: 0, right: 0, bottom: 81, left: 0, corner: 'bottom-left', clockwise: false, offset: 0,
};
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
    for (let i = 0; i < layout[side]; i++) {
      const t = (i + .5) / layout[side];
      const along = (side === 'top' || side === 'right') === layout.clockwise ? t : 1 - t;
      const [x, y] = { top: [along, 0], bottom: [along, 1], left: [0, along], right: [1, along] }[side];
      flat.push({ side, x, y, last: i === layout[side] - 1 });
    }
  }
  const n = flat.length;
  return flat.map((_, i) => flat[(i + layout.offset) % n]);
}

export const cornerBefore = (side, clockwise) =>
  Object.keys(FIRST_SIDE).find(corner => sideOrder({ corner, clockwise })[0] === side);

// Guided setup: the stretches of strip between corners, in strip order. `start` is a corner,
// or a side when the strip begins part way along it. That side then comes up again at the end.
export function stretches(start, clockwise) {
  if (start in FIRST_SIDE) return sideOrder({ corner: start, clockwise });
  return [...sideOrder({ corner: cornerBefore(start, clockwise), clockwise }), start];
}

// ponytail: LEDs are spread evenly over a whole side, so a strip that covers only part of a
// side is drawn stretched. Add a start and end position per side if that is ever needed.
export function layoutFromStretches(start, clockwise, counts) {
  const layout = { top: 0, right: 0, bottom: 0, left: 0, clockwise };
  const sides = stretches(start, clockwise);
  sides.forEach((side, i) => { layout[side] += counts[i] ?? 0; });
  layout.corner = cornerBefore(sides[0], clockwise);
  layout.offset = counts[4] ?? 0;
  return layout;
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

// Frame-rate independent smoothing; ms is the time constant.
export function smooth(prev, next, dtMs, ms) {
  if (!prev || ms <= 0) return next;
  const a = 1 - Math.exp(-dtMs / ms);
  return next.map((c, i) => c.map((v, k) => prev[i][k] + (v - prev[i][k]) * a));
}

// How a linear LED value looks on an sRGB-like monitor.
export const toScreen = ([r, g, b, w]) =>
  [r + w, g + w, b + w].map(v => Math.round(255 * (clamp(v) / 255) ** (1 / 2.2)));
