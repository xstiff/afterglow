// Afterglow for the ESP32-S3: takes screen colours from the TV over UDP, works out the LED
// colours, drives the strip and hosts the panel.
#include <algorithm>
#include <atomic>
#include <string>
#include <vector>

#include "afterglow.h"
#include "cJSON.h"
#include "driver/rmt_tx.h"
#include "esp_app_desc.h"
#include "esp_crt_bundle.h"
#include "esp_event.h"
#include "esp_http_client.h"
#include "esp_http_server.h"
#include "esp_https_ota.h"
#include "esp_log.h"
#include "esp_mac.h"
#include "esp_netif.h"
#include "esp_ota_ops.h"
#include "esp_timer.h"
#include "esp_system.h"
#include "esp_wifi.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "lwip/sockets.h"
#include "nvs_flash.h"

using namespace afterglow;

static const char* TAG = "afterglow";
static const char* VERSION = esp_app_get_description()->version;  // from firmware/version.txt
static const char* UPDATES = "https://xstiff.github.io/afterglow/";
static constexpr uint16_t TV_PORT = 21325, DDP_PORT = 4048;
static constexpr int64_t SOURCE_TIMEOUT_US = 2000000;  // go dark this long after the last data
static constexpr size_t MAX_FRAME = Frame::HEADER + 4 * 255 * 3;
static constexpr size_t MAX_SETTINGS = 4000;
static const char* AP_PASSWORD = "afterglow";  // only guards the setup network; the README lists it

struct Config {
  Layout layout;
  Colour colour;
  Strip strip;
  int pin = -1;  // -1: not chosen yet, nothing is sent
  std::string mode = "tv";           // what lights the strip: tv, light, off, or the id of an add-on
  std::string start = "tv";          // the mode when the power comes on, or "last" for the one before
  std::vector<std::string> addons;  // ids of the add-ons that were added
  Light light;
};

// Everything below is shared between tasks and guarded by `lock`.
static SemaphoreHandle_t lock;
static Config config;
static uint32_t configVersion = 1;
static std::string settingsJson = "{}";  // as the panel sent it
static Rgbw direct[MAX_LEDS];            // LED values sent by the panel, for setup and test patterns
static size_t directCount;
static int64_t directAt = -SOURCE_TIMEOUT_US;
struct Feed {                            // last colours from one sender
  uint8_t data[std::max(MAX_FRAME, MAX_LEDS * 3)];
  size_t size;
  int64_t at = -SOURCE_TIMEOUT_US;
  bool fresh(int64_t t) const { return t - at < SOURCE_TIMEOUT_US; }
  // Counted since the last measure(), and what that found: how well the colours come in.
  uint32_t frames, bytes;
  int64_t gap;
  float fps, kbps, gapMs;
  void arrived(int64_t t, size_t packets) {  // packets: their size with UDP and IP headers
    if (fresh(t)) gap = std::max(gap, t - at);
    at = t;
    frames++;
    bytes += packets;
  }
  void measure(int64_t us) {
    fps = frames * 1e6f / us;
    kbps = bytes * 8e3f / us;
    gapMs = gap / 1000.0f;
    frames = bytes = 0;
    gap = 0;
  }
};
constexpr size_t UDP_HEADERS = 28;
static Feed picture, addon, nothing;              // picture: a Frame. addon: R G B per LED
static uint32_t frameFrom;               // the TV's address

static std::string channelName = "stable", latest;  // where updates come from, and the version found there
static bool autoUpdate = true;
static TaskHandle_t updater;
static std::atomic<const char*> updateState{"waiting"};  // waiting, checking, current, available, installing, restarting, failed
static std::atomic<int> updateProgress{0};

static std::atomic<int> drawnMa{0}, renderFps{0};
static std::atomic<float> delayMs{0};  // from a frame arriving to the LEDs showing it
static std::atomic<bool> outputOk{false};

struct Guard {
  Guard() { xSemaphoreTake(lock, portMAX_DELAY); }
  ~Guard() { xSemaphoreGive(lock); }
};

// ---------------------------------------------------------------- settings

// Colours sent to the board that the strip follows now: those of the add-on that is on, otherwise the
// picture. None in the modes that need no sender. Call with the lock held.
static const Feed& feed(int64_t t) {
  if (config.mode == "off" || config.mode == "light") return nothing;
  return config.mode != "tv" && addon.fresh(t) ? addon : picture;
}

static float number(const cJSON* from, const char* name, float low, float high, float fallback) {
  const cJSON* v = cJSON_GetObjectItemCaseSensitive(from, name);
  return cJSON_IsNumber(v) ? clampf(float(v->valuedouble), low, high) : fallback;
}
static bool flag(const cJSON* from, const char* name, bool fallback) {
  const cJSON* v = cJSON_GetObjectItemCaseSensitive(from, name);
  return cJSON_IsBool(v) ? cJSON_IsTrue(v) : fallback;
}
static std::string text(const cJSON* from, const char* name) {
  const cJSON* v = cJSON_GetObjectItemCaseSensitive(from, name);
  return cJSON_IsString(v) ? v->valuestring : "";
}
// Not the pins wired to flash (26-32), USB (19, 20), or ones that do not exist (22-25).
static bool usablePin(int pin) {
  return (pin >= 0 && pin <= 18) || pin == 21 || (pin >= 33 && pin <= 48);
}

