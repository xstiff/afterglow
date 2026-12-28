# Afterglow in Home Assistant

You need firmware 0.3.0-beta.2 or newer on the board. Choose the beta channel in the panel under Configuration, Board.

## Install

1. Add this repository to HACS with the button. Or open the HACS menu, choose **Custom repositories** and add
   `https://github.com/xstiff/afterglow` as an **Integration**.

   [![Add Afterglow to HACS in your Home Assistant](https://my.home-assistant.io/badges/hacs_repository.svg)](https://my.home-assistant.io/redirect/hacs_repository/?owner=xstiff&repository=afterglow&category=integration)

2. Download **Afterglow** and restart Home Assistant. If HACS only offers an older version, turn on pre-releases for it.
3. Open **Settings, Devices & services**. Home Assistant may have found the board already. If not, choose **Add integration**,
   **Afterglow**, and enter the address of the board. This button does the same:

   [![Set up Afterglow in your Home Assistant](https://my.home-assistant.io/badges/config_flow_start.svg)](https://my.home-assistant.io/redirect/config_flow_start/?domain=afterglow)

Without HACS, copy the folder `custom_components/afterglow` to `custom_components` in your Home Assistant configuration folder.

If the address of the board changes, use **Reconfigure** in the menu of the integration.

## What you get

| | |
|---|---|
| **Mode** | What lights the strip: TV, each add-on you added in the panel, Light, or Off |
| **Status** | What is really happening, such as "Waiting for a signal" when the TV is off |
| **Light** | The strip as a normal light with colour, brightness and patterns. Turning it on changes the mode to Light |
| **Power** and **Energy** | An estimate from the strip type, the number of LEDs and how bright each one is. Energy works in the Energy dashboard |

Power covers the LEDs, not the board itself or what the power supply loses. For an exact value, use a plug that measures it.

An add-on such as LedFx must be added in the panel first. Home Assistant switches to it, but does not start it.

## The card

Edit a dashboard, choose **Add card** and look for **Afterglow**. It shows the strip live, the status, the power, and a button
for each mode. The preview only runs while the card is on screen.

## For developers

The integration uses these addresses on the board:

- `GET /api/info`: mode, status, light and power
- `GET /api/leds`: what every LED shows, 4 bytes each: red, green, blue, white
- `POST /api/mode`: `{"mode": "light", "light": {"color": [255, 0, 0], "brightness": 50, "effect": "solid", "speed": 50}}`.
  Every part is optional. The `Origin` header must be the address of the board.

`custom_components/afterglow/card/leds.mjs` is a copy of `panel/leds.mjs`. `node panel/test.mjs` fails when they differ.
