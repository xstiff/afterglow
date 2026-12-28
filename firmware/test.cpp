// Runs cases from firmware/test.mjs through afterglow.h. Reads numbers, prints LED values.
#include "afterglow.h"
#include <chrono>
#include <cstdio>
#include <memory>
#include <vector>
using namespace afterglow;

static float num() { float v = 0; if (scanf("%f", &v) != 1) v = 0; return v; }

static bool versionsOk() {
  const char* order[] = {"0.1.9", "0.2.0-beta.2", "0.2.0-beta.10", "0.2.0", "0.2.1-beta.1", "0.10.0", "1.0.0"};
  for (int i = 0; i < 7; i++) for (int j = 0; j < 7; j++) if (newerVersion(order[i], order[j]) != (i > j)) return false;
  for (const char* bad : {"", "9", "9.9", "9.9.9/../x", "9.9.9-beta", "9.9.9-rc.1", "9.9.9 ", "-1.0.0"}) if (newerVersion(bad, "0.0.1")) return false;
  return true;
}

static bool ddpOk() {
  static uint8_t rgb[MAX_LEDS * 3];
  const uint8_t first[] = {0x40, 1, 1, 1, 0, 0, 0, 0, 0, 3, 1, 2, 3}, last[] = {0x41, 1, 1, 1, 0, 0, 0, 3, 0, 3, 4, 5, 6};
  const uint8_t timed[] = {0x51, 1, 1, 1, 0, 0, 0, 0, 0, 3, 0, 0, 0, 0, 7, 8, 9};
  const uint8_t edge[] = {0x41, 1, 1, 1, 0, 0, 7, 6, 0, 3, 9, 9, 9};  // starts at 1798 of 1800
  if (readDdp(first, sizeof first, rgb) != 0 || readDdp(last, sizeof last, rgb) != 6 || rgb[0] != 1 || rgb[5] != 6) return false;
  if (readDdp(timed, sizeof timed, rgb) != 3 || rgb[0] != 7) return false;
  if (readDdp(edge, sizeof edge, rgb) != MAX_LEDS * 3) return false;
  uint8_t bad[13];
  const struct { int at; uint8_t value; } wrong[] = {{0, 0x81}, {0, 0x43}, {3, 250}, {4, 255}, {5, 1}, {8, 1}, {9, 4}};
  for (const auto& w : wrong) { memcpy(bad, last, sizeof bad); bad[w.at] = w.value; if (readDdp(bad, sizeof bad, rgb)) return false; }
  return !readDdp(last, 9, rgb) && !readDdp(timed, 12, rgb) && !readDdp(nullptr, 0, rgb);
}

static bool lightOk() {
  Light l;
  for (l.effect = 0; l.effect < 5; l.effect++) for (float speed : {1.0f, 50.0f, 100.0f}) for (double t = 0; t < 4e6; t = t * 1.7 + .013) for (size_t i = 0; i < 300; i += 7) {
    l.speed = speed;
    const Rgb c = lightColour(l, t, i, 300);
    for (float v : c.v) if (!(v >= -.01f && v <= 255.01f)) return false;
    if (l.effect == 0 && (c.v[0] != 255 || c.v[2] != 100)) return false;
  }
  l.effect = 1; l.speed = 50;
  const Rgb red = lightColour(l, 0, 0, 3), green = lightColour(l, 0, 1, 3), blue = lightColour(l, 0, 2, 3);
  return red.v[0] == 255 && red.v[1] == 0 && green.v[1] > 254 && green.v[0] < 1 && blue.v[2] > 254 && blue.v[1] < 1;
}

int main() {
  if (!lightOk()) { fprintf(stderr, "light patterns are wrong\n"); return 1; }
  if (!ddpOk()) { fprintf(stderr, "add-on colours are read wrong\n"); return 1; }
  if (!versionsOk()) { fprintf(stderr, "version order is wrong\n"); return 1; }
  static Spot spots[MAX_LEDS];
  static Rgb raw[MAX_LEDS];
  static Rgbw target[MAX_LEDS], now[MAX_LEDS];
  int cases = int(num());
  double busy = 0;
  long leds = 0;
  while (cases--) {
    Layout l;
    for (auto& c : l.count) c = uint16_t(num());
    for (auto& g : l.gap) for (float& cm : g) cm = num();
    l.inches = num(); l.corner = Corner(int(num())); l.clockwise = num() != 0; l.offset = uint16_t(num());
    Colour s;
    s.brightness = num(); s.saturation = num(); s.gamma = num(); s.smoothing = num(); s.blackLevel = num();
    for (float& g : s.gain) g = num();
    s.group = uint16_t(num()); s.rgbw = num() != 0;
    Strip strip;
    strip.white = s.rgbw; strip.channelMa = num(); strip.limitMa = num();
    const char* orders[] = {"GRB", "RGB", "BRG", "RBG", "BGR", "GBR"};
    strcpy(strip.order, orders[int(num())]);
    const float dt = num();
    const size_t size = size_t(num());
    std::unique_ptr<uint8_t[]> data(new uint8_t[size]);
    for (size_t i = 0; i < size; i++) data[i] = uint8_t(num());

    Frame f;
    if (!f.parse(data.get(), size)) { puts("bad frame"); continue; }
    const auto began = std::chrono::steady_clock::now();
    const size_t n = ledSpots(l, spots);
    for (size_t i = 0; i < n; i++) raw[i] = f.at(spots[i]);
    mapColors(raw, n, s, target);
    memset(now, 0, sizeof now);
    smooth(now, target, n, dt, s.smoothing);
    const float ma = limitPower(now, n, strip);
    static uint8_t wire[MAX_LEDS * 4];
    const size_t bytes = pack(now, n, strip, wire);
    busy += std::chrono::duration<double, std::micro>(std::chrono::steady_clock::now() - began).count();
    leds += n;
    printf("%zu", n);
    for (size_t i = 0; i < n; i++) for (float v : now[i].v) printf(" %.4f", v);
    printf(" %.3f", ma);
    for (size_t i = 0; i < bytes; i++) printf(" %d", wire[i]);
    puts("");
  }
  fprintf(stderr, "%ld LEDs, %.0f us\n", leds, busy);
}