// Reads the panel's settings object. Anything missing or out of range falls back or is clamped.
static bool readConfig(const char* json, Config& out) {
  cJSON* root = cJSON_Parse(json);
  if (!cJSON_IsObject(root)) { cJSON_Delete(root); return false; }
  Config c;
  static const char* sides[] = {"top", "right", "bottom", "left"};
  const cJSON* gaps = cJSON_GetObjectItemCaseSensitive(root, "gaps");
  for (int s = 0; s < 4; s++) {
    c.layout.count[s] = uint16_t(number(root, sides[s], 0, 300, c.layout.count[s]));
    const cJSON* pair = cJSON_GetObjectItemCaseSensitive(gaps, sides[s]);
    for (int i = 0; i < 2; i++) {
      const cJSON* v = cJSON_GetArrayItem(pair, i);
      if (cJSON_IsNumber(v)) c.layout.gap[s][i] = clampf(float(v->valuedouble), 0, 500);
    }
  }
  c.layout.inches = number(root, "inches", 20, 120, c.layout.inches);
  static const char* corners[] = {"top-left", "top-right", "bottom-right", "bottom-left"};
  const std::string corner = text(root, "corner");
  for (int i = 0; i < 4; i++) if (corner == corners[i]) c.layout.corner = Corner(i);
  c.layout.clockwise = flag(root, "clockwise", false);
  c.layout.offset = uint16_t(number(root, "offset", 0, 1199, 0));

  c.colour.brightness = number(root, "brightness", 0, 100, c.colour.brightness);
  c.colour.saturation = number(root, "saturation", 0, 200, c.colour.saturation);
  c.colour.gamma = number(root, "gamma", 1, 3, c.colour.gamma);
  c.colour.smoothing = number(root, "smoothing", 0, 1000, c.colour.smoothing);
  c.colour.blackLevel = number(root, "blackLevel", 0, 255, 0);
  c.colour.gain[0] = number(root, "red", 0, 100, 100);
  c.colour.gain[1] = number(root, "green", 0, 100, 100);
  c.colour.gain[2] = number(root, "blue", 0, 100, 100);
  c.colour.group = uint16_t(number(root, "group", 1, 9, 1));

  const std::string type = text(root, "strip");
  c.strip.white = type.empty() || type == "sk6812-rgbw";
  c.strip.channelMa = type == "ws2815" ? 12 : 20;
  c.strip.volts = type == "ws2815" || type == "ws2811" ? 12 : 5;
  c.strip.limitMa = number(root, "limitMa", 100, 60000, 850);
  const std::string order = text(root, "order");
  for (const char* known : {"GRB", "RGB", "BRG", "RBG", "BGR", "GBR"}) if (order == known) strcpy(c.strip.order, known);
  c.colour.rgbw = c.strip.white && flag(root, "rgbw", true);
  const int pin = int(number(root, "pin", -1, 99, -1));
  c.pin = usablePin(pin) ? pin : -1;
  const cJSON* added = cJSON_GetObjectItemCaseSensitive(root, "addons");
  for (const cJSON* a = added ? added->child : nullptr; a; a = a->next) if (a->string) c.addons.push_back(a->string);
  c.mode = text(root, "mode");
  if (c.mode.empty()) c.mode = text(root, "addon");  // its name in 0.3.0-beta.1
  const auto known = [&](const std::string& m) { return m == "off" || m == "light" || std::find(c.addons.begin(), c.addons.end(), m) != c.addons.end(); };
  if (!known(c.mode)) c.mode = "tv";
  c.start = text(root, "start");
  if (c.start != "last" && !known(c.start)) c.start = "tv";
  const cJSON* light = cJSON_GetObjectItemCaseSensitive(root, "light");
  const std::string effect = text(light, "effect");
  for (int i = 0; i < int(std::size(EFFECTS)); i++) if (effect == EFFECTS[i]) c.light.effect = i;
  c.light.brightness = number(light, "brightness", 0, 100, c.light.brightness);
  c.light.speed = number(light, "speed", 1, 100, c.light.speed);
  const cJSON* colour = cJSON_GetObjectItemCaseSensitive(light, "color");
  for (int k = 0; k < 3; k++) {
    const cJSON* v = cJSON_GetArrayItem(colour, k);
    if (cJSON_IsNumber(v)) c.light.colour[k] = clampf(float(v->valuedouble), 0, 255);
  }
  cJSON_Delete(root);
  out = c;
  return true;
}

static void loadSettings() {
  nvs_handle_t nvs;
  if (nvs_open("afterglow", NVS_READONLY, &nvs) != ESP_OK) return;
  size_t size = 0;
  if (nvs_get_blob(nvs, "settings", nullptr, &size) == ESP_OK && size && size <= MAX_SETTINGS) {
    std::string stored(size, '\0');
    Config c;
    if (nvs_get_blob(nvs, "settings", &stored[0], &size) == ESP_OK && readConfig(stored.c_str(), c)) {
      config = c;
      settingsJson = stored;
    }
  }
  char channel[8] = "";
  size = sizeof channel;
  if (nvs_get_str(nvs, "channel", channel, &size) == ESP_OK && !strcmp(channel, "beta")) channelName = channel;
  uint8_t automatic = 1;
  nvs_get_u8(nvs, "auto", &automatic);
  autoUpdate = automatic;
  nvs_close(nvs);
}

static esp_err_t storeUpdateChoice(const std::string& channel, bool automatic) {
  nvs_handle_t nvs;
  esp_err_t err = nvs_open("afterglow", NVS_READWRITE, &nvs);
  if (err != ESP_OK) return err;
  err = nvs_set_str(nvs, "channel", channel.c_str());
  if (err == ESP_OK) err = nvs_set_u8(nvs, "auto", automatic);
  if (err == ESP_OK) err = nvs_commit(nvs);
  nvs_close(nvs);
  return err;
}

static esp_err_t storeSettings(const std::string& json) {
  nvs_handle_t nvs;
  esp_err_t err = nvs_open("afterglow", NVS_READWRITE, &nvs);
  if (err != ESP_OK) return err;
  err = nvs_set_blob(nvs, "settings", json.data(), json.size());
  if (err == ESP_OK) err = nvs_commit(nvs);
  nvs_close(nvs);
  return err;
}

// ---------------------------------------------------------------- strip

static rmt_channel_handle_t channel;
static rmt_encoder_handle_t encoder;

static void openStrip(int pin) {
  outputOk = false;
  if (channel) {
    rmt_disable(channel);
    rmt_del_channel(channel);
    channel = nullptr;
  }
  if (pin < 0) return;
  rmt_tx_channel_config_t tx = {};
  tx.gpio_num = gpio_num_t(pin);
  tx.clk_src = RMT_CLK_SRC_DEFAULT;
  tx.resolution_hz = 10000000;  // 0.1 us per tick
  tx.mem_block_symbols = 1024;
  tx.trans_queue_depth = 1;
  tx.flags.with_dma = true;
  if (!encoder) {
    // Within tolerance for both SK6812 and WS281x chips
    rmt_bytes_encoder_config_t bits = {};
    bits.bit0.level0 = 1; bits.bit0.duration0 = 3; bits.bit0.level1 = 0; bits.bit0.duration1 = 9;
    bits.bit1.level0 = 1; bits.bit1.duration0 = 7; bits.bit1.level1 = 0; bits.bit1.duration1 = 5;
    bits.flags.msb_first = 1;
    ESP_ERROR_CHECK(rmt_new_bytes_encoder(&bits, &encoder));
  }
  esp_err_t err = rmt_new_tx_channel(&tx, &channel);
  if (err == ESP_OK) err = rmt_enable(channel);
  if (err != ESP_OK) { ESP_LOGE(TAG, "GPIO %d cannot drive the strip: %s", pin, esp_err_to_name(err)); return; }
  outputOk = true;
  ESP_LOGI(TAG, "strip on GPIO %d", pin);
}

