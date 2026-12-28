<p align="center">
  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/img/hero.png">
    <img src="docs/img/hero.webp" width="100%" alt="A TV showing a sunset, northern lights, a neon grid, fire and space. The wall behind it glows in the same colours.">
  </picture>
</p>

<h1 align="center">Your TV picture, all over the wall</h1>

<p align="center">
  <b>No camera. No HDMI box. No cloud. No subscription.</b><br>
  One small board, one LED strip and an app on your Samsung TV.
</p>

<p align="center">
  <a href="https://github.com/xstiff/afterglow/releases"><img src="https://img.shields.io/github/v/release/xstiff/afterglow?include_prereleases&label=newest&color=5e6ad2" alt="Newest version"></a>
  <img src="https://img.shields.io/badge/board-ESP32--S3-ff4d6d" alt="Board: ESP32-S3">
  <img src="https://img.shields.io/badge/cloud-none-27a644" alt="Cloud: none">
  <a href="#licence"><img src="https://img.shields.io/badge/free-non--commercial%20use-ffb13d" alt="Free for non-commercial use"></a>
</p>

<h3 align="center">
  <a href="https://xstiff.github.io/afterglow/">⚡ Install</a> &nbsp;·&nbsp;
  <a href="https://xstiff.github.io/afterglow/guide.html">🔌 Wiring</a> &nbsp;·&nbsp;
  <a href="https://xstiff.github.io/afterglow/tv.html">📺 TV app</a> &nbsp;·&nbsp;
  <a href="#afterglow-or-hue-govee-or-yeelight">🥊 Compare</a>
</h3>

<div align="center">

| ⚡ 60 | ⏱️ 0.11 s | ☁️ 0 | 💸 0 |
|:---:|:---:|:---:|:---:|
| colour updates a second | from picture to light | cloud services | monthly fees |

</div>

<sub>Speed measured on a Samsung S85F. Each update brings part of the edge, so a strip along the bottom is completely new about 20 times a second. <a href="#how-fast-is-it">More about the speed</a></sub>

## How it works

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/img/how.png">
  <img src="docs/img/how.webp" width="100%" alt="The TV app reads the edges of the picture, sends the colours over your home Wi-Fi to an ESP32-S3, and the LED strip lights up.">
</picture>

The colours go **straight from the TV to the board**. They never leave your home.

## One strip, three moods

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/img/modes.png">
  <img src="docs/img/modes.webp" width="100%" alt="Three modes: follow the TV, follow the music, or just a light in any colour or pattern.">
</picture>

