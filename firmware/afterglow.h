// Afterglow colour calculation for the ESP32. Plain C++ with no Arduino or WLED code and no heap
// use, so it can be tested on a computer. It must give the same results as panel/leds.mjs;
// firmware/test.mjs checks that.
#pragma once
#include <math.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>

namespace afterglow {

constexpr size_t MAX_LEDS = 600;

enum Side : uint8_t { TOP, RIGHT, BOTTOM, LEFT };
enum Corner : uint8_t { TOP_LEFT, TOP_RIGHT, BOTTOM_RIGHT, BOTTOM_LEFT };

struct Layout {  // seen from the front
  uint16_t count[4] = {0, 0, 81, 0};  // by Side
  float gap[4][2] = {};               // bare cm at the left or top end, then at the right or bottom end
  float inches = 55;
  Corner corner = BOTTOM_LEFT;
  bool clockwise = false;
  uint16_t offset = 0;                // LEDs between that corner and the first one
};

struct Colour {
  float brightness = 80, saturation = 110, gamma = 2.2f, smoothing = 120, blackLevel = 0;
  float gain[3] = {100, 100, 100};
  uint16_t group = 1;
  bool rgbw = true;
};

struct Spot { Side side; float along; };  // along: 0-1 from the side's left or top end
struct Rgb { float v[3]; };
struct Rgbw { float v[4]; };

struct Strip {
  uint8_t pin = 0;
  bool white = true;        // has a white LED, sent after the other three
  char order[4] = "GRB";    // order the chip expects its colours in
  float channelMa = 20;     // current of one fully lit colour channel
  float limitMa = 850;      // most the whole strip may draw
  float volts = 5;
};

inline float clampf(float v, float lo, float hi) { return v < lo ? lo : v > hi ? hi : v; }

// Fills one spot per LED in strip order. Returns the LED count, or 0 if the layout does not fit.
inline size_t ledSpots(const Layout& l, Spot* out) {
  const size_t total = size_t(l.count[0]) + l.count[1] + l.count[2] + l.count[3];
  if (!total || total > MAX_LEDS) return 0;
  size_t n = 0;
  for (int s = 0; s < 4; s++) {
    const Side side = Side((l.clockwise ? l.corner + s : l.corner + 3 - s) % 4);
    const bool flat = side == TOP || side == BOTTOM;
    const float length = l.inches * 2.54f * (flat ? 16 : 9) / sqrtf(16 * 16 + 9 * 9);
    const float from = fminf(1, l.gap[side][0] / length);
    const float to = fmaxf(from, 1 - l.gap[side][1] / length);
    const bool forward = (side == TOP || side == RIGHT) == l.clockwise;
    for (int i = 0; i < l.count[side]; i++, n++) {
      const float t = (i + .5f) / l.count[side];
      out[(n + total - l.offset % total) % total] = {side, from + (to - from) * (forward ? t : 1 - t)};
    }
  }
  return total;
}

// A frame from the TV app: "AG", version 1, the number of samples on the top, right, bottom and
// left edge (one byte each), then R G B per sample in that order. Top and bottom run left to
// right, left and right run top to bottom. The data must outlive the frame.
struct Frame {
  static constexpr size_t HEADER = 7;
  uint8_t count[4] = {};
  const uint8_t* edge[4] = {};

  bool parse(const uint8_t* data, size_t size) {
    if (!data || size < HEADER || data[0] != 'A' || data[1] != 'G' || data[2] != 1) return false;
    const size_t samples = size_t(data[3]) + data[4] + data[5] + data[6];
    if (!samples || size != HEADER + samples * 3) return false;
    const uint8_t* next = data + HEADER;
    for (int s = 0; s < 4; s++) { count[s] = data[3 + s]; edge[s] = next; next += count[s] * 3; }
    return true;
  }