static uint8_t shown[MAX_LEDS * 4];  // what the LEDs show right now, R G B W each, for previews. Guarded by `lock`.
static size_t shownCount;
static double usedWh;  // energy the LEDs used since the start. Guarded by `lock`.

static TaskHandle_t renderer;  // woken when new colours arrive

static void render(void*) {
  static Spot spots[MAX_LEDS];
  static Rgb raw[MAX_LEDS];
  static Rgbw target[MAX_LEDS], now[MAX_LEDS], out[MAX_LEDS];
  static uint8_t frameCopy[sizeof Feed::data], wire[MAX_LEDS * 4];
  Config c;
  uint32_t version = 0;
  size_t leds = 0, sent = 0;  // sent: longest output so far, so LEDs beyond a shorter one go dark
  int pin = -1, frames = 0;
  int64_t last = esp_timer_get_time(), second = last;
  double sumMa = 0, sumDelay = 0;
  int64_t shownAt = 0, measured = last;  // shownAt: when the last frame that was drawn came in
  int newFrames = 0;

  while (true) {
    const int64_t t = esp_timer_get_time();
    bool useDirect, useFrame, changed, useAddon = false, useLight = false;
    size_t size = 0;
    int64_t arrivedAt = 0;
    {
      Guard g;
      changed = version != configVersion;
      if (changed) { c = config; version = configVersion; }
      useDirect = t - directAt < SOURCE_TIMEOUT_US;
      const Feed& from = feed(t);
      useFrame = !useDirect && from.fresh(t);
      useLight = !useDirect && config.mode == "light";
      if (useDirect) {
        leds = directCount;
        memcpy(now, direct, leds * sizeof(Rgbw));
      } else if (useFrame) {
        useAddon = &from == &addon;
        size = from.size;
        arrivedAt = from.at;
        memcpy(frameCopy, from.data, size);
      }
    }
    if (changed && c.pin != pin) openStrip(pin = c.pin);

    if (!useDirect) {
      const size_t n = ledSpots(c.layout, spots);
      if (n > leds) memset(now + leds, 0, (n - leds) * sizeof(Rgbw));
      leds = n;
      Frame f;
      const bool lit = useFrame && (useAddon || f.parse(frameCopy, size));
      if (lit) {
        for (size_t i = 0; i < n; i++) {
          if (!useAddon) raw[i] = f.at(spots[i]);
          else for (size_t k = 0; k < 3; k++) raw[i].v[k] = i * 3 + k < size ? frameCopy[i * 3 + k] : 0;
        }
        mapColors(raw, n, c.colour, target);
      } else if (useLight) {
        for (size_t i = 0; i < n; i++) raw[i] = lightColour(c.light, t / 1e6, i, n);
        Colour as = c.colour;  // the chosen colour, with its own brightness
        as.brightness = c.light.brightness; as.saturation = 100; as.blackLevel = 0; as.group = 1;
        mapColors(raw, n, as, target);
      } else {
        memset(target, 0, n * sizeof(Rgbw));
      }
      smooth(now, target, n, (t - last) / 1000.0f, !lit ? 200 : useAddon ? 0 : c.colour.smoothing);  // add-ons do their own, and must stay on the beat
    }
    const double hours = (t - last) / 3.6e9;
    last = t;

    memcpy(out, now, leds * sizeof(Rgbw));
    const double ma = limitPower(out, leds, c.strip);
    sumMa += ma;
    {
      Guard g;
      usedWh += ma / 1000 * c.strip.volts * hours;
      for (size_t i = 0; i < leds * 4; i++) shown[i] = uint8_t(clampf(out[i / 4].v[i % 4], 0, 255) + .5f);
      shownCount = leds;
    }
    if (leds > sent) sent = leds;
    if (leds < sent) memset(out + leds, 0, (sent - leds) * sizeof(Rgbw));
    if (channel && outputOk && sent) {
      const size_t bytes = pack(out, sent, c.strip, wire);
      rmt_transmit_config_t once = {};
      if (rmt_transmit(channel, encoder, wire, bytes, &once) == ESP_OK) rmt_tx_wait_all_done(channel, 100);
    }

    if (arrivedAt && arrivedAt != shownAt) {
      shownAt = arrivedAt;
      sumDelay += esp_timer_get_time() - arrivedAt;
      newFrames++;
    }
    if (t - measured >= 2000000) {
      Guard g;
      picture.measure(t - measured);
      addon.measure(t - measured);
      delayMs = newFrames ? float(sumDelay / newFrames / 1000) : 0;
      sumDelay = newFrames = 0;
      measured = t;
    }
    frames++;
    if (t - second >= 1000000) { renderFps = frames; drawnMa = int(sumMa / frames + .5); frames = 0; sumMa = 0; second = t; }
    // 100 frames a second, and sooner when new colours arrive. The first 2 ms are the quiet time that makes the LEDs latch.
    const int64_t spentMs = (esp_timer_get_time() - t) / 1000;
    vTaskDelay(pdMS_TO_TICKS(2));
    ulTaskNotifyTake(pdTRUE, pdMS_TO_TICKS(std::max<int64_t>(0, 8 - spentMs)));
  }
}

static int listenOn(uint16_t port) {
  const int s = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
  sockaddr_in me = {};
  me.sin_family = AF_INET;
  me.sin_port = htons(port);
  me.sin_addr.s_addr = htonl(INADDR_ANY);
  timeval wait = {.tv_sec = 1, .tv_usec = 0};
  if (s < 0 || bind(s, reinterpret_cast<sockaddr*>(&me), sizeof me) || setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, &wait, sizeof wait)) {
    ESP_LOGE(TAG, "cannot listen on port %u", port);
    vTaskDelete(nullptr);
  }
  return s;
}

