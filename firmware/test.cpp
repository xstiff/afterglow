// Runs cases from firmware/test.mjs through afterglow.h. Reads numbers, prints LED values.
#include "afterglow.h"
#include <chrono>
#include <cstdio>
#include <memory>
#include <vector>
using namespace afterglow;

static float num() { float v = 0; if (scanf("%f", &v) != 1) v = 0; return v; }

int main() {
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
