<p align="center"><img src="agent/PhoneBox.Agent/phonebox.ico" width="72" alt="PhoneBox icon"></p>

<h1 align="center">PhoneBox</h1>

<p align="center">
  <b>English</b> ·
  <a href="docs/README.tr.md">Türkçe</a> ·
  <a href="docs/README.de.md">Deutsch</a> ·
  <a href="docs/README.fr.md">Français</a> ·
  <a href="docs/README.es.md">Español</a> ·
  <a href="docs/README.it.md">Italiano</a> ·
  <a href="docs/README.pt.md">Português</a> ·
  <a href="docs/README.pt-BR.md">Português (Brasil)</a> ·
  <a href="docs/README.ro.md">Română</a> ·
  <a href="docs/README.nl.md">Nederlands</a> ·
  <a href="docs/README.pl.md">Polski</a> ·
  <a href="docs/README.ru.md">Русский</a> ·
  <a href="docs/README.el.md">Ελληνικά</a> ·
  <a href="docs/README.vi.md">Tiếng Việt</a> ·
  <a href="docs/README.zh.md">中文 (简体)</a> ·
  <a href="docs/README.ja.md">日本語</a> ·
  <a href="docs/README.ko.md">한국어</a> ·
  <a href="docs/README.id.md">Bahasa Indonesia</a> ·
  <a href="docs/README.th.md">ไทย</a> ·
  <a href="docs/README.uk.md">Українська</a> ·
  <a href="docs/README.hi.md">हिन्दी</a> ·
  <a href="docs/README.cs.md">Čeština</a> ·
  <a href="docs/README.ar.md">العربية</a> ·
  <a href="docs/README.fa.md">فارسی</a> ·
  <a href="docs/README.zh-Hant.md">中文（繁體）</a>
</p>

<p align="center"><strong>Mohamed Tarek’s Edition</strong></p>

<p align="center">
  <a href="https://github.com/MohaMedTArEk912/phonebox/releases/latest"><img src="https://img.shields.io/github/v/release/MohaMedTArEk912/phonebox?label=Download&color=196c46" alt="Download latest release"></a>
  <a href="https://github.com/MohaMedTArEk912/phonebox/actions/workflows/auto-release.yml"><img src="https://github.com/MohaMedTArEk912/phonebox/actions/workflows/auto-release.yml/badge.svg" alt="Auto Release"></a>
</p>

I use PhoneBox to keep PC controls within reach while my Android phone doubles as a full-screen lyrics display. I can change the mix, switch tracks, or customize the display from a second phone using the web app.

This is my fork of [PhoneBox by Ersin Koç](https://github.com/ersinkoc/phonebox). I maintain the Studio interface, audio tools, and Windows and Android releases here.

## Download my build

[Latest release](https://github.com/MohaMedTArEk912/phonebox/releases/latest) · [All versions and release notes](https://github.com/MohaMedTArEk912/phonebox/releases)

Open **Assets** on the release page. Use the same version for the Windows agent and Android app.

| Device | Choose | How to start |
| --- | --- | --- |
| Windows x64 | `PhoneBox-<version>-win-x64-setup.exe` | Run the installer and leave **Start PhoneBox now** checked. |
| Windows x64, portable | `PhoneBoxAgent-<version>-win-x64.zip` | Extract the ZIP and run `PhoneBoxAgent.exe`. |
| Android | `PhoneBox-<version>.apk` | Install the APK or use the agent’s USB installation option. |
| iPhone or browser | Web app (PWA) | Pair through the browser QR code. On iPhone, use Safari’s **Share → Add to Home Screen**. |

Each release includes `SHA256SUMS-<version>.txt`. To check a download, run `Get-FileHash .\filename.exe -Algorithm SHA256` in PowerShell with the actual filename and compare the result with its entry.

## What I changed

The visual editor includes **171 widgets** and **36 templates**. Start with a template, resize the widgets, and preview your layout before saving.

| Feature | How I use it |
| --- | --- |
| Lyrics Studio | Mix Classic, Brat, or Focus text with wallpaper, pure black, ambient blur, or a moving three-photo canvas. Adjust the size, alignment, and timing from the PWA. |
| Android display | Show lyrics edge to edge and lock navigation to keep the controls out of the way. |
| Audio mixer | Adjust apps with vertical faders on a black background. Tap an icon to mute it. Muted channels turn red. |
| Phone speakers | Assign left and right channels to different phones. The browser player supports iPhone audio activation and retries the PC audio stream. |
| Spotify | Control the PC player from a shared dashboard on Android and the web. |
| PWA updates | Use **Reload/Update PWA** to refresh cached files after an agent update. |

## Pair your first device

1. Start the Windows agent. Double-click its tray icon or open [local settings](http://127.0.0.1:8765) on the PC.
2. For wireless access, open **General → Wi-Fi & Tailscale**, enable wireless connections, save, and restart the agent. Keep both devices on the same trusted network.
3. Choose **Pair a phone over Wi-Fi** for Android or **Pair browser** for the web app. Scan the corresponding QR code and confirm the pairing prompt.
4. Start playback on the PC and open **Lyrics** on Android. Open the same page in the paired web app to control the display.

For a wired Android connection, enable USB debugging, connect a data cable, and approve the computer on the phone. See the [setup guide](docs/SETUP.md) for troubleshooting. Use the downloads above for this fork.

## Releases and development

[Version 0.13.4.8](https://github.com/MohaMedTArEk912/phonebox/releases/tag/v0.13.4.8) adds a scrollable web controller with preset thumbnails, a live style preview, and Apply and Revert controls. If a save fails, your draft stays available for another attempt.

[Version 0.13.4.7](https://github.com/MohaMedTArEk912/phonebox/releases/tag/v0.13.4.7) merges upstream 0.13.4 with my Studio interface, hybrid lyrics controls, mixer, and phone speaker changes.

The [release workflow](.github/workflows/auto-release.yml) builds the installer, portable agent, APK, and checksums on qualifying pushes to `main`. The fourth version number comes from the workflow run. Documentation-only changes skip the release build.

[User guide](docs/GUIDE.md) · [Appearance](docs/APPEARANCE.md) · [Development](docs/DEVELOPMENT.md) · [Privacy](PRIVACY.md) · [Security](SECURITY.md)

## Credits and license

Maintained by [Mohamed Tarek](https://github.com/MohaMedTArEk912). Thanks to Ersin Koç and the [upstream contributors](https://github.com/ersinkoc/phonebox/graphs/contributors) for the original PhoneBox project. Distributed under the [MIT License](LICENSE).