static void receiveAddon(void*) {
  static uint8_t data[1500], rgb[MAX_LEDS * 3];
  size_t packets = 0;
  const int s = listenOn(DDP_PORT);
  while (true) {
    const int size = recv(s, data, sizeof data, 0);
    const size_t used = size > 0 ? readDdp(data, size, rgb) : 0;
    if (size > 0) packets += size + UDP_HEADERS;
    if (!used) continue;
    {
      Guard g;
      memcpy(addon.data, rgb, used);
      addon.size = used;
      addon.arrived(esp_timer_get_time(), packets);
    }
    packets = 0;
    xTaskNotifyGive(renderer);
  }
}

static void receiveFrames(void*) {
  static uint8_t data[MAX_FRAME + 1];
  const int s = listenOn(TV_PORT);
  while (true) {
    sockaddr_in from = {};
    socklen_t length = sizeof from;
    const int size = recvfrom(s, data, sizeof data, 0, reinterpret_cast<sockaddr*>(&from), &length);
    Frame f;
    if (size > 0 && size_t(size) <= MAX_FRAME && f.parse(data, size)) {
      {
        Guard g;
        memcpy(picture.data, data, size);
        picture.size = size;
        picture.arrived(esp_timer_get_time(), size + UDP_HEADERS);
        frameFrom = from.sin_addr.s_addr;
      }
      xTaskNotifyGive(renderer);
    }
  }
}

// ---------------------------------------------------------------- Wi-Fi

static esp_netif_t *station, *accessPoint;
static std::atomic<bool> online{false}, apOn{false};
static std::atomic<const char*> wifiProblem{""};  // why the last try failed: "password", "missing" or "other"
static char apName[32];

static void setAccessPoint(bool on) {
  if (apOn == on) return;
  esp_wifi_set_mode(on ? WIFI_MODE_APSTA : WIFI_MODE_STA);
  if (on) {
    wifi_config_t ap = {};
    strcpy(reinterpret_cast<char*>(ap.ap.ssid), apName);
    strcpy(reinterpret_cast<char*>(ap.ap.password), AP_PASSWORD);
    ap.ap.max_connection = 4;
    ap.ap.authmode = WIFI_AUTH_WPA2_PSK;
    ESP_ERROR_CHECK(esp_wifi_set_config(WIFI_IF_AP, &ap));
  }
  apOn = on;
  ESP_LOGI(TAG, "setup network %s %s", apName, on ? "on, open http://192.168.4.1" : "off");
}

static void onNetwork(void*, esp_event_base_t base, int32_t id, void* data) {
  if (base == WIFI_EVENT && id == WIFI_EVENT_STA_DISCONNECTED) {
    if (online) ESP_LOGW(TAG, "Wi-Fi lost");
    online = false;
    switch (static_cast<wifi_event_sta_disconnected_t*>(data)->reason) {
      case WIFI_REASON_ASSOC_LEAVE: break;  // we left on purpose, to change networks
      case WIFI_REASON_AUTH_FAIL:
      case WIFI_REASON_4WAY_HANDSHAKE_TIMEOUT:
      case WIFI_REASON_HANDSHAKE_TIMEOUT:
      case WIFI_REASON_MIC_FAILURE: wifiProblem = "password"; break;
      case WIFI_REASON_NO_AP_FOUND: wifiProblem = "missing"; break;
      default: wifiProblem = "other";
    }
  }
  if (base == IP_EVENT && id == IP_EVENT_STA_GOT_IP) {
    online = true;
    wifiProblem = "";
    ESP_LOGI(TAG, "online, open http://" IPSTR, IP2STR(&static_cast<ip_event_got_ip_t*>(data)->ip_info.ip));
  }
}

static bool hasNetwork() {
  wifi_config_t sta = {};
  return esp_wifi_get_config(WIFI_IF_STA, &sta) == ESP_OK && sta.sta.ssid[0];
}

static void startWifi() {
  ESP_ERROR_CHECK(esp_netif_init());
  ESP_ERROR_CHECK(esp_event_loop_create_default());
  station = esp_netif_create_default_wifi_sta();
  accessPoint = esp_netif_create_default_wifi_ap();
  esp_netif_set_hostname(station, "afterglow");
  const wifi_init_config_t init = WIFI_INIT_CONFIG_DEFAULT();
  ESP_ERROR_CHECK(esp_wifi_init(&init));
  ESP_ERROR_CHECK(esp_event_handler_register(WIFI_EVENT, ESP_EVENT_ANY_ID, onNetwork, nullptr));
  ESP_ERROR_CHECK(esp_event_handler_register(IP_EVENT, IP_EVENT_STA_GOT_IP, onNetwork, nullptr));
  uint8_t mac[6];
  esp_read_mac(mac, ESP_MAC_WIFI_SOFTAP);
  snprintf(apName, sizeof apName, "Afterglow-%02X%02X", mac[4], mac[5]);
  ESP_ERROR_CHECK(esp_wifi_set_mode(WIFI_MODE_STA));
  ESP_ERROR_CHECK(esp_wifi_start());
  esp_wifi_set_ps(WIFI_PS_NONE);  // power saving adds up to 100 ms of delay
}

// Keeps trying the home network, and offers the setup network while there is none.
static std::atomic<bool> unsaved{false};  // settings changed by /api/mode that are not in flash yet

// Sliders in Home Assistant send many changes, so flash is written once they stop.
static void saveLater() {
  static uint32_t before = 0;
  if (!unsaved) return;
  std::string json;
  uint32_t version;
  { Guard g; json = settingsJson; version = configVersion; }
  if (version == before) unsaved = storeSettings(json) != ESP_OK;
  before = version;
}

[[noreturn]] static void watchWifi() {
  int offline = 0, connected = 0, seconds = 0;
  if (hasNetwork()) esp_wifi_connect(); else setAccessPoint(true);
  while (true) {
    vTaskDelay(pdMS_TO_TICKS(1000));
    saveLater();
    // It runs and can be reached, so keep this version. Until then a restart brings the previous one back.
    if (seconds < 20 && (online || apOn) && ++seconds == 20) esp_ota_mark_app_valid_cancel_rollback();
    if (online) {
      offline = 0;
      // Left on while a phone still uses it, and long enough for one to rejoin after a drop.
      wifi_sta_list_t phones = {};
      if (apOn && esp_wifi_ap_get_sta_list(&phones) == ESP_OK && phones.num) connected = 0;
      if (apOn && ++connected > 120) setAccessPoint(false);
      continue;
    }
    connected = 0;
    offline++;
    if (offline == 30) setAccessPoint(true);
    // Each try makes the setup network stutter, so try less often while it is on.
    if (hasNetwork() && offline % (apOn ? 30 : 10) == 0) esp_wifi_connect();
  }
}

