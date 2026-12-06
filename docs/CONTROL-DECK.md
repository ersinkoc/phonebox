# Control Deck

The Control Deck is the group of phone widgets that act on the computer: media and music, soundboard and radio, shortcuts,
tasks and development servers, focus profiles and GitHub workflows. This fork's desktop agent runs on macOS only, so this
page states what works there and what does not. A catalog entry or demo is not proof of a native integration; the agent
reports an unavailable control as unavailable instead of faking success.

## What works on macOS

| Area | Behavior on macOS |
|---|---|
| Volume | One control for the system output's master volume and mute. |
| Application volume | macOS 14.2 and later: each application playing audio gets its own volume and mute (Application mixer, Application volume), through Core Audio process taps with no virtual audio driver. The first change asks for **System Audio Recording** (System Settings > Privacy & Security > Screen & System Audio Recording); until it is allowed nothing is changed, and the phone says what to allow. A changed application follows the selected output and keeps its level when the output changes or the application stops and starts playing; at 100 % and unmuted it goes back to its normal path, and quitting the agent puts every application back. |
| Music | Now playing, transport, seek, media keys, Spotify (PKCE sign-in, queue, favorites, playlists), lyrics, and the music sleep timer (pauses the selected player). |
| Soundboard and radio | Played on the Mac through `ffplay`, `mpv` or `vlc`/`cvlc` (whichever is installed), plus `afplay` for local soundboard files. Radio targets are direct HTTP(S) audio streams or HLS (`.m3u8`) manifests, not playlist webpages. |
| Shortcuts and keys | Executable, folder, text and macro shortcuts, keys, snippets, projects, focus profiles and presentation bindings (PowerPoint or LibreOffice). |
| Development | Build/test tasks and development servers, Docker, and GitHub workflow dispatch through `gh`. |

## Not available on macOS

These deck features have no macOS implementation. Their widgets show as unavailable, or their controls report that the
integration is unavailable.

- Application output routing. (Per-application volume and mute work: see above.)
- Per-device controls: microphone volume/mute, input and output selection, channel balance, push-to-talk, audio
  profiles and audio ducking. Only the system output's master volume is controlled.
- Audio levels and the spectrum visualizer.
- **Listen to PC audio**: the Mac's output is not captured.
- Display brightness, display profiles and power plans.
- The music sleep timer's volume fade (it still pauses the player).
- Computer services, virtual desktops, window layouts, and the power and lock/display widgets, which depend on
  platform actions that macOS does not implement.
- The external mixer (Voicemeeter).

The MIDI and OSC control kinds and the meeting shortcuts are hidden: their engine remains in the agent, but they are not
offered in the catalog or settings of this fork.

## Setup

1. Open desktop settings and create any executable, folder, text or macro shortcuts in **Deck**.
2. Open **General → Control Deck**, add bindings, choose a kind and enter the target described by the inline hint.
   A binding ID identifies the control; executable paths, arguments and credentials are not sent to the phone.
3. Add a template or individual widgets under **Pages**, enable needed control permissions, then Save. Template
   creation does not install external applications or create executable bindings automatically.
4. For the soundboard and radio, install a player once, for example `brew install ffmpeg`, `mpv` or VLC.

Turn on **Show media sources** in the Media remote widget options to put a source picker in its header.
It shares the standalone **Media sources** selection. Tapping a badge selects a player. Playback continues in its current
state. The picker hides for a pinned player or when fewer than two players are available. The Control Deck lists only one
current player on macOS, so the picker does not appear there.

The music sleep timer pauses the selected player after its countdown. Soundboard files and radio streams play on the
computer; if no player is installed, the control reports that it needs `ffplay`, `mpv` or VLC.

## Optional integrations

| Integration | Computer setup | Feedback and limits |
|---|---|---|
| Spotify | Create an app in the Spotify Developer dashboard, save Client ID, click Connect, register the exact loopback redirect address, then follow the sign-in link | PKCE; credentials stored next to config in a private token file. No automatic browser login during polling. Playback depends on Spotify account/API permissions and an active player. Since February 2026 Spotify runs a new app in Development Mode, in which the app's owner needs Spotify Premium and every account that connects must be listed under User Management in the app's dashboard (at most five); otherwise every request answers HTTP 403, and the card shows Spotify's reason. |
| GitHub workflows | Install/sign in to `gh`; configure owner/repo, workflow filename and optional ref | Dispatch success means accepted by GitHub CLI, not a completed workflow. |
| Docker | Configure the existing Docker integration and widget control permissions | Existing container controls remain available; no duplicate daemon or account is introduced. |

Tasks and development servers use executable shortcut IDs. Only processes launched by that binding are stopped;
output is bounded to the latest 64 KiB and readable only from desktop settings. Task timeout is thirty minutes;
development-server timeout is twenty-four hours. Foreground shortcuts type/send keys to the current application;
configure application/global shortcuts appropriately. Presentation bindings target PowerPoint or LibreOffice.

## Connection behavior

Listening to PC audio does not exist on macOS, so the deck streams no audio to the phone. All control requests keep the
existing USB/LAN authentication boundaries. Spotify sign-in and private task output are not exposed over LAN. Long control
POSTs have a thirty-second phone timeout; after a submitted command loses its response, the app reports an unknown
result rather than retrying a possibly non-idempotent action over Wi-Fi.

## Boundaries

- Phone requests identify configured actions and resources. Executable commands, local file paths and credentials
  stay on the computer.
- Optional integrations expose their setup and capability state. Missing devices/accounts are not represented by
  fabricated values or successful no-op actions.
- Destructive power actions require an explicit hold/confirmation interaction and are not implemented on macOS.
- Live validation must preserve the user's active work and restore temporary audio changes.

## Verification

```sh
dotnet test agent/PhoneBox.Agent.Tests
cd tools/ui-tests && npx playwright test
```

For publication, follow [RELEASING.md](RELEASING.md). Unit tests, preview data and catalog entries do not replace
checking the downloaded macOS build and the physical phone.
