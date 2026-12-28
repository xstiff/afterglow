# Afterglow, for coding agents

## What this is

Lights behind a Samsung TV that follow the picture. An app on the TV reads the colours along the edges of the screen and sends them
over the home network to an ESP32-S3, which drives the LED strip and hosts its own control panel. No WLED or server is needed.

What lights the strip is one **mode**: `tv`, an add-on such as `ledfx` (music), `light` (a colour or pattern), or `off`.

| Folder | What |
|---|---|
| `firmware/` | ESP32-S3 program, C++ with ESP-IDF 5.5. `afterglow.h` is the colour maths, `main/main.cpp` the rest |
| `panel/` | Control panel. Plain HTML and JavaScript, no build step. The firmware contains a copy |
| `tv/` | Samsung TV app: a C# service and a settings screen |
| `site/` | Install page, wiring guide and the publish script |
| `docs/` | [DEVELOPMENT.md](docs/DEVELOPMENT.md) and [ADDONS.md](docs/ADDONS.md) |

The Home Assistant integration is in [ha-afterglow](https://github.com/xstiff/ha-afterglow). [DESIGN.md](DESIGN.md) has the rules for anything people see.

## Install it for someone

1. **Board:** an ESP32-S3 with at least 8 MB of flash, connected by USB. The person opens https://xstiff.github.io/afterglow/ in Chrome or
   Edge and presses Install. From source instead:

       cd firmware && . ~/esp/esp-idf/export.sh && idf.py -p <port> flash

   `flash` is for a new board. To update one and keep its settings, use `app-flash`.
2. **Wi-Fi:** join `Afterglow-XXXX` (password `afterglow`), open http://192.168.4.1 and choose the home network. The person types their own
   Wi-Fi password.
3. **Wiring:** follow https://xstiff.github.io/afterglow/guide.html. The power supply is connected to 230 V. Never tell someone to work on it
   while it is plugged in, and send them to an electrician if they are not sure.
4. **Setup:** open the board's address. The guided setup asks for the strip type, pin, start and number of LEDs. Set the power limit to
   what the power supply can give, never higher.
5. **TV app:** follow https://xstiff.github.io/afterglow/tv.html. The person signs in to Samsung themselves. It works on a Samsung S85F (2025), and most likely on any Samsung TV from 2022 or newer.
6. **Home Assistant, if wanted:** follow the README of ha-afterglow.

Check: `curl http://<board>/api/info` shows `mode`, `source` and `version`. In mode `light` the strip must light up.

## Test

    node panel/test.mjs
    node firmware/test.mjs
    dotnet run --project tv/test

Tests do not cover how the panel looks. Open it on a real board at 1280 px and 375 px, and use what you changed.

## Rules

- The colour maths exists in `panel/leds.mjs` and `firmware/afterglow.h`. Change both; the firmware test compares them.
- Copy no code from WLED, HyperTizen or other projects whose licence does not allow it here.
- The repository is public. No home addresses, Wi-Fi names, passwords, e-mail addresses or real names. Use `192.168.1.x` in examples.
- `POST` requests to the board need an `Origin` header with the board's own address.
- Trying things on a board changes someone's lights. Read `/api/settings` first and put everything back.
- Ask before you commit, publish or erase a board. `site/publish.sh` publishes: boards with automatic updates install a new version by themselves.
- To publish, raise `firmware/version.txt` first: `1.2.3-beta.4` goes to beta, `1.2.3` to everyone.
- The licence allows non-commercial use only.