// ---------------------------------------------------------------- updates

enum : uint32_t { CHECK = 1, INSTALL = 2 };

static esp_http_client_config_t download(const std::string& url) {
  esp_http_client_config_t c = {};
  c.url = url.c_str();
  c.crt_bundle_attach = esp_crt_bundle_attach;
  c.timeout_ms = 15000;
  c.buffer_size = 2048;
  c.keep_alive_enable = true;
  return c;
}

// The version published in a channel, or empty when that cannot be read.
static std::string publishedVersion(const std::string& channel) {
  const std::string url = UPDATES + channel + "/manifest.json";
  const esp_http_client_config_t c = download(url);
  esp_http_client_handle_t client = esp_http_client_init(&c);
  char body[2048] = "";
  std::string version;
  if (client && esp_http_client_open(client, 0) == ESP_OK && esp_http_client_fetch_headers(client) >= 0 && esp_http_client_get_status_code(client) == 200) {
    const int n = esp_http_client_read_response(client, body, sizeof body - 1);
    cJSON* j = n > 0 ? cJSON_Parse(body) : nullptr;
    version = text(j, "version");
    cJSON_Delete(j);
  }
  if (client) esp_http_client_cleanup(client);
  unsigned parts[4];
  return parseVersion(version.c_str(), parts) ? version : "";
}

static bool install(const std::string& channel, const std::string& version) {
  const std::string url = UPDATES + channel + "/afterglow-" + version + ".bin";
  const esp_http_client_config_t http = download(url);
  esp_https_ota_config_t c = {};
  c.http_config = &http;
  esp_https_ota_handle_t ota = nullptr;
  if (esp_https_ota_begin(&c, &ota) != ESP_OK) return false;
  esp_app_desc_t found;
  bool ok = esp_https_ota_get_img_desc(ota, &found) == ESP_OK && !strcmp(found.project_name, "afterglow") && version == found.version;
  const int size = esp_https_ota_get_image_size(ota);
  esp_err_t err = ESP_FAIL;
  while (ok && (err = esp_https_ota_perform(ota)) == ESP_ERR_HTTPS_OTA_IN_PROGRESS) {
    if (size > 0) updateProgress = int(int64_t(esp_https_ota_get_image_len_read(ota)) * 100 / size);
  }
  if (!ok || err != ESP_OK || !esp_https_ota_is_complete_data_received(ota)) {
    esp_https_ota_abort(ota);
    return false;
  }
  return esp_https_ota_finish(ota) == ESP_OK;  // also checks the image's own checksum
}

// True for a version that was installed before but did not start.
static bool brokeBefore(const std::string& version) {
  const esp_partition_t* bad = esp_ota_get_last_invalid_partition();
  esp_app_desc_t found;
  return bad && esp_ota_get_partition_description(bad, &found) == ESP_OK && version == found.version;
}

static void update(void*) {
  constexpr int MINUTE = 60000;
  int wait = MINUTE;
  while (true) {
    uint32_t asked = 0;
    xTaskNotifyWait(0, UINT32_MAX, &asked, pdMS_TO_TICKS(wait));
    wait = MINUTE;
    if (!online) { if (asked) updateState = "failed"; continue; }
    std::string channel;
    bool automatic, busy;
    {
      Guard g;
      const int64_t t = esp_timer_get_time();
      channel = channelName;
      automatic = autoUpdate;
      busy = t - directAt < SOURCE_TIMEOUT_US || feed(t).fresh(t) || config.mode == "light";
    }
    updateState = "checking";
    const std::string version = publishedVersion(channel);
    { Guard g; latest = version; }
    if (version.empty()) { updateState = "failed"; wait = 10 * MINUTE; continue; }
    if (!newerVersion(version.c_str(), VERSION)) { updateState = "current"; wait = 6 * 60 * MINUTE; continue; }
    updateState = "available";
    wait = 10 * MINUTE;  // soon again, in case the lights are only in use right now
    if (!(asked & INSTALL) && (!automatic || busy || brokeBefore(version))) continue;
    ESP_LOGI(TAG, "installing %s from %s", version.c_str(), channel.c_str());
    updateProgress = 0;
    updateState = "installing";
    if (!install(channel, version)) { ESP_LOGE(TAG, "update failed"); updateState = "failed"; continue; }
    updateState = "restarting";
    vTaskDelay(pdMS_TO_TICKS(1500));  // so the panel can show it
    esp_restart();
  }
}

// ---------------------------------------------------------------- web

extern const uint8_t index_start[] asm("_binary_index_html_gz_start"), index_end[] asm("_binary_index_html_gz_end");
extern const uint8_t leds_start[] asm("_binary_leds_mjs_gz_start"), leds_end[] asm("_binary_leds_mjs_gz_end");
extern const uint8_t addons_start[] asm("_binary_addons_mjs_gz_start"), addons_end[] asm("_binary_addons_mjs_gz_end");
extern const uint8_t icon_start[] asm("_binary_icon_svg_gz_start"), icon_end[] asm("_binary_icon_svg_gz_end");
struct File { const char* type; const uint8_t *start, *end; };
static const File INDEX = {"text/html; charset=utf-8", index_start, index_end};
static const File LEDS = {"text/javascript; charset=utf-8", leds_start, leds_end};
static const File ADDONS = {"text/javascript; charset=utf-8", addons_start, addons_end};
static const File ICON = {"image/svg+xml", icon_start, icon_end};

static esp_err_t sendFile(httpd_req_t* r) {
  const File* f = static_cast<const File*>(r->user_ctx);
  httpd_resp_set_type(r, f->type);
  httpd_resp_set_hdr(r, "Content-Encoding", "gzip");
  httpd_resp_set_hdr(r, "Cache-Control", "no-cache");
  return httpd_resp_send(r, reinterpret_cast<const char*>(f->start), f->end - f->start);
}

