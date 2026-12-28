<p align="center"><img src="panel/icon.svg" width="112" alt=""></p>
<h1 align="center">Afterglow</h1>
<p align="center">Lights behind your TV that follow the picture, on a single ESP32-S3.<br>No camera, no HDMI box, no server.</p>
<p align="center">
  <a href="https://xstiff.github.io/afterglow/"><b>Install</b></a> ·
  <a href="https://xstiff.github.io/afterglow/guide.html"><b>Wiring guide</b></a> ·
  <a href="https://xstiff.github.io/afterglow/guide.html#help"><b>Troubleshooting</b></a>
</p>

An app on your Samsung TV reads the colours along the edges of the picture and sends them over your home network to an
ESP32-S3, which lights an LED strip behind the TV.

| Part | Status |
|---|---|
| ESP32-S3 firmware with setup, control panel and wireless updates | Works on a real board with a WS2811 strip. SK6812 and the others are not yet tried |
| Samsung TV app | Works on a Samsung S85F (2025), with about 60 colour updates per second. [How to install it](https://xstiff.github.io/afterglow/tv.html). Other models are not yet tried |
| [Home Assistant](https://github.com/xstiff/ha-afterglow) integration with a dashboard card | Tested with a real board on Home Assistant 2026.12. Needs firmware 0.3.0-beta.2 or newer |

## What it does

- **Guided setup** in the browser: strip type, pin, where the strip starts, and the number of LEDs on each side
- **SK6812 RGBW, WS2812B, WS2815 and WS2811** strips
- **A power limit**, so the strip never asks for more than your power supply can give
- **Colour settings** with a live preview: brightness, saturation, smoothing, colour balance and more
- **Add-ons**, such as [LedFx](https://www.ledfx.app) for lights that move with music (in the beta). You can [make your own](docs/ADDONS.md)
- **A normal light** when you want one: any colour, or a pattern such as rainbow or candle (in the beta)
- **[Home Assistant](https://github.com/xstiff/ha-afterglow)**: live preview, modes, light and power use (in the beta)
- **Updates over Wi-Fi**, with a stable and a beta channel
- **Black bars** in films are skipped
- **Stays at home:** the colours go straight from the TV to the board. The board only goes online to look for updates

## Getting started

1. Get the parts from the [shopping list](https://xstiff.github.io/afterglow/guide.html).
2. [Install the firmware](https://xstiff.github.io/afterglow/) from Chrome or Edge, with the board connected by USB.
3. Join the Wi-Fi network `Afterglow-XXXX` (password `afterglow`), open http://192.168.4.1 and choose your home network.
4. [Connect the strip and power supply](https://xstiff.github.io/afterglow/guide.html). It is five wires and one resistor:

<p align="center"><a href="https://xstiff.github.io/afterglow/guide.html"><img src="docs/wiring.svg" width="340" alt="Wiring: V+ and V− of the 5 V supply go to the board and the strip, and pin 2 of the board goes through a 330 Ω resistor to DIN on the strip"></a></p>

> [!WARNING]
> The power supply is connected to 230 V, which can kill. If you have not wired mains before, ask an electrician.

## Home Assistant

The integration has its own repository, [ha-afterglow](https://github.com/xstiff/ha-afterglow). Add it, download **Afterglow**
and restart Home Assistant:

[![Add Afterglow to your Home Assistant](https://my.home-assistant.io/badges/hacs_repository.svg)](https://my.home-assistant.io/redirect/hacs_repository/?owner=xstiff&repository=ha-afterglow&category=integration)

Then add your board:

[![Set up Afterglow in your Home Assistant](https://my.home-assistant.io/badges/config_flow_start.svg)](https://my.home-assistant.io/redirect/config_flow_start/?domain=afterglow)

## Good to know

- Anyone on your home network can open the control panel. There is no login.
- Samsung has no public way to read the picture, so a TV update can stop the TV app from working. Protected video may read
  as black.

## Development

[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) explains how to build and test each part, the format of the colour packets, and
how to publish a version. See [CONTRIBUTING.md](CONTRIBUTING.md) before sending changes.
[DESIGN.md](DESIGN.md) describes how everything looks, and [AGENTS.md](AGENTS.md) is for coding agents.

## Licence

Afterglow is free for **non-commercial use** under the [PolyForm Noncommercial License 1.0.0](LICENSE.md). You may use,
change and share it for hobby projects, study and other non-commercial purposes.

**Commercial use needs permission first.** That includes selling it, selling devices with it installed, and using it in a paid
product or service.

The firmware contains [third-party software](THIRD-PARTY.txt) under its own licences.

Afterglow is an independent project. It is not made or approved by Samsung, Philips or Espressif. Their names and trademarks
belong to them.
