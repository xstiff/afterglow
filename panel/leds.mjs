// Colour pipeline shared by the panel and its test. No DOM, no network.
export const LED_COUNT = 81;

export const DEFAULTS = {
  brightness: 80, saturation: 110, gamma: 2.2, smoothing: 120, blackLevel: 0,
  red: 100, green: 100, blue: 100, group: 1, offset: 0, reverse: false, rgbw: true,
};

const clamp = (v, lo = 0, hi = 255) => Math.min(hi, Math.max(lo, v));

// raw: [r,g,b] screen colours (0-255), left to right.
// Returns [r,g,b,w] linear LED drive values (0-255, not rounded).
export function mapColors(raw, s) {
  const n = raw.length;
  const gains = [s.red, s.green, s.blue];
  return raw.map((_, led) => {
    let src = (((led - s.offset) % n) + n) % n;
    if (s.reverse) src = n - 1 - src;
    const start = src - (src % s.group);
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