static esp_err_t sendJson(httpd_req_t* r, const std::string& json) {
  httpd_resp_set_type(r, "application/json");
  httpd_resp_set_hdr(r, "Cache-Control", "no-store");
  return httpd_resp_send(r, json.data(), json.size());
}
static esp_err_t sendJson(httpd_req_t* r, cJSON* json) {
  char* printed = cJSON_PrintUnformatted(json);
  cJSON_Delete(json);
  if (!printed) return httpd_resp_send_500(r);
  const std::string body = printed;
  cJSON_free(printed);
  return sendJson(r, body);
}

// Only the panel's own page may change things, not other websites open in the same browser.
static bool fromPanel(httpd_req_t* r) {
  char host[80] = "", origin[96] = "";
  httpd_req_get_hdr_value_str(r, "Host", host, sizeof host);
  httpd_req_get_hdr_value_str(r, "Origin", origin, sizeof origin);
  if (host[0] && std::string("http://") + host == origin) return true;
  httpd_resp_send_err(r, HTTPD_403_FORBIDDEN, "Use the Afterglow panel");
  return false;
}

// Reads the whole body, or answers with an error and returns false.
static bool readBody(httpd_req_t* r, std::string& body, size_t most) {
  if (!r->content_len || r->content_len > most) {
    httpd_resp_send_err(r, HTTPD_400_BAD_REQUEST, "Wrong size");
    return false;
  }
  body.resize(r->content_len);
  for (size_t got = 0; got < body.size();) {
    const int n = httpd_req_recv(r, &body[got], body.size() - got);
    if (n <= 0) { httpd_resp_send_err(r, HTTPD_408_REQ_TIMEOUT, "Too slow"); return false; }
    got += n;
  }
  return true;
}
static esp_err_t done(httpd_req_t* r) {
  httpd_resp_set_status(r, "204 No Content");
  return httpd_resp_send(r, nullptr, 0);
}

static esp_err_t getInfo(httpd_req_t* r) {
  cJSON* j = cJSON_CreateObject();
  cJSON_AddStringToObject(j, "version", VERSION);
  uint8_t mac[6] = {};
  char id[18];
  esp_read_mac(mac, ESP_MAC_WIFI_STA);
  snprintf(id, sizeof id, MACSTR, MAC2STR(mac));
  cJSON_AddStringToObject(j, "id", id);
  cJSON_AddNumberToObject(j, "maxLeds", MAX_LEDS);
  cJSON_AddNumberToObject(j, "uptime", double(esp_timer_get_time() / 1000000));
  cJSON_AddNumberToObject(j, "freeMemory", esp_get_free_heap_size());
  cJSON_AddBoolToObject(j, "output", outputOk);
  cJSON_AddNumberToObject(j, "fps", renderFps);
  cJSON_AddNumberToObject(j, "ma", drawnMa);
  cJSON_AddNumberToObject(j, "tvPort", TV_PORT);
  cJSON_AddNumberToObject(j, "ddpPort", DDP_PORT);
  {
    Guard g;
    const int64_t t = esp_timer_get_time();
    cJSON_AddStringToObject(j, "source", t - directAt < SOURCE_TIMEOUT_US ? "panel" : config.mode == "light" || config.mode == "off" ? config.mode.c_str() : !feed(t).fresh(t) ? "none" : &feed(t) == &addon ? "addon" : "tv");
    cJSON_AddBoolToObject(j, "addonSending", addon.fresh(t));
    cJSON_AddNumberToObject(j, "tvFps", picture.fresh(t) ? int(picture.fps + .5f) : 0);
    const Feed& from = feed(t);
    if (from.fresh(t) && from.fps > 0) {  // how the colours come in, over the last two seconds
      const auto tenth = [](double v) { return round(v * 10) / 10; };
      cJSON* s = cJSON_AddObjectToObject(j, "signal");
      cJSON_AddNumberToObject(s, "fps", tenth(from.fps));
      cJSON_AddNumberToObject(s, "frameMs", tenth(1000 / from.fps));
      cJSON_AddNumberToObject(s, "gapMs", tenth(from.gapMs));
      cJSON_AddNumberToObject(s, "kbps", tenth(from.kbps));
      cJSON_AddNumberToObject(s, "delayMs", tenth(delayMs));
    }
    cJSON_AddNumberToObject(j, "watts", round(drawnMa * config.strip.volts / 100.0) / 10);  // average of the last second
    cJSON_AddNumberToObject(j, "wh", round(usedWh * 1000) / 1000);  // since the start
    cJSON_AddStringToObject(j, "mode", config.mode.c_str());
    cJSON* modes = cJSON_AddArrayToObject(j, "modes");
    cJSON_AddItemToArray(modes, cJSON_CreateString("tv"));
    for (const std::string& id : config.addons) cJSON_AddItemToArray(modes, cJSON_CreateString(id.c_str()));
    for (const char* own : {"light", "off"}) cJSON_AddItemToArray(modes, cJSON_CreateString(own));
    cJSON* light = cJSON_AddObjectToObject(j, "light");
    cJSON_AddStringToObject(light, "effect", EFFECTS[config.light.effect]);
    cJSON_AddItemToObject(light, "color", cJSON_CreateFloatArray(config.light.colour, 3));
    cJSON_AddNumberToObject(light, "brightness", config.light.brightness);
    cJSON_AddNumberToObject(light, "speed", config.light.speed);
    cJSON_AddItemToObject(j, "effects", cJSON_CreateStringArray(EFFECTS, std::size(EFFECTS)));
    cJSON_AddNumberToObject(j, "settings", configVersion);  // changes when settings do, so other open panels can catch up
    char address[16] = "";
    if (frameFrom) inet_ntoa_r(frameFrom, address, sizeof address);
    cJSON_AddStringToObject(j, "tv", address);
  }
  cJSON* u = cJSON_AddObjectToObject(j, "update");
  cJSON_AddStringToObject(u, "state", updateState.load());
  cJSON_AddNumberToObject(u, "progress", updateProgress);
  {
    Guard g;
    cJSON_AddStringToObject(u, "channel", channelName.c_str());
    cJSON_AddBoolToObject(u, "auto", autoUpdate);
    cJSON_AddStringToObject(u, "latest", latest.c_str());
  }
  cJSON* w = cJSON_AddObjectToObject(j, "wifi");
  wifi_config_t sta = {};
  esp_wifi_get_config(WIFI_IF_STA, &sta);
  cJSON_AddStringToObject(w, "name", std::string(reinterpret_cast<char*>(sta.sta.ssid), strnlen(reinterpret_cast<char*>(sta.sta.ssid), 32)).c_str());
  cJSON_AddBoolToObject(w, "online", online);
  cJSON_AddBoolToObject(w, "setupNetwork", apOn);
  cJSON_AddStringToObject(w, "setupName", apName);
  cJSON_AddStringToObject(w, "problem", wifiProblem.load());
  if (online) {
    esp_netif_ip_info_t ip;
    char address[16] = "";
    if (esp_netif_get_ip_info(station, &ip) == ESP_OK) esp_ip4addr_ntoa(&ip.ip, address, sizeof address);
    cJSON_AddStringToObject(w, "address", address);
    int rssi = 0;
    if (esp_wifi_sta_get_rssi(&rssi) == ESP_OK) cJSON_AddNumberToObject(w, "signal", std::min(100, std::max(0, 2 * (rssi + 100))));
  }
  return sendJson(r, j);
}

