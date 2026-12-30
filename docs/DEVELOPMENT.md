# Development

The firmware hosts the same panel that can also run on a computer for debugging.

## Panel on a computer

A browser view of the strip for debugging and tuning colours. **Send to strip** mirrors it on the real
LEDs through WLED's UDP realtime mode. It is off when the page opens, but always on
during guided setup, and WLED returns to its own effect about
2 seconds after sending stops. No WLED settings are changed.

    node panel/server.mjs

Open http://localhost:8091. Needs Node 18 or newer, no packages to install.

- The panel page is only reachable from this computer.
- Port 8090 is open to the local network so the TV can stream to it. It accepts the same messages
  HyperTizen 3.0.7 sends.
- **Stream to this panel** changes the address stored in the TV service. The previous address is shown afterwards.
- **Start guided setup** checks that WLED works, then lights the strip step by step to find the first LED, the direction and the count on each
  side, then checks sides and direction. It opens by itself the first time. Nothing is saved until the last step.
- **LED strip type and power** holds the strip type, data pin, colour order and a power limit. **Copy from WLED** reads
  them from a running WLED. The power limit applies to everything the panel sends.
- **LEDs on each side** sets the strip layout. Change a number and that side lights up; the green LED marks its end.
- **Gaps without LEDs** are the bare centimetres at each end of a side, so colours come from the part of the screen
  the LEDs really sit behind.
- **Start and direction**: the first LED is marked 1 on the picture, with an arrow for the direction. Choose the corner and the direction in the settings, or on the picture while a side is shown.
- Keep the panel's tab visible while sending. Browsers pause hidden tabs, which stops the light.
- Settings are kept in the browser. **Copy settings** gives them as JSON.

To see the raw data coming from the TV, start it with debugging on:

    DEBUG=true node panel/server.mjs

Every message is then listed under **Raw data** in the panel and, shortened, in the terminal.

Test: `node panel/test.mjs`

## Firmware

Runs on an ESP32-S3 with at least 8 MB of flash, without WLED or a computer. It receives colours from the TV over UDP,
works out the LED colours, drives the strip, and hosts the panel. To build it yourself you need ESP-IDF 5.5:

    cd firmware
    . ~/esp/esp-idf/export.sh
    idf.py -p <port> flash

First start: join the Wi-Fi network `Afterglow-XXXX` with the password `afterglow`, open http://192.168.4.1 and choose your
home network. Nothing else is shown until that works; then the guided setup starts. The setup network comes back whenever the home network cannot be reached for 30 seconds.
Anyone on your home network can open the panel; there is no login.

- `afterglow.h` is the colour calculation. `node firmware/test.mjs` checks that it gives the same result as the panel.
- `main/main.cpp` is everything else: Wi-Fi, web server, settings, strip output and the TV receiver.

The TV sends UDP packets to port 21325: `AG`, a version byte (1), the number of samples on the top, right, bottom and left
edge (one byte each), then R G B for each sample in that order. Top and bottom run left to right, the sides top to bottom.

The [Home Assistant integration](https://github.com/xstiff/ha-afterglow) uses these addresses on the board:

- `GET /api/info`: mode, status, light, power and, while colours come in, `signal`: `fps`, `frameMs`, `gapMs`, `kbps` and `delayMs`
- `GET /api/leds`: what every LED shows, 4 bytes each: red, green, blue, white
- `POST /api/mode`: `{"mode": "light", "light": {"color": [255, 0, 0], "brightness": 50, "effect": "solid", "speed": 50}}`.
  Every part is optional. The `Origin` header must be the address of the board.

The setting `start` is the mode when the power comes on: `tv` (when it is missing), `light`, `off`, the id of an add-on, or `last`
for the mode before. It is not used when the board restarts by itself, such as after an update.

Its card has a copy of `panel/leds.mjs`. Copy it again when the LED positions or `toScreen` change.

Add-ons such as LedFx send DDP packets to port 4048 and are listed in `panel/addons.mjs`. [ADDONS.md](ADDONS.md) explains how to
make one.

### Versions and updates

The install page has two channels, `stable` and `beta`, each with its files to download. The board checks its channel a
minute after starting and then every six hours. It installs a newer version by itself while the lights are off, unless
that is turned off in the panel. A version that does not start is replaced by the previous one.

To publish: put the version in `firmware/version.txt` (`0.3.0-beta.1` for beta, `0.3.0` for stable), commit, and run
`site/publish.sh`, which also makes a GitHub release and needs the `gh` command. For changes to the pages alone, run `site/publish.sh --page-only`. A stable version also goes to the beta channel, so beta users are never behind.

## TV app

For Samsung TVs with Tizen 6.5 or later. A service reads the colours along the screen edges and sends them to the ESP32.
You enter the ESP32's address once in the Afterglow app on the TV, which also has tick boxes for **Start with the TV** and
**Send colours**, the versions, and a health check from the TV's picture to the LEDs. The service asks the ESP32 which sides
have LEDs and reads only those.

- `tv/service` is the service: `Screen.cs` reads the picture, `Edges.cs` picks the samples and skips black bars, `Link.cs`
  talks to the ESP32 and the settings screen.
- The TV reads only a few points at a time (2 on an S85F) and needs a pause after each move, so the service sends after every step.
  On an S85F that gives about 60 updates a second, and each of the 6 points along the bottom is new about 20 times a second.
- The app is built for .NET API level 9, which is Tizen 6.5, the system of the 2022 TVs. `Screen.cs` tries the three names the
  picture functions have on different TVs. The S85F uses `ppi_ve_`.
- Samsung's screen saver is an app of its own. While it is in the foreground the service sends nothing, unless that is switched on.
- `tv/app/TestPicture.cs` decides what the test pictures show and whether the colours fit, `TestScreen.cs` draws them.
- `tv/app` is the settings screen. Building it packages both. They share a package because Tizen 9 does not let one package
  start another's service.
- `site/tv.html` explains the install to beginners. `site/pictures` draws its moving pictures. When a screen of the TV app changes,
  change it there too and run `node shoot.mjs` and `python3 make.py`.
- The pictures in `README.md` come from `site/pictures/readme.html`: `node shoot.mjs readme.html`, then `python3 make.py webp`.
- `site/publish.sh` builds the TV app too, so it needs the .NET SDK, in `PATH` or `DOTNET_ROOT`.
- `tv/test` checks everything that does not need a TV. Add your ESP32's address to also send it a moving pattern.
- The version is in `tv/Directory.Build.props` and `tv/app/tizen-manifest.xml`.

It needs the .NET 6 SDK:

    dotnet run --project tv/test
    dotnet build tv/app/AfterglowTv.csproj -c Release

The package must be signed with a Samsung certificate for your TV before it can be installed. Samsung has no public way to
read the picture, so a TV update can stop this from working. Protected video may read as black.
