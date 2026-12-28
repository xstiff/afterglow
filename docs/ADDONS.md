# Making an add-on

An add-on lets another program light the strip instead of the TV picture, for example LedFx for music. Each one is
optional: people add it in the panel under **Configuration, Add-ons**. It then gets its own button next to **TV**, and choosing it
switches the lights to it. Only one of them lights the strip at a time.

An add-on has two halves:

    your program  --colours (DDP)-->  Afterglow on the ESP32
    the panel     --set up, start-->  your program

The first half is a common standard, so the firmware does not change. The second is one entry in `panel/addons.mjs`.

## 1. Send colours

Send [DDP](http://www.3waylabs.com/ddp/) packets over UDP to port **4048** of the board. Many LED programs already can.

| Bytes | Value |
|---|---|
| 0 | `0x41`: version 1, last packet of this update. Use `0x40` for earlier packets of the same update |
| 1 | Sequence number, not checked |
| 2 | Data type, not checked. Colours are always read as R G B |
| 3 | Destination: `1` |
| 4–7 | Where these colours start, in bytes. `0`, or 3 × the first LED. High byte first |
| 8–9 | Number of colour bytes that follow. High byte first |
| 10… | R, G, B for each LED |

- LEDs are in **strip order**: the first colour is the LED nearest the ESP32.
- Send up to 60 updates a second, with at most 480 LEDs in a packet. The board handles 600 LEDs.
- Send at least once a second while your add-on is on. After 2 seconds without colours the lights follow the TV again.
- Afterglow still applies the brightness, colour settings and power limit from the panel. It does not apply smoothing.

A complete example that lights 60 LEDs red for 5 seconds (switch any add-on on first):

```python
import socket, struct, time
leds = 60
colours = bytes([255, 0, 0]) * leds
packet = struct.pack("!BBBBLH", 0x41, 0, 1, 1, 0, len(colours)) + colours
out = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
for _ in range(150):
    out.sendto(packet, ("192.168.1.50", 4048))  # the address of your board
    time.sleep(1 / 30)
```

## 2. Add it to the panel

Add an entry to `ADDONS` in `panel/addons.mjs`:

```js
{
  id: 'my-lights',
  name: 'My Lights',
  about: 'What it does, and what people need for it.',
  site: 'https://example.com',
  fields: [
    { key: 'address', label: 'My Lights IP address', placeholder: '192.168.1.60', check: v => isAddress(v) ? '' : 'Enter an address such as 192.168.1.60.' },
  ],
  open: s => `http://${s.address}`,
  async connect(s, { address, port, leds }) {
    await ask('My Lights', s.address, '/start', 'POST', { sendTo: address, port, leds });
  },
  async controls(s, { address }) {
    const { speed } = await ask('My Lights', s.address, '/state');
    return [
      { id: 'speed', label: 'Speed', type: 'range', min: 0, max: 100, step: 1, unit: '%', value: speed, set: value => ask('My Lights', s.address, '/speed', 'POST', { value }) },
    ];
  },
  waiting: 'My Lights is not sending colours. Check that it is running.',
},
```

| Part | Needed | Meaning |
|---|---|---|
| `id` | yes | Small letters, digits and dashes. Settings are stored under it, so never change it later |
| `name` | yes | Shown next to the switch |
| `about` | yes | One or two short sentences, shown before it is added |
| `waiting` | yes | Shown when it is chosen but no colours arrive. Say what to check |
| `fields` | yes | Settings people fill in. Can be an empty list |
| `fields[].key`, `label` | yes | The name in the settings, and the text above the box |
| `fields[].placeholder` | no | An example, shown in the empty box |
| `fields[].check(value)` | no | Returns what is wrong, or an empty text when it is fine |
| `site` | no | The project's website, starting with `https://` |
| `open(settings)` | no | Address of your program's own page, for the link in the panel |
| `connect(settings, afterglow)` | no | Prepares your program when it is switched on, and again when the number of LEDs changes |

| `controls(settings, afterglow)` | no | Returns the controls shown on the Lights page while it is on, see below |

`connect` and `controls` get the filled-in fields and `{ address, port, leds }`: where to send colours, and how many LEDs there are.

- It can run many times, so look for what is already there instead of adding it again.
- When something is wrong, throw an `Error` with a sentence that tells people what to do. The panel shows it and the add-on
  stays off.
- `ask(name, address, path, method, body)` sends JSON and gives readable errors. Your program must allow requests from other
  pages on the home network (CORS), because the browser makes them, not the ESP32.

### Controls

`controls` returns a list, so people do not need to open your program for everyday changes. Each control has:

| Part | Meaning |
|---|---|
| `id`, `label`, `value` | A name of its own, the text shown, and the current value |
| `type` | `choice`, `range`, `switch` or `color` |
| `options` | For `choice`: a list of `[value, name]`, or `[value, name, group]` |
| `min`, `max`, `step`, `unit` | For `range`. `unit` is optional |
| `set(value)` | Sends the new value to your program. A `choice` gives a text, `range` a number, `switch` true or false, `color` a text such as `#ff0000` |
| `hint` | Optional explanation, shown when pointing at it |
| `more` | Optional. `true` puts it under **More** |
| `reload` | Optional. `true` asks for the controls again after a change, for example when another effect has other settings |

**Do not ask for passwords or keys.** Settings are stored unencrypted and anyone on the home network can read them.

## 3. Check it

    node panel/test.mjs

This checks that every entry has the right parts. Then build and flash the firmware, which contains the panel (see
[DEVELOPMENT.md](DEVELOPMENT.md)), and try it. Say in the pull request which version of the program you tested with.

## How it is stored

`addons` has the settings of each add-on that was added, and `mode` is what lights the strip: `tv`, `light`, `off`, or the id
of an add-on:

```json
{ "mode": "ledfx", "addons": { "ledfx": { "address": "192.168.1.60" } } }
```

`/api/info` on the board has `source` (`tv`, `addon`, `light`, `off`, `panel` or `none`) and `addonSending`, which is true while colours arrive.