- 🎬 **Skips black bars** in films, so the light does not go dark at the edges
- 🎛️ **A control panel in your browser**, with a live preview and guided setup. No phone app
- 🏠 **[Home Assistant](https://github.com/xstiff/ha-afterglow)**: live preview, modes, light and estimated power use
- 🌈 **Test pictures on the TV**, so you see at once whether it works
- 🔋 **A power limit**, so the strip never asks for more than your power supply can give
- 🔄 **Updates over Wi-Fi**, when you want them. Stable or beta, automatic or not
- 🧩 **[Add-ons](docs/ADDONS.md)**, such as [LedFx](https://www.ledfx.app) for music. You can make your own

## Afterglow, or Hue, Govee or Yeelight?

|  | **Afterglow** | **Philips Hue** | **Govee** | **Yeelight** |
|---|---|---|---|---|
| **Sees the picture with** | App on the TV | HDMI box, or app on the TV | Camera, or HDMI box | App on the TV |
| **Netflix and other apps on the TV** | ✅ Unless the app protects its picture | TV app: yes<br>HDMI box: no | Camera: yes<br>HDMI box: no | Yes, says Yeelight |
| **Fooled by lamps and daylight** | ✅ No | No | Camera: yes<br>HDMI box: no | No |
| **HDMI limits** | ✅ Nothing is plugged in | Box: 4 inputs, up to 4K 120 Hz or 8K 60 Hz | Box: 4 inputs, up to 4K 144 Hz | Nothing is plugged in |
| **Also needs** | An ESP32-S3 and a power supply | Hue Bridge and Hue lights | Nothing, it is a kit | Certain Yeelight lights |
| **Price of the syncing** | ✅ Free | TV app $129.99 or $2.99 a month<br>8K box about $350 | Camera kit from about $180<br>HDMI kit about $240 to $280 | App announced as free<br>Samsung kit about $64 to $92 |
| **Setup without a phone app** | ✅ In the browser | Hue app | Govee app | Yeelight app |
| **Works without the maker's cloud** | ✅ Always | Lights, through the Bridge | Only some models | Lights, after you turn on LAN Control |
| **Updates** | ✅ In the browser. Stable or beta, automatic or not | In the Hue app, automatic or not | In the Govee app | In the Yeelight app |
| **Home Assistant** | ✅ With live preview and modes | Lights and scenes | Basic control, some models | Lights, after you turn on LAN Control |
| **You can read and change the code** | ✅ | No | No | No |
| **Works with** | ✅ Samsung S85F (2025). Most likely works on any Samsung TV from 2022 or newer | HDMI box: any TV with HDMI<br>App: certain Samsung TVs | Any TV | Certain Samsung TVs |

### How fast is it?

- **About 60 updates a second.** Each one brings part of the edge, so a strip along the bottom is completely new about 20 times a second.
- **About 110 ms from picture to light.** That is the time from an app changing the picture to the LEDs being half bright. The first 35 to
  45 ms pass before the TV hands over the new picture.

<sub>Measured on a Samsung S85F with a strip along the bottom.</sub>

<details>
<summary><b>Where these facts come from</b></summary>

Checked in December 2026. Prices are in US dollars, change often and differ by country. ✅ is our own opinion. Found a mistake?
[Tell us](https://github.com/xstiff/afterglow/issues).

- Hue: [HDMI box](https://www.philips-hue.com/en-us/p/hue-play-hdmi-sync-box-8k/046677579753), [TV app on Samsung's site](https://www.samsung.com/ca/support/tv-audio-video/set-up-hue-sync-on-your-samsung-smart-tv/), [app price](https://www.notebookcheck.net/Yeelight-brings-Ambilight-to-Samsung-TVs-with-new-light-syncing-app.1107552.0.html), [Home Assistant](https://www.home-assistant.io/integrations/hue/)
- Govee: [camera kit review](https://9to5google.com/2025/11/13/govee-tv-backlight-3-pro-review/), [HDMI kit](https://us.govee.com/products/govee-ai-sync-box-kit-2) and [review](https://www.pcgamer.com/hardware/lighting/govee-ai-sync-box-kit-2-review/), [Home Assistant](https://www.home-assistant.io/integrations/govee_light_local/)
- Yeelight: [TV app](https://www.notebookcheck.net/Yeelight-brings-Ambilight-to-Samsung-TVs-with-new-light-syncing-app.1107552.0.html), [Samsung kit](https://store.yeelight.com/products/samsung-tv-set), [Home Assistant](https://www.home-assistant.io/integrations/yeelight/)

</details>

## Build it

1. 🛒 **Get the parts** from the [shopping list](https://xstiff.github.io/afterglow/guide.html).
2. ⚡ **[Install the firmware](https://xstiff.github.io/afterglow/)** from Chrome or Edge, with the board connected by USB.
3. 📶 **Connect it to your Wi-Fi:** join `Afterglow-XXXX` (password `afterglow`) and open http://192.168.4.1.
4. 🔌 **[Wire the strip](https://xstiff.github.io/afterglow/guide.html).** It is five wires and one resistor. 5 V strips (SK6812, WS2812B) and 12 V strips (WS2811, WS2815) are both covered.
5. 📺 **[Install the TV app](https://xstiff.github.io/afterglow/tv.html).** Follow the moving pictures:

<p align="center">
  <a href="https://xstiff.github.io/afterglow/tv.html"><picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="site/img/tv-address.png">
    <img src="site/img/tv-address.gif" width="640" alt="The Afterglow app on the TV: set the address of the board with the remote, press OK, and all five checks turn green.">
  </picture></a>
</p>

> [!WARNING]
> The power supply is connected to 230 V, which can kill. If you have not wired mains before, ask an electrician.

<details>
<summary><b>See the wiring</b></summary>
<p align="center"><a href="https://xstiff.github.io/afterglow/guide.html"><img src="docs/wiring.svg" width="340" alt="Wiring: V+ and V− of the 5 V supply go to the board and the strip, and pin 2 of the board goes through a 330 Ω resistor to DIN on the strip"></a></p>
</details>

## Home Assistant

First add the [integration](https://github.com/xstiff/ha-afterglow), download **Afterglow** and restart Home Assistant. Then add your board:

[![Add Afterglow to your Home Assistant](https://my.home-assistant.io/badges/hacs_repository.svg)](https://my.home-assistant.io/redirect/hacs_repository/?owner=xstiff&repository=ha-afterglow&category=integration)
[![Set up Afterglow in your Home Assistant](https://my.home-assistant.io/badges/config_flow_start.svg)](https://my.home-assistant.io/redirect/config_flow_start/?domain=afterglow)

## What works today

| Part | Status |
|---|---|
| Board with setup, control panel and wireless updates | ✅ Works with a WS2811 strip |
| Samsung TV app on an S85F (2025) | ✅ Works |
| Samsung TV app on other TVs from 2022 or newer | 🤞 Most likely works |
| Home Assistant | ✅ Tried on 2026.12. Needs version 1.0.0 or newer on the board |

**Good to know**

- You wire it yourself, and need a Samsung account once to install the TV app.
- There is no warranty.
- Samsung has no public way to read the picture, so a TV update can stop the TV app from working.
- Protected video may read as black.
- Anyone on your home network can open the control panel. There is no login.

## Help build it

Tried it on another TV or strip? [Tell us how it went](https://github.com/xstiff/afterglow/issues). That helps the most right now.

[DEVELOPMENT.md](docs/DEVELOPMENT.md) explains how to build and test each part. See [CONTRIBUTING.md](CONTRIBUTING.md) before sending changes.
[DESIGN.md](DESIGN.md) describes how everything looks, and [AGENTS.md](AGENTS.md) is for coding agents.

## Licence

Afterglow is free for **non-commercial use** under the [PolyForm Noncommercial License 1.0.0](LICENSE.md). You may use,
change and share it for hobby projects, study and other non-commercial purposes.

**Commercial use needs permission first.** That includes selling it, selling devices with it installed, and using it in a paid
product or service.

The firmware contains [third-party software](THIRD-PARTY.txt) under its own licences.

Afterglow is an independent project. It is not made or approved by Samsung, Philips, Signify, Govee, Yeelight or Espressif. Their
names and trademarks belong to them. The pictures of TVs are drawings.