static esp_err_t getSettings(httpd_req_t* r) {
  std::string json;
  { Guard g; json = settingsJson; }
  return sendJson(r, json);
}

static esp_err_t postSettings(httpd_req_t* r) {
  std::string body;
  if (!fromPanel(r) || !readBody(r, body, MAX_SETTINGS)) return ESP_OK;
  Config c;
  if (body.find('\0') != std::string::npos || !readConfig(body.c_str(), c)) return httpd_resp_send_err(r, HTTPD_400_BAD_REQUEST, "Not valid settings");
  bool same;
  { Guard g; same = body == settingsJson; }
  if (!same) {
    if (storeSettings(body) != ESP_OK) return httpd_resp_send_err(r, HTTPD_500_INTERNAL_SERVER_ERROR, "Could not save");
    Guard g;
    config = c;
    settingsJson = body;
    configVersion++;
  }
  return done(r);
}

// Changes the mode, the light or both, and leaves all other settings alone. An empty mode or no light stays as it is.
static bool changeMode(const std::string& mode, const cJSON* light) {
  Guard g;  // from reading to writing, so no other change gets lost
  if (!mode.empty() && mode != "tv" && mode != "off" && mode != "light" && std::find(config.addons.begin(), config.addons.end(), mode) == config.addons.end()) return false;
  cJSON* root = cJSON_Parse(settingsJson.c_str());
  if (!root) return false;
  const auto set = [](cJSON* to, const char* name, cJSON* value) { cJSON_DeleteItemFromObjectCaseSensitive(to, name); cJSON_AddItemToObject(to, name, value); };
  if (!mode.empty()) set(root, "mode", cJSON_CreateString(mode.c_str()));
  if (cJSON_IsObject(light)) {
    cJSON* to = cJSON_GetObjectItemCaseSensitive(root, "light");
    if (!cJSON_IsObject(to)) set(root, "light", to = cJSON_CreateObject());
    for (const char* name : {"color", "brightness", "effect", "speed"})
      if (const cJSON* v = cJSON_GetObjectItemCaseSensitive(light, name)) set(to, name, cJSON_Duplicate(v, true));
  }
  char* printed = cJSON_PrintUnformatted(root);
  Config c;
  const bool ok = printed && strlen(printed) <= MAX_SETTINGS && readConfig(printed, c);
  if (ok && settingsJson != printed) {
    config = c;
    settingsJson = printed;
    configVersion++;
    unsaved = true;
  }
  cJSON_free(printed);
  cJSON_Delete(root);
  return ok;
}

// Goes to the chosen mode when the power comes on. After an update or a fault the board restarts by itself,
// and then keeps the mode it was in: lights that were off must not turn on in the night.
static void startMode() {
  const esp_reset_reason_t why = esp_reset_reason();
  if (why != ESP_RST_POWERON && why != ESP_RST_EXT && why != ESP_RST_BROWNOUT) return;
  if (config.start != "last" && config.start != config.mode) changeMode(std::string(config.start), nullptr);
}

// {"mode": "light", "light": {"color": [255, 0, 0], "brightness": 50, "effect": "solid", "speed": 50}}
static esp_err_t postMode(httpd_req_t* r) {
  std::string body;
  if (!fromPanel(r) || !readBody(r, body, 400)) return ESP_OK;
  cJSON* change = cJSON_Parse(body.c_str());
  const std::string mode = text(change, "mode");
  const cJSON* light = cJSON_GetObjectItemCaseSensitive(change, "light");
  const bool ok = (!mode.empty() || cJSON_IsObject(light)) && changeMode(mode, light);
  cJSON_Delete(change);
  return ok ? done(r) : httpd_resp_send_err(r, HTTPD_400_BAD_REQUEST, "Unknown mode or light");
}

static esp_err_t getLeds(httpd_req_t* r) {
  std::string copy;
  { Guard g; copy.assign(reinterpret_cast<const char*>(shown), shownCount * 4); }
  httpd_resp_set_type(r, "application/octet-stream");
  httpd_resp_set_hdr(r, "Cache-Control", "no-store");
  return httpd_resp_send(r, copy.data(), copy.size());
}

// LED values straight from the panel: R G B W per LED, shown for two seconds. Nothing at all ends that at once.
static esp_err_t postStrip(httpd_req_t* r) {
  std::string body;
  if (!fromPanel(r)) return ESP_OK;
  if (!r->content_len) {
    { Guard g; directAt = -SOURCE_TIMEOUT_US; }
    return done(r);
  }
  if (!readBody(r, body, MAX_LEDS * 4)) return ESP_OK;
  if (body.size() % 4) return httpd_resp_send_err(r, HTTPD_400_BAD_REQUEST, "Wrong size");
  {
    Guard g;
    directCount = body.size() / 4;
    for (size_t i = 0; i < body.size(); i++) direct[i / 4].v[i % 4] = uint8_t(body[i]);
    directAt = esp_timer_get_time();
  }
  return done(r);
}

