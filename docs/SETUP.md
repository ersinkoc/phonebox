# Installation and connections

[Back to PhoneBox](../README.md) · [User guide](GUIDE.md) · [Development](DEVELOPMENT.md)

[Quick start](#quick-start) · [Wi-Fi & Tailscale](#wi-fi--tailscale) · [Updates](#updates) · [FAQ & troubleshooting](#faq--troubleshooting)

## Quick start

### 1. Install PhoneBox on the computer

Open a terminal on the Mac and paste (run it as yourself, not with `sudo`):

```sh
curl -fsSL https://raw.githubusercontent.com/juandf/PhoneDeck/main/setup.sh | bash
```

Setup installs the [latest release](https://github.com/juandf/PhoneDeck/releases/latest) and anything missing:

1. **Checks the computer**: macOS on Apple silicon or Intel.
2. **Downloads and checks the agent**: the download must match the release's SHA-256 checksums. With the
   [GitHub CLI](https://cli.github.com) 2.93.0 or later signed in, it also verifies the build provenance (`gh attestation verify`).
   No .NET to install: the agent is one self-contained program.
3. **Installs adb if it is missing**, after asking. adb is the USB link to the phone. Setup gets it from Homebrew, or from Google's
   download as a fallback.
4. **Offers optional helpers** for more widgets: `nowplaying-cli` (Now Playing for any app, with cover art), through Homebrew.
5. **Installs the agent for your user only**:

   | | Program | Settings (kept on reinstall) |
   |---|---|---|
   | macOS | `~/Library/Application Support/PhoneBox/app` | `~/Library/Application Support/PhoneBox` |

   It asks whether to start PhoneBox at login, through a launchd agent.
6. **Puts the app on the phone over USB**, if you want. It shows how to turn on USB debugging and waits for the phone.
7. **Starts the agent** and opens its settings at <http://127.0.0.1:8765>.

The agent installs for your user. Homebrew may ask for your password for missing dependencies. Run it again
any time to update or repair PhoneBox; settings and pairings are kept. Setup skips devices listed under
**Settings › General › Phone connection › Ignored USB devices**, even when passed an explicit serial. If the
installer cannot verify the USB policy, it installs the desktop agent and skips the phone app.
This also applies when an older agent cannot read the policy from an existing configuration. Read [`setup.sh`](../setup.sh)
before you run it if you like. With `--dry-run` it downloads and checks everything and changes nothing.

<details><summary><b>Setup options</b></summary>

| `setup.sh` option | |
|---|---|
| `--yes` | Take the default answer to every question (unattended) |
| `--no-phone` | Do not install the app over USB (for a Wi-Fi-only phone) |
| `--serial <id>` | The phone to use when several are connected (`adb devices`) |
| `--no-autostart` | Do not start PhoneBox at login |
| `--no-start` | Install only |
| `--no-extras` | Do not offer the optional helpers |
| `--version 0.9.8` | Install that release instead of the latest |
| `--dry-run` | Download and check, change nothing |

To pass options:

```sh
curl -fsSL https://raw.githubusercontent.com/juandf/PhoneDeck/main/setup.sh | bash -s -- --no-phone
```

</details>

<details><summary><b>Before you run it: warnings</b></summary>

- **USB debugging gives a computer you allow control over the phone.** Allow only your own computers. You can
  withdraw them on the phone under *Developer options › Revoke USB debugging authorisations*.
- **Wi-Fi is off until you turn it on.** Until then the agent listens only on this computer (`127.0.0.1:8765`).
  When you turn it on, macOS may ask whether PhoneBox may accept incoming connections: allow it. Every connection PhoneBox makes is listed in
  the [privacy policy](../PRIVACY.md).
- **On macOS**, the agent is signed with PhoneBox's own certificate, not an Apple Developer ID. The first time,
  macOS may ask whether it may control Music or Spotify (for Now Playing), or accept incoming connections (with Wi-Fi
  on). Shortcuts that press keys, and the Trackpad widget (its mouse events and its gestures), need *System Settings ›
  Privacy & Security › Accessibility* for PhoneBoxAgent; it
  carries over to later updates. Before 0.9.22 the agent was signed ad hoc, and macOS dropped the permission with every
  update, so after updating from an older version allow it once more: remove PhoneBoxAgent there with *−* and add it
  again, even if it is listed and switched on ([#269](https://github.com/ersinkoc/phonebox/issues/269)).
- **The macOS app lives in the menu bar.** Running as `PhoneBox.app` it has no Dock icon or window; a phone icon in the
  menu bar shows whether the phone is connected and offers Open Settings, Check for Updates (and Install update when
  there is one), Restart Agent, Show Log, Open Config Folder, Start at Login and Quit. Start at Login adds a launchd
  agent (`net.oxog.phonebox.app`) that opens the app, found by its bundle identifier so moving the app does not break it,
  at your next login; it is greyed out while `setup.sh`'s own login agent exists (and `setup.sh` removes this one, so the
  two never both start). Quitting from the system (logout, `osascript`) stops the agent the same way the menu's Quit does. The agent started by `setup.sh` or from a terminal has no menu bar icon; `--menu-bar` adds one,
  `--no-menu-bar` (or `PHONEBOX_NO_MENU_BAR=1`) removes it from the app.
</details>

### 2. Connect the phone

- **Over USB** (recommended): it wakes the phone on plug-in, updates the app and falls back to USB when Wi-Fi drops.
  The phone needs Android 5.0 or later (Android 6 or later recommended) with USB debugging turned on:
  1. *Settings › About phone*: tap *Build number* seven times (on Xiaomi, Redmi and POCO: *MIUI version* or *OS
     version*).
  2. *Developer options*: turn on *USB debugging*. On Xiaomi, Redmi and POCO (MIUI / HyperOS), also turn on
     *Install via USB* and *USB debugging (Security settings)*, then **restart the phone**: without the second switch
     MIUI refuses the wake-up and keep-awake commands, and it only takes effect after a restart.
  3. Plug the phone in with a data cable and answer *Allow USB debugging?* with *Allow*. On MIUI, installing the
     app over USB also asks for a confirmation on the phone (on some versions for updates too), and the install is
     cancelled (`INSTALL_FAILED_USER_RESTRICTED`) if nobody answers it in time.

  Setup installs the app, or use *Settings › General › Install the phone app* later. Then the phone wakes up and
  opens the panel whenever it is plugged in.
- **Over Wi-Fi only**, with no developer options or adb: install the APK from the
  [release page](https://github.com/juandf/PhoneDeck/releases/latest) on the phone. Then on the computer turn on
  *Settings › General › Wi-Fi & Tailscale*, click **Pair a phone over Wi-Fi** and scan the QR code (see
  [Wi-Fi & Tailscale](#wi-fi--tailscale)).

The settings are at <http://127.0.0.1:8765>, and from the menu bar icon when the agent runs as `PhoneBox.app`.

### Other ways to install

- **Manual download**: the [release](https://github.com/juandf/PhoneDeck/releases/latest) has the signed Android
  APK and agents for macOS Apple silicon/Intel (zip and `.dmg`), with SHA-256 checksums and build
  provenance. Unzip the agent and run it. It can update itself only from the install folder in the table above. On a Mac,
  the `.dmg` holds `PhoneBox.app`: drag it to Applications (or `~/Applications`) and open it. It has no window; the settings
  are at http://127.0.0.1:8765. If you installed with `setup.sh`, that agent is already running and holds the port, so first quit it
  and run `launchctl unload ~/Library/LaunchAgents/net.oxog.phonebox.agent.plist` (otherwise opening the app only reopens its settings,
  and the login job starts the old agent again). It is not notarized, so macOS blocks it the first time: open it once, then allow it in *System Settings › Privacy &
  Security › Open Anyway* (right-click › Open works only up to macOS 14). The Accessibility permission is recorded per
  app, so allow PhoneBox there once more when you move between this app and an agent started from the zip or `setup.sh`.
- **From source** (for development): needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) and `adb`. To build
  the phone app it also needs **JDK 17** and **Android SDK Platform 35** (for example through Android Studio), with
  `JAVA_HOME` set and `ANDROID_HOME` or `android/local.properties` (`sdk.dir`) pointing at the SDK.

  ```sh
  git clone https://github.com/juandf/PhoneDeck && cd PhoneDeck
  ./scripts/install.sh --apk --autostart  # launchd agent
  ```

### Stop and start the agent

With `setup.sh`, `launchctl unload ~/Library/LaunchAgents/net.oxog.phonebox.agent.plist` stops it, and `launchctl load`
with the same path starts it again. While the agent is off, the phone shows that it is offline and reconnects by
itself once the agent runs again.

### Uninstall

```sh
curl -fsSL https://raw.githubusercontent.com/juandf/PhoneDeck/main/scripts/uninstall.sh | bash -s --   # add --purge --apk
```

Without options it removes the program and the start-at-login entry and keeps the settings. `--purge` also
deletes the settings, and `--apk` removes the app from the connected phone.

If you uninstall PhoneBox while **power standby** is on, the phone may keep *stay awake while charging* switched off.
Turn standby off first (**Settings › General › Display › Power standby: Off**), which puts the setting back. If it is
already off, turn *Stay awake* back on in the phone's Developer options, or run
`adb shell settings put global stay_on_while_plugged_in 7` (use your own value if it was different).

### What works on macOS

<details><summary><b>Platform details</b></summary>

| | macOS |
|---|---|
| CPU, RAM, network, disks, ping | ✓ |
| CPU temperature, CPU power | — |
| GPU load, VRAM, temperature | Apple silicon (`ioreg`); a discrete AMD GPU or eGPU in an Intel Mac adds its memory, temperature and power |
| Now playing + controls | System media, including browser video, with `nowplaying-cli`; Spotify and Music fallback |
| Volume | ✓ (the system output's master volume) |
| Control Deck: per-app volume and mute | ✓ macOS 14.2+, after allowing System Audio Recording (see [Control Deck](CONTROL-DECK.md)) |
| Control Deck: per-device audio, spectrum visualizer, Listen to PC audio | — (see [Control Deck](CONTROL-DECK.md)) |
| Display brightness, power plans | — |
| Processes, end one / all | ✓ (your own) |
| App icons | ✓ (app bundles) |
| Shortcuts, lock, screen off | ✓ (`open`, `pmset`) |
| Command widgets | zsh |
| Claude / Codex quotas & sessions, GitHub, webhooks | ✓ (Claude token from the Keychain) |
| Menu bar icon | When run as `PhoneBox.app`; none for the agent `setup.sh` starts |
| Start at login | launchd agent (`setup.sh`, or PhoneBox.app's *Start at Login*) |

`nowplaying-cli` supplies system media metadata and cover art. The agent labels matching Safari or Chrome tabs as YouTube or YouTube Music. The progress bar advances from the last position supplied by macOS; Safari may report an outdated starting position. Volume follows the selected system output. When macOS does not expose its volume, an optional `m1ddc` installation can read it from a compatible display; display volume is read only in PhoneBox. Unsupported outputs show `n/a`. Apple silicon GPU usage comes from IORegistry when macOS exposes it; temperature, power and VRAM figures may remain unavailable.

To check what your player reports, open `/api/media` at the settings page address (`http://127.0.0.1:8765/` by default) while a track is playing. Check `media.durMs` for the duration and refresh to see whether `media.posMs` advances.

</details>

Optional extras that light up more widgets: the [GitHub CLI](https://cli.github.com) (`gh auth login`), Claude Code and
Codex.

## Wi-Fi & Tailscale

Wi-Fi is off by default. To turn it on:

1. Open the settings page on the Mac: click the menu bar icon, or go to `http://127.0.0.1:8765` in a browser.
2. In **General**, scroll down to **Wi-Fi & Tailscale** and turn on **Let the phone connect without the USB cable**.
3. Click **Save**, then **Restart to apply** at the top of the page. The line next to **Pair a phone over Wi-Fi**
   says "Listening on port 8766" once it works.
4. Allow incoming connections if macOS asks.

Then pair the phone in one of two ways:

- **Without a cable:** click **Pair a phone over Wi-Fi**. The window shows a QR code that downloads the app and one
  that pairs. Scan the second with the phone's camera, open the link and tap **Open in PhoneBox**; the phone asks you
  to confirm a code that the window also shows. No developer options, USB debugging or adb needed. The QR code holds
  the PC's addresses, its certificate fingerprint and a one-time code (5 minutes, single use), never the key itself.
  A phone paired this way only uses Wi-Fi: plugging it into the PC does not wake it or open the panel, there is no
  USB fallback when Wi-Fi drops, and app updates come over Wi-Fi when you tap the update notice (see [Updates](#updates))
  instead of over USB.
- **Over USB:** plug the phone in once.

Either way the phone gets the PC's addresses, a secret key and the fingerprint of the agent's self-signed TLS
certificate, and trusts only that certificate. With USB, when the cable is unplugged it switches to
`https://<pc>:8766` automatically and back to USB when it is plugged in again; the status line shows which one it
uses.

- The phone and the PC need to be on the same network. If they are not (separate Wi-Fi networks, another
  building…), install [Tailscale](https://tailscale.com) on both: the agent offers its Tailscale address too.
- macOS may ask once when Wi-Fi is turned on whether PhoneBox may accept incoming connections; allow it.
- The screen stays on, so the phone still needs a charger — just not necessarily the PC.

With several computers (each paired once over USB), the page overview on the phone lists them and switches between
them over Wi-Fi.

## Updates

The agent checks the latest GitHub release every 6 hours (or **Settings › General › Updates › Check now**) and, with
automatic updates on, installs the new APK on the phone with `adb install -r` while it is plugged in or connected over
[Wi-Fi ADB](#updating-the-app-over-wi-fi-adb-android-11-or-later) (no prompt on the phone) and replaces its own files,
then restarts. Android only accepts an update signed with the same key as the installed app; the agent never
uninstalls to force one.
A phone on PhoneBox's own Wi-Fi link (one whose USB port only charges, for example) updates itself when you tap the
update notice on the panel's status line: it gets the new APK from the agent over the paired connection, and Android
asks you to allow PhoneBox to install apps (the first time) and to confirm the install. The agent fetches the APK from
the release and checks it against the release checksums while an app update is pending; if it is not ready yet, the
panel says so and you tap again a minute later. Unpin the panel first: while it is pinned, Android hides the install
screens. An app from before this feature still shows "plug in USB to update"; update it once
from the release page or over USB.
**See changelog**, next to Check now, shows the release notes between the installed version (the older of the agent
and the phone app) and the latest release, newest first; it asks GitHub for them only when you open it.
When GitHub turns away anonymous requests (it answers 503 / 504 now and then), the agent asks again with the
[GitHub CLI](https://cli.github.com)'s token if `gh` is signed in; the token only goes to `api.github.com`.
A Mac agent running from `PhoneBox.app` (the `.dmg` of a release) updates the same way, by replacing the whole app: it
downloads the release's `PhoneBox-<version>-<rid>.dmg`, checks it against the release checksums and the new app's signature, swaps it
in and restarts. The app must sit in a folder you can write to, such as `~/Applications`.
See the [changelog](../CHANGELOG.md).

### Updating the app over Wi-Fi ADB (Android 11 or later)

A phone with Android 11 or later can take app updates without the cable through Android's own *Wireless debugging*.
This is adb over Wi-Fi, separate from PhoneBox's own Wi-Fi pairing above (which needs no developer options):

1. Put the phone on the same network as the computer and turn on *Developer options › Wireless debugging*.
2. Tap *Pair device with pairing code*. In **Settings › Phone connection › Wi-Fi ADB**, enter the IP address and port
   the phone shows under the code (for example `192.168.1.20:37000`) and the six-digit code, and click **Pair**.
3. Enter the IP address and port shown on the *Wireless debugging* screen itself (the same IP, another port) and
   click **Connect**. Pairing often connects by itself (by mDNS); then the phone is listed already.

Then choose the phone under **Phone to use**: a phone that adb reaches over the network is set up and updated only
when **Phone to use** names exactly its adb serial, never with **Phone to use** empty, and never because its USB
serial is listed or ignored. USB phones work as before. Once chosen, the agent sets up the panel on it and **Updates**
installs the app over Wi-Fi. adb lists the phone by its address (`192.168.1.20:41000`) or, when it found it by mDNS,
by a name like `adb-<serial>-<id>._adb-tls-connect._tcp`, and may list it both ways; only the serial you chose is
used. Addresses must be IP addresses on your network (or Tailscale), not host names. The phone picks a new port each
time Wireless debugging is turned on: if you chose it by address, connect again and choose the new serial (until then
the agent uses no phone over Wi-Fi). The pairing code is used once and never saved; adb keeps the pairing, and while
mDNS discovery is on in adb (the default in current Platform Tools) it can reconnect to the phone by itself without
**Pair** or **Connect**. To end that, remove this computer on the phone under *Paired devices*, or turn Wireless
debugging off.

## FAQ & troubleshooting

<details><summary><b>The panel says "PC not connected".</b></summary>

Is the agent running (menu bar icon)? Run `adb devices`: the phone must be listed as `device`, not `unauthorized` —
accept the USB debugging prompt on the phone. If several devices are connected, pick the phone under
**Settings › General › Phone connection**. Over Wi-Fi, check that Wi-Fi is enabled on the agent, pair with the
QR code or over USB, and allow the agent to accept incoming connections.

If `adb devices` itself doesn't answer, the adb server is hung. The agent tries to restart a local adb server that has
been hung for a minute, which also ends other tools' adb sessions (Android Studio, scrcpy). It doesn't while the phone
app is being installed, or when `ADB_SERVER_SOCKET` or `ANDROID_ADB_SERVER_ADDRESS` points adb at a server on another
machine, and it tries at most once every 5 minutes. It ends the server's process, found with `lsof`. When `agent.log` says the process couldn't be found and it is "only asking it to
stop", the agent could only send `adb kill-server`, which a hung server may ignore: the restart may not have happened.

To recover at once from a local adb server, run `pkill adb`:
`adb kill-server` asks the server itself, so a hung one may not answer it. With `ADB_SERVER_SOCKET` or
`ANDROID_ADB_SERVER_ADDRESS` pointing at another machine, restart the adb server on that machine instead.
</details>

<details><summary><b>Xiaomi, Redmi or POCO: the phone doesn't wake, or the app won't install over USB.</b></summary>

When `agent.log` keeps saying `failed to wake phone … ADB exited with code 255` while the phone stays connected, or
adb reports `Injecting to another application requires INJECT_EVENTS permission`, MIUI is probably blocking input and
settings changes over adb: turn on *Developer options › USB debugging (Security settings)* and **restart the phone**;
the switch has no effect until then. (Code 255 alone can also mean the USB connection dropped; see the next entry.) MIUI may ask you to sign in to a Mi account to turn it on.

When an install over USB ends with `INSTALL_FAILED_USER_RESTRICTED: Install canceled by user`, either MIUI asked
for a confirmation on the phone and nobody answered it in time, or installs over USB are restricted on the phone
(*Install via USB* alone doesn't lift that; look for *USB installation management* or a similar entry in MIUI's
security or permissions settings, as the name varies by version). Install again and confirm on the phone, or copy the APK to
the phone (`adb push PhoneBox-<version>.apk /sdcard/Download/`, with `-s <serial>` from `adb devices` when more
than one device is connected), check it against the release's
`SHA256SUMS-<version>.txt`, and install it
from the phone's file manager.
</details>

<details><summary><b>The phone keeps dropping off USB.</b></summary>

The panel carries on over Wi-Fi when Wi-Fi is on, and **Settings › General › Phone connection** says what the phone
itself sees: if it is charging but has no USB data connection, the cable or the port only carries power — try another
cable, or a port straight on the computer instead of a hub or a front-panel port. Updates of the phone app need USB.

On some Samsung phones the USB data link restarts each time charging stops, starts or changes speed, and adb sees
the phone go away for a few seconds. **Protect battery** (charging stops at 85 % and starts again below it) does
this every few minutes, and fast charging can too. Turning Protect battery off made the drops rare on a Galaxy A31
(Android 11), but not gone ([#410](https://github.com/ersinkoc/phonebox/issues/410)); there, Wi-Fi with the phone on
a charger of its own works without drops.
</details>

<details><summary><b>Some widgets show "—" or "No data".</b></summary>

GPU values come from IORegistry on Apple silicon. CPU temperature and power are not available on macOS.
GitHub needs `gh auth login`, quotas and sessions need Claude Code / Codex to have been used on this Mac.
</details>

<details><summary><b>On Android 5 or 6, the weather says "Weather unavailable".</b></summary>

The weather and air quality come straight from Open-Meteo over HTTPS, and Android before 7.1.1 doesn't trust the
certificate authority its certificate chains to (Let's Encrypt's ISRG Root X1). Download `isrgrootx1.pem` from
[letsencrypt.org/certificates](https://letsencrypt.org/certificates/), rename it to `isrgrootx1.crt`, and install it
under **Settings › Security › Install from device storage**. The panel itself talks to the computer and is not
affected. Thanks to [phongnguyen2277](https://github.com/phongnguyen2277) for finding this (#184).
</details>

<details><summary><b>On an x86 tablet the panel asks for a newer WebView, and the Play Store has none.</b></summary>

Some older tablets have an Intel (x86) processor, such as the Galaxy Tab 3 10.1 (GT-P5200). On the one we tried, the
Play Store offered no WebView or Chrome newer than 101, below the 105 the panel needs to scale widgets. On a rooted
device running LineageOS 14.1 (Android 7), LineageOS's own x86 WebView can replace the system one:

1. Take `webview.apk` from the commit with
   [WebView 119.0.6045.134](https://github.com/LineageOS/android_external_chromium-webview_prebuilt_x86/tree/91c9fde9772f760daebb73402e5f3dce9808f427)
   (the APK is stored with Git LFS). 119 is the last Chromium for Android 7: from 120 on, WebView needs Android 8.0
   (API 26), and the newer builds on that repository's default branch will not run on Android 7.
2. Keep a copy of `/system/app/webview/webview.apk`, put the new APK in its place and restart the tablet.
   `adb install -r` cannot do this, because the new APK is signed with a different key than the system one.
3. On Android 7 to 9, Chrome can be the active WebView, and then replacing the system one changes nothing. Open
   **Developer options › WebView implementation**, pick *Android System WebView* (or disable Chrome), and check that
   the version is 105 or later under **Settings › Apps › Android System WebView**; the panel's update notice also
   goes away.

This worked on a GT-P5200 with LineageOS 14.1 (Android 7.1.2), where Chrome 101 is installed next to it. Without root
there is no newer WebView for these devices.
</details>

<details><summary><b>I want the volume keys to change the phone's volume.</b></summary>

Turn off **Settings › General › Display › The phone's volume keys switch pages**.
</details>

<details><summary><b>The update was not installed on the phone.</b></summary>

Automatic app updates need USB or Wi-Fi ADB (Android installs them through adb without a prompt); over PhoneBox's own
Wi-Fi link, tap the update notice on the panel and confirm the install on the phone. Updates also need to be signed with the same
key as the installed app — if you built the app yourself, keep using your own release key.
</details>

<details><summary><b>Can I use it without root?</b></summary>

Yes. PhoneBox needs no root on the phone and no admin rights on the Mac.
</details>
