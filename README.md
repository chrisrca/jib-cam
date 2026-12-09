# Jib Cam: a Jibbers mod

Film your Jibbers replays with your real phone. Your phone becomes a camera in the replay: point it
to aim, walk it around with the on-screen stick, pinch to zoom, and press record. The phone shows
what it films, full screen, in its web browser (no app). Clips are saved as MP4 on the PC in
`Videos\Jibbers Clips`, and you can download the last one to the phone.

## Install

1. Install the **Jibbers mod loader** if you haven't yet: download `JibbersModManager.zip` from the
   [JibbersModLoader releases](https://github.com/jaxoncarelos/JibbersModLoader/releases), close the
   game, and extract `version.dll` and `JibbersMods` next to `Jibbers.exe`. Start the game once so it
   downloads its runtime.
2. Build and install the mod (needs the .NET 8 SDK):

   ```powershell
   cd JibCam
   dotnet build -c Release
   ```

   With the loader installed, the build copies `JibCam.dll` to
   `C:\Program Files (x86)\Steam\steamapps\common\Jibbers\JibbersMods\cs\`. If the loader isn't
   there yet, copy `JibCam\bin\Release\net8.0\JibCam.dll` there yourself.
3. Restart the game.

## Use

1. Start Jibbers. The first time, Windows may ask whether Jibbers may use the network: allow it on
   **private networks**.
2. Open a replay. In the top left, drawn with the game's own HUD pieces, a QR code and a
   "Jib Cam" tag appear (the link, like `https://192.168.1.20:47830/?k=abc123`, is also in
   `jibbers_hotload.log`).
3. On your phone, on the **same network as the PC**, scan the code. The first time, the phone warns that the
   connection isn't private (the mod makes its own certificate; phones only give the gyro to
   secure pages): choose **Show details > visit this website** (iPhone) or **Advanced > Proceed**
   (Android).
4. The camera starts where the game's replay camera is. On iPhone, the page asks for motion straight away: press Allow.

| On the phone | What it does |
| --- | --- |
| Move the phone | Aims the camera. The tilt is the phone's own tilt |
| Drag on the picture | Fine aim: the picture moves with your finger (finer when zoomed in) |
| Tap and hold on the picture | Teleports the camera there, at about the rider's eye height |
| ▲ / ▼ (right side) | Raises / lowers the camera |
| Target (bottom left) | Turns the camera to put the rider in the middle of the picture, once |
| Zoom presets (.5 · 1× · 2 · 5) | Tap to jump; hold or slide on them for the zoom dial; or pinch the picture |
| Red button | Record / stop. The clip has the game's sound effects (skis, wind, landings, lifts), heard from where the camera is; not the radio or menu sounds |
| Hold the phone upright / sideways | Vertical (9:16) / horizontal (16:9) clips (changes between clips, not during one) |

The QR code stays in the top left of the game's screen during replays.
Clips are saved on the PC in `Videos\Jibbers Clips`.
The page uses the game's own fonts (Barlow Condensed and Inconsolata; SIL Open Font License, see `JibCam/Web`).

Use the game's replay controls on the PC (play, pause, scrub, slow motion) while you film.

## Settings (Options > Mods > Jib Cam)

Clip quality (720p / 1080p / 1440p) and phone picture (Low / Medium / High). That's all.

## Troubleshooting

- **The page doesn't load:** the phone must be on the same network as the PC. If the PC has several
  addresses (VPN, virtual adapters), the log lists the others: try them. Check the Windows firewall
  allows Jibbers on private networks.
- **The camera doesn't turn with the phone:** the page must be opened through the `https://` link.
  On iPhone, press Allow on the "Turn on motion" card. If it says "Motion is blocked", restart your
  browser and scan the code again. Without sensors (e.g. a desktop browser) you can drag the picture
  to look around.
- **"Focus the game to record audio":** the game is quiet while it isn't the window in front, so the
  clip would be too. Click the game on the PC.
- **Choppy preview:** set *Phone preview* to Low or lower its frame rate. The recording on the PC is
  not affected by the preview.
- The link's code (`k=...`) keeps other people on your network from using the camera. It is stored in
  `%LOCALAPPDATA%\Jibbers\JibCam\code.txt`; delete that file to get a new one.

## How it works

| File | What it does |
| --- | --- |
| [JibCamMod.cs](JibCam/JibCamMod.cs) | Settings, the `FollowCam.LateUpdate` pre-hook, replay events, on-screen link |
| [Integration/VirtualCam.cs](JibCam/Integration/VirtualCam.cs) | Our own camera in the replay (the game's is left alone), its render texture, the JPEG preview, the PC preview |
| [Integration/ClipRecorder.cs](JibCam/Integration/ClipRecorder.cs) | MP4 recording with Windows' Media Foundation encoder (adapted from the loader repo's Phone Camera mod) |
| [Server/WebServer.cs](JibCam/Server/WebServer.cs) | A small HTTPS server on its own threads: the page, the picture (long-polled JPEGs), the phone's pose and presses |
| [Server/Certificate.cs](JibCam/Server/Certificate.cs) | The self-signed certificate for the PC's addresses and the access code |
| [PhoneLink.cs](JibCam/PhoneLink.cs) | Hands data between the server threads and the game's main thread |
| [CamMath.cs](JibCam/CamMath.cs) | Quaternion math in Unity's axes |
| [Qr/QrCode.cs](JibCam/Qr/QrCode.cs), [Qr/QrArt.cs](JibCam/Qr/QrArt.cs), [Integration/GameOverlay.cs](JibCam/Integration/GameOverlay.cs) | A QR encoder, the styled code it's drawn as, and showing it on screen |
| [Web/WebPage.cs](JibCam/Web/WebPage.cs) | The phone page (HTML kept as C#): device orientation to a camera direction, zoom, record |
| [Web/WebAssets.cs](JibCam/Web/WebAssets.cs) | The page's fonts and keep-awake video, as base64 |

Phones only let a web page read the motion sensors over HTTPS, which is why the mod serves its page
with its own certificate. The page uses plain HTTPS requests (no WebSockets), since phones accept a
self-signed certificate for a page more readily than for a WebSocket.

Tests that run without the game (math, the HTTPS server, the MP4 encoder, the FMOD tap against
the game's own `fmodstudio.dll` when it's installed, QR codes written as PNGs to the given folder):

```powershell
dotnet run --project JibCam.Tests -c Release -- qr-out
```

Clips are recorded in real time at 60 fps with the game's sound (while filming, the game is heard from the phone's camera), so slow motion in the replay is recorded
slowed down. This project is derived from GPL-3.0 code in JibbersModLoader and is GPL-3.0-only too.

## License

GPL-3.0-only (see [LICENSE](LICENSE)). The MP4 recording is adapted from the Phone Camera mod in JibbersModLoader, also GPL-3.0-only.