  // Colour at a spot, blended between the two nearest samples. Edges without samples are black.
  Rgb at(const Spot& p) const {
    Rgb c = {};
    const int n = count[p.side];
    if (!n) return c;
    const float x = clampf(p.along * n - .5f, 0, n - 1);
    const int i = int(x), j = i + 1 < n ? i + 1 : i;
    for (int k = 0; k < 3; k++) c.v[k] = edge[p.side][i * 3 + k] * (1 - (x - i)) + edge[p.side][j * 3 + k] * (x - i);
    return c;
  }
};

// A DDP packet (http://www.3waylabs.com/ddp/): how add-ons such as LedFx send one R G B per LED, in
// strip order. Long strips take several packets. Copies the colours into rgb, which holds MAX_LEDS * 3
// bytes, and returns the bytes in the frame when this packet completes one, otherwise 0.
inline size_t readDdp(const uint8_t* p, size_t size, uint8_t* rgb) {
  if (!p || size < 10 || (p[0] & 0xC0) != 0x40 || (p[0] & 0x06)) return 0;  // version 1, and not a question or an answer
  if (p[3] != 1 && p[3] != 255) return 0;  // 1 is the LEDs, 255 is everyone; others are for settings
  const size_t header = p[0] & 0x10 ? 14 : 10;  // with a time code
  const size_t at = size_t(p[4]) << 24 | size_t(p[5]) << 16 | size_t(p[6]) << 8 | p[7], length = size_t(p[8]) << 8 | p[9];
  if (size < header || length > size - header || at > MAX_LEDS * 3) return 0;
  const size_t room = MAX_LEDS * 3 - at, used = length < room ? length : room;
  memcpy(rgb + at, p + header, used);
  return p[0] & 0x01 ? at + used : 0;
}

// Light mode: a colour or pattern the board makes by itself.
constexpr const char* EFFECTS[] = {"solid", "rainbow", "breathing", "wave", "candle"};
struct Light {
  int effect = 0;                       // index in EFFECTS
  float colour[3] = {255, 180, 100};    // not used by rainbow
  float brightness = 60, speed = 50;    // 0-100, 1-100
};

// The colour of LED i of n at t seconds
inline Rgb lightColour(const Light& l, double t, size_t i, size_t n) {
  const double pos = n ? double(i) / n : 0, turn = t * l.speed / 50, tau = 6.283185307179586;
  Rgb c;
  if (l.effect == 1) {
    const double hue = fmod(pos + turn * .1, 1) * 6;
    for (int k = 0; k < 3; k++) c.v[k] = 255 * clampf(float(fabs(fmod(hue + (k == 0 ? 0 : k == 1 ? 4 : 2), 6) - 3) - 1), 0, 1);
    return c;
  }
  double level = 1;
  if (l.effect == 2) level = .1 + .45 * (1 - cos(tau * fmod(turn * .2, 1)));
  if (l.effect == 3) level = .1 + .45 * (1 + cos(tau * fmod(pos * 2 - turn * .25, 1)));
  if (l.effect == 4) level = .7 + .1 * sin(tau * fmod(turn * 1.3 + i * .37, 1)) + .1 * sin(tau * fmod(turn * 2.9 + i * .71, 1)) + .1 * sin(tau * fmod(turn * .7, 1));
  for (int k = 0; k < 3; k++) c.v[k] = l.colour[k] * float(level);
  return c;
}

// raw: one screen colour (0-255) per LED. out: linear LED drive values (0-255).
inline void mapColors(const Rgb* raw, size_t n, const Colour& s, Rgbw* out) {
  const size_t group = s.group ? s.group : 1;
  for (size_t start = 0; start < n; start += group) {
    const size_t end = start + group < n ? start + group : n;
    float c[3] = {};
    for (size_t i = start; i < end; i++) for (int k = 0; k < 3; k++) c[k] += raw[i].v[k] / (end - start);

    Rgbw led = {};
    if (fmaxf(c[0], fmaxf(c[1], c[2])) > s.blackLevel) {
      const float luma = .2126f * c[0] + .7152f * c[1] + .0722f * c[2];
      for (int k = 0; k < 3; k++) {
        const float v = clampf(luma + (c[k] - luma) * s.saturation / 100, 0, 255);
        led.v[k] = clampf(255 * powf(v / 255, s.gamma) * (s.brightness / 100) * (s.gain[k] / 100), 0, 255);
      }
      if (s.rgbw) {
        led.v[3] = fminf(led.v[0], fminf(led.v[1], led.v[2]));
        for (int k = 0; k < 3; k++) led.v[k] -= led.v[3];
      }
    }
    for (size_t i = start; i < end; i++) out[i] = led;
  }
}

// Moves now towards target. ms is the time constant, so the speed does not depend on frame rate. Big
// jumps, such as a cut to another scene, go up to four times as fast, so the light is calm without being late.
inline void smooth(Rgbw* now, const Rgbw* target, size_t n, float dtMs, float ms) {
  for (size_t i = 0; i < n; i++) {
    float jump = 0;
    for (int k = 0; k < 4; k++) jump = fmaxf(jump, fabsf(target[i].v[k] - now[i].v[k]));
    const float a = ms <= 0 ? 1 : 1 - expf(-dtMs * (1 + 3 * fminf(1, jump / 128)) / ms);
    for (int k = 0; k < 4; k++) now[i].v[k] += (target[i].v[k] - now[i].v[k]) * a;
  }
}

// Dims all LEDs evenly when they would draw more than the limit. Returns the current in mA.
inline float limitPower(Rgbw* leds, size_t n, const Strip& strip) {
  const float idle = n * 1.0f;  // each chip draws about 1 mA even when dark
  float wanted = 0;
  for (size_t i = 0; i < n; i++) for (float v : leds[i].v) wanted += v;
  wanted *= strip.channelMa / 255;
  if (wanted <= 0 || idle + wanted <= strip.limitMa) return idle + wanted;
  const float scale = fmaxf(0, strip.limitMa - idle) / wanted;
  for (size_t i = 0; i < n; i++) for (float& v : leds[i].v) v *= scale;
  return idle + wanted * scale;
}

// Bytes to send down the data wire. out needs 4 bytes per LED, 3 without white. Returns the size.
inline size_t pack(const Rgbw* leds, size_t n, const Strip& strip, uint8_t* out) {
  uint8_t* next = out;
  for (size_t i = 0; i < n; i++) {
    for (int k = 0; k < 3; k++) *next++ = uint8_t(clampf(leds[i].v[strip.order[k] == 'R' ? 0 : strip.order[k] == 'G' ? 1 : 2], 0, 255) + .5f);
    if (strip.white) *next++ = uint8_t(clampf(leds[i].v[3], 0, 255) + .5f);
  }
  return next - out;
}

// Versions are 1.2.3 or 1.2.3-beta.4. A beta comes before the release with the same number.
inline bool parseVersion(const char* text, unsigned (&v)[4]) {
  char again[48];
  v[3] = ~0u;
  const int n = sscanf(text, "%u.%u.%u-beta.%u", &v[0], &v[1], &v[2], &v[3]);
  if (n < 3) return false;
  if (n == 4) snprintf(again, sizeof again, "%u.%u.%u-beta.%u", v[0], v[1], v[2], v[3]);
  else snprintf(again, sizeof again, "%u.%u.%u", v[0], v[1], v[2]);
  return !strcmp(text, again);  // it ends up in a web address, so nothing else may follow
}
inline bool newerVersion(const char* candidate, const char* current) {
  unsigned a[4], b[4];
  if (!parseVersion(candidate, a) || !parseVersion(current, b)) return false;
  for (int i = 0; i < 4; i++) if (a[i] != b[i]) return a[i] > b[i];
  return false;
}

}  // namespace afterglow
