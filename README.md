<p align="center"><img src="agent/PhoneBox.Agent/phonebox.ico" width="72" alt="PhoneBox icon"></p>

<h1 align="center">PhoneBox</h1>

<p align="center">
  <b>English</b> ·
  <a href="docs/README.es.md">Español</a>
</p>

<p align="center"><b>Turn an old Android phone into a desk panel for your Mac.</b><br>
Mac stats, AI coding sessions, music and touch controls over USB or Wi-Fi.<br>
No root, PhoneBox account or cloud service required.</p>

> **About this fork.** This is a personal, macOS-focused fork of [ersinkoc/phonebox](https://github.com/ersinkoc/phonebox),
> trimmed to what I use. The desktop agent runs on macOS only; Windows and Linux builds and installers were removed, as
> were several integrations (see the [changelog](CHANGELOG.md)). The product and code keep the name PhoneBox.

<p align="center">
  <a href="#quick-start"><b>Quick start</b></a> ·
  <a href="https://github.com/juandf/PhoneDeck"><b>This fork</b></a> ·
  <a href="https://github.com/ersinkoc/phonebox"><b>Upstream project</b></a>
</p>

<p align="center"><img src="docs/hero-0.6.png" width="900" alt="PhoneBox on three phones showing automation, home and planner pages"><br>
<sub>Example layouts with demo data.</sub></p>

PhoneBox pairs a full-screen **Android app** with a small **desktop agent** for macOS. Build your panel in a
browser-based visual editor: **119 widgets**, **29 templates**, multiple pages and a live preview. Connect several
phones with their own layouts, or switch one phone between paired computers.

## What you can do

| Use it for | What appears on the phone |
|---|---|
| **Mac monitoring** | CPU, GPU, RAM, disks, network and ping; charts, system info and process controls (including killing processes) |
| **Music** | Now Playing with media keys, Spotify, lyrics, internet radio and a soundboard |
| **AI coding** | AI quotas and reset times, local AI agent sessions and alerts, GitHub reviews and CI status |
| **Touch controls** | Quick-action deck: app and URL shortcuts, key combinations and macros, through [Control Deck](docs/CONTROL-DECK.md) |
| **Everyday use** | Clocks, calendar, weather, finance, timers, agenda, Slack mentions, notes and checklists; deep work and focus; DevOps widgets |

Tap an AI session for its details. Opt in to permission prompts to answer them from the phone where the agent
supports it. Optional [CodexBar integration](docs/GUIDE.md#widgets) adds quota providers and a cost overview.

Per-application volume and mute work on macOS 14.2 and later through Core Audio process taps, with no virtual audio
driver; the first change asks for the System Audio Recording permission. Some features never worked on macOS,
upstream included: application output routing, the spectrum visualizer, "Listen to PC audio" and monitor brightness.

MIDI pads, OSC pads and meeting widgets (and their control kinds) are hidden from the widget catalog and settings;
their engine is still in the code. The interface is available in English and Spanish.

## Quick start

You need an **Android 5+ phone** (Android 6 or later recommended) and a Mac. USB uses a data cable and USB debugging;
Wi-Fi pairing works without either. Release agents include .NET, so you do not need to install the runtime.

### 1. Install the desktop agent

Run as your own user on the Mac:

```sh
curl -fsSL https://raw.githubusercontent.com/ersinkoc/phonebox/main/setup.sh | bash
```

Setup downloads the latest release, checks its SHA-256 checksum, offers missing dependencies and start-at-login,
and opens the settings at <http://127.0.0.1:8765>. It can also install the Android app over USB.
Run setup again to update or repair the installation while keeping settings and pairings.
Read the script before running it: [setup.sh](setup.sh). The [installation guide](docs/SETUP.md) covers options,
install paths, troubleshooting and uninstalling.

### 2. Connect the phone

| USB | Wi-Fi only |
|---|---|
| Enable **Developer options → USB debugging**, connect a data cable and accept the phone's authorization prompt. Let setup install the app, or use **Install the phone app** under **Settings → General → Phone connection** (shown when the phone doesn't have it). | Install the APK from the [latest release](https://github.com/juandf/PhoneDeck/releases/latest). Wi-Fi is off by default: open the settings page (menu bar icon, or `http://127.0.0.1:8765`), turn on **General → Wi-Fi & Tailscale → Let the phone connect without the USB cable**, click **Save**, then **Restart to apply** at the top. Choose **Pair a phone over Wi-Fi**, scan the pairing QR code and confirm the matching check code. |
| Wakes and opens the panel on connection; supports app updates over adb. | No adb or developer options needed; tap the update notice on the panel to update the app over Wi-Fi. |

The phone app is not in any app store; it comes only from releases. It runs on Android 5.0 and newer. An experimental
iOS companion (SwiftUI, built from source with Xcode) is documented in [ios/PhoneBox](ios/PhoneBox/README.md); it
does not implement the Android-only panel features.

For automatic USB/Wi-Fi fallback, enable Wi-Fi and connect the phone over USB once.
[Connection details and Tailscale setup →](docs/SETUP.md#wi-fi--tailscale)

### 3. Make it yours

Open <http://127.0.0.1:8765> (or use the menu bar icon). Under **Pages**, choose a template, drag and resize
widgets, then **Save**. Use **Live preview** to see unsaved edits with live data.
Swipe, tap the page dots or use the phone's volume keys to move between pages.

## Pages & templates

Start from one of the 29 templates, then adapt the 12 × 6 grid to your phone. Portrait and landscape layouts are
supported. Smart Stack puts up to 12 widgets in one slot.

| Home | AI sessions |
|---|---|
| ![Clock, weather, media and PC metrics](docs/screenshots/home.png) | ![Coding sessions and GitHub activity](docs/screenshots/work.png) |
| **System** | **Layout editor** |
| ![CPU, GPU, memory and network charts](docs/screenshots/system.png) | ![Pages and widget settings in the visual editor](docs/screenshots/settings-editor.png) |

Screenshots use demo data and come from upstream, so they may show features removed in this fork.
[Browse the template gallery and widgets](docs/GUIDE.md#pages--templates).
Change fonts, size, spacing, corners and surfaces globally or for one page or widget with the [appearance guide](docs/APPEARANCE.md).

## Platform support

The desktop agent targets **macOS** (Apple silicon and Intel) and shows a menu bar icon (PhoneBox.app) plus browser
settings. GPU data comes from Apple silicon when macOS exposes it, and from discrete AMD GPUs and eGPUs on Intel
Macs. Media uses `nowplaying-cli`, with a Spotify / Music fallback. The phone app runs on Android 5 and later.

Widgets depend on the host's hardware, installed tools and permissions. Advanced Control Deck features have
[their own requirements](docs/CONTROL-DECK.md).

## Documentation

Some guides below were written for upstream and may still mention removed platforms or integrations.

| Guide | Contents |
|---|---|
| [Installation and connections](docs/SETUP.md) | Setup options, USB, Wi-Fi, Tailscale, updates, uninstall and troubleshooting |
| [User guide](docs/GUIDE.md) | Template gallery, widgets, AI integrations, editor, webhooks and automation rules |
| [Appearance](docs/APPEARANCE.md) | Fonts, surfaces, presets, inheritance and live preview |
| [Control Deck](docs/CONTROL-DECK.md) | Media, shortcuts, tasks, protocols and platform limits |
| [Slack widget](docs/SLACK.md) | Connecting Slack, what the widget shows and what stays private |
| [GitHub Copilot CLI](docs/COPILOT-CLI.md) | A Copilot CLI session's state on the panel, through its hooks and the webhook API |
| [Development](docs/DEVELOPMENT.md) | Architecture, local demo, builds, tests, widget sources and isolated agent runs |
| [Contributing](CONTRIBUTING.md) | Contribution scope, review expectations, privacy and required checks |
| [Changelog](CHANGELOG.md) | Release history and unreleased changes |
| [Release checklist](docs/RELEASING.md) | Maintainer build and publication workflow |

## Security & privacy

The desktop settings server listens on `127.0.0.1:8765`. USB reaches the agent through `adb reverse` on a loopback
port of its own, over TLS pinned like Wi-Fi, with a key the phone app makes and the agent reads over adb.
Optional Wi-Fi uses HTTPS on port 8766 with a pinned certificate and a paired key. Settings and pairing endpoints
stay local. The phone requests configured actions by ID; commands and integration credentials stay on the computer.

PhoneBox has no telemetry, analytics or accounts of its own. Optional widgets and integrations contact external
services for weather, quotas, GitHub and other data, and the agent checks GitHub for updates.
The [privacy policy](PRIVACY.md) lists outbound connections and how to disable them.
Read the [security details](docs/GUIDE.md#security--privacy). To report a vulnerability, follow [SECURITY.md](SECURITY.md).

## Development

The agent uses **.NET 10**; the Android app uses **Kotlin and a WebView** with plain JavaScript widgets. The
optional iOS app is SwiftUI + `WKWebView` and reuses the Android panel assets; see
[ios/PhoneBox/README.md](ios/PhoneBox/README.md).
For Android builds, install **JDK 17** and **Android SDK Platform 35** (the SDK the app is built with; the app itself
runs on Android 5.0, API 21, and later).
Preview the panel and editor from source with Python 3, using simulated data:

```sh
python3 tools/demo-server.py
```

Open <http://127.0.0.1:8790/panel/> or <http://127.0.0.1:8790/settings/>.
See [development commands](docs/DEVELOPMENT.md#development) for running the agent, building the APK and testing changes.

## Credits

PhoneBox is created by [ersinkoc](https://github.com/ersinkoc) and its contributors; this fork keeps the MIT license
and the upstream history. See [ersinkoc/phonebox](https://github.com/ersinkoc/phonebox).

## License

[MIT](LICENSE)