// The colours being shown, for the preview: a frame as the TV sends it, or "AL", 1, then R G B per LED from an add-on or the light
static esp_err_t getFrame(httpd_req_t* r) {
  std::string copy;
  {
    Guard g;
    const int64_t t = esp_timer_get_time();
    const Feed& from = feed(t);
    if (config.mode == "light") {
      copy = "AL\1";
      const size_t n = config.layout.count[0] + config.layout.count[1] + config.layout.count[2] + config.layout.count[3];
      for (size_t i = 0; i < std::min(n, MAX_LEDS); i++) {
        const Rgb c = lightColour(config.light, t / 1e6, i, n);
        for (float v : c.v) copy += char(uint8_t(clampf(v, 0, 255)));
      }
    } else if (from.fresh(t)) copy.assign(&from == &addon ? "AL\1" : "").append(reinterpret_cast<const char*>(from.data), from.size);
  }
  if (copy.empty()) return done(r);
  httpd_resp_set_type(r, "application/octet-stream");
  httpd_resp_set_hdr(r, "Cache-Control", "no-store");
  return httpd_resp_send(r, copy.data(), copy.size());
}

static esp_err_t getNetworks(httpd_req_t* r) {
  cJSON* list = cJSON_CreateArray();
  if (esp_wifi_scan_start(nullptr, true) == ESP_OK) {
    uint16_t n = 20;
    static wifi_ap_record_t found[20];
    if (esp_wifi_scan_get_ap_records(&n, found) == ESP_OK) {
      std::string seen = "\n";
      for (int i = 0; i < n; i++) {
        const std::string name = reinterpret_cast<char*>(found[i].ssid);
        if (name.empty() || seen.find("\n" + name + "\n") != std::string::npos) continue;
        seen += name + "\n";
        cJSON_AddItemToArray(list, cJSON_CreateString(name.c_str()));
      }
    }
  }
  return sendJson(r, list);
}

static esp_err_t postWifi(httpd_req_t* r) {
  std::string body;
  if (!fromPanel(r) || !readBody(r, body, 512)) return ESP_OK;
  cJSON* j = cJSON_Parse(body.c_str());
  const std::string name = text(j, "name"), password = text(j, "password");
  cJSON_Delete(j);
  if (name.empty() || name.size() > 32 || password.size() > 63 || (!password.empty() && password.size() < 8)) {
    return httpd_resp_send_err(r, HTTPD_400_BAD_REQUEST, "Check the network name and password");
  }
  wifi_config_t sta = {};
  memcpy(sta.sta.ssid, name.data(), name.size());
  memcpy(sta.sta.password, password.data(), password.size());
  sta.sta.scan_method = WIFI_ALL_CHANNEL_SCAN;
  sta.sta.sort_method = WIFI_CONNECT_AP_BY_SIGNAL;
  done(r);
  vTaskDelay(pdMS_TO_TICKS(300));  // let the answer out before the radio changes channel
  esp_wifi_disconnect();
  wifiProblem = "";
  if (esp_wifi_set_config(WIFI_IF_STA, &sta) == ESP_OK) esp_wifi_connect();
  return ESP_OK;
}

// { channel, auto } to change them, and { install: true } to install now. Always checks again.
static esp_err_t postUpdate(httpd_req_t* r) {
  std::string body;
  if (!fromPanel(r) || !readBody(r, body, 256)) return ESP_OK;
  cJSON* j = cJSON_Parse(body.c_str());
  const std::string channel = text(j, "channel");
  const bool automatic = flag(j, "auto", true), now = flag(j, "install", false);
  cJSON_Delete(j);
  if (channel != "stable" && channel != "beta") return httpd_resp_send_err(r, HTTPD_400_BAD_REQUEST, "Unknown channel");
  bool same;
  { Guard g; same = channel == channelName && automatic == autoUpdate; }
  if (!same && storeUpdateChoice(channel, automatic) != ESP_OK) return httpd_resp_send_err(r, HTTPD_500_INTERNAL_SERVER_ERROR, "Could not save");
  { Guard g; channelName = channel; autoUpdate = automatic; }
  xTaskNotify(updater, now ? INSTALL : CHECK, eSetBits);
  return done(r);
}

static void startWeb() {
  httpd_config_t cfg = HTTPD_DEFAULT_CONFIG();
  cfg.max_uri_handlers = 16;
  cfg.stack_size = 8192;
  cfg.lru_purge_enable = true;
  cfg.max_open_sockets = 10;  // a browser keeps up to six open
  httpd_handle_t server;
  ESP_ERROR_CHECK(httpd_start(&server, &cfg));
  const auto on = [&](const char* uri, httpd_method_t method, esp_err_t (*handler)(httpd_req_t*), const File* file = nullptr) {
    httpd_uri_t u = {};
    u.uri = uri; u.method = method; u.handler = handler; u.user_ctx = const_cast<File*>(file);
    ESP_ERROR_CHECK(httpd_register_uri_handler(server, &u));
  };
  on("/", HTTP_GET, sendFile, &INDEX);
  on("/leds.mjs", HTTP_GET, sendFile, &LEDS);
  on("/addons.mjs", HTTP_GET, sendFile, &ADDONS);
  on("/icon.svg", HTTP_GET, sendFile, &ICON);
  on("/api/info", HTTP_GET, getInfo);
  on("/api/settings", HTTP_GET, getSettings);
  on("/api/settings", HTTP_POST, postSettings);
  on("/api/frame", HTTP_GET, getFrame);
  on("/api/leds", HTTP_GET, getLeds);
  on("/api/mode", HTTP_POST, postMode);
  on("/api/networks", HTTP_GET, getNetworks);
  on("/api/wifi", HTTP_POST, postWifi);
  on("/api/update", HTTP_POST, postUpdate);
  on("/strip", HTTP_POST, postStrip);
}

extern "C" void app_main() {
  esp_err_t err = nvs_flash_init();
  if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND) {
    ESP_ERROR_CHECK(nvs_flash_erase());
    err = nvs_flash_init();
  }
  ESP_ERROR_CHECK(err);
  lock = xSemaphoreCreateMutex();
  loadSettings();
  startMode();
  startWifi();
  xTaskCreate(update, "update", 10240, nullptr, 3, &updater);
  startWeb();
  xTaskCreatePinnedToCore(render, "render", 6144, nullptr, 10, &renderer, 1);
  xTaskCreate(receiveFrames, "tv", 4096, nullptr, 8, nullptr);
  xTaskCreate(receiveAddon, "addon", 4096, nullptr, 8, nullptr);
  ESP_LOGI(TAG, "Afterglow %s ready, %u bytes free", VERSION, unsigned(esp_get_free_heap_size()));
  watchWifi();
}
