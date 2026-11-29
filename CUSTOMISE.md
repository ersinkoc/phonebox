# Your PhoneBox customisations

This copy of PhoneBox has a few changes on top of the upstream project (see the `customise` branch's commit), plus
setup notes for features PhoneBox already had.

## 1. Now Playing volume changes only the app that plays (code change)

The Now Playing widget's slider and mute button used to change the whole PC's master volume. They now change the
playing app's own volume in the Windows volume mixer: Chrome for a YouTube video, Spotify for Spotify, Edge, Firefox,
VLC and so on. If the app that plays has no session in the mixer (or the player can't be matched), the slider falls back
to the master volume as before. The separate **Volume** (PC) widget still controls the master volume on purpose.

Files: `ControlDeck.MediaVolume.cs`, `Program.cs` (`POST /api/media/volume`, `mediaAudio` in the state),
`Models.cs`/`MediaMonitor.cs` (the player's app id), `widgets/basic.js`. Tests: `MediaAppVolumeTests.cs`.

## 2. Phone notifications widget (code change)

New widget **Phone notifications** (`phone-notifs`, category *Web & data*). It shows the phone's own recent
notifications on the panel, since the full-screen panel hides them otherwise.

1. Install the rebuilt APK on the phone.
2. Add the widget to a page in the editor (`http://127.0.0.1:8765` › Pages).
3. On the phone, tap the widget (it says *Tap to set up*): turn on **Show notifications**, tap **Allow notification
   access**, switch PhoneBox on, and in the app list pick **WhatsApp**, **Telegram** and **Instagram**.

The notifications are kept in memory on the phone only (last 30), and one that is read or dismissed leaves the list.
Optional: the widget's *Only these apps* option takes package names, e.g.
`com.whatsapp, org.telegram.messenger, com.instagram.android`.

Files: `PanelNotifications.kt`, `PhoneNotificationListener.kt`, `MainActivity.kt` (`phoneNotifications` bridge call),
`main.js`, `widgets/pc.js`, `widgets.json`.

## 3. Discord mute / unmute with its state (already in PhoneBox)

Use the **Discord current channel** widget (`discord-bar`): its mic button shows muted or unmuted, plus deafen and
leave. One-time setup (about 5 minutes) is in [docs/DISCORD.md](docs/DISCORD.md): create a Discord application, paste
its Client ID and secret in Settings › General › Discord, authorize once, then turn on the widget's **Control** option.

## 4. Spotify playlists on a Free account (setup only)

Since February 2026 Spotify's Web API only works for apps whose owner has **Premium**, so PhoneBox's built-in Spotify
queue/playlist controls can't connect with a Free account. What works on Free:

- **Playlist buttons:** in Settings › Shortcuts add one shortcut per playlist whose command is the playlist's Spotify
  URI, e.g. `spotify:playlist:37i9dQZF1DXcBWIGoYBM5M` (in Spotify: playlist › ⋯ › Share › Copy link, then take the ID
  after `/playlist/`). Put them on a page with a Shortcuts widget. A tap opens that playlist in the Spotify desktop app;
  press play there. Spotify Free doesn't let other programs start a specific song by themselves.
- **Now Playing** still shows the song and controls play/pause, next, previous and (now) Spotify's own volume.

## 5. Claude projects (setup only)

claude.ai projects have no public API and claude.ai refuses to load inside other apps, so the panel can't list them.
Add a shortcut whose command is `https://claude.ai/projects` to open them on the PC with one tap. What PhoneBox shows
natively is your local Claude Code sessions (Sessions widgets) and your Claude usage limits (AI quotas widget).

## 6. Game and work tools (code change)

New widgets (Settings › Pages, category *Computer*), already placed on the **Game tools** and **Desk** pages:

- **Game mode**: one tap sets the fastest power plan (Ultimate, else High performance), closes the apps listed in its
  *Close these apps* option (none by default, a polite window close, never a kill) and turns the phone to the Gaming
  page. Tap again to restore the previous plan. Windows Focus / Do Not Disturb has no supported API, so it is not touched.
- **Game server ping**: ping, jitter and loss to the hosts in its *Servers* option.
- **FPS counter**: needs Intel PresentMon (github.com/GameTechDev/PresentMon releases, MIT). Put `PresentMon*.exe` in
  `%LOCALAPPDATA%\PhoneBox\tools`. Reading frame events needs the agent to run as administrator, or your account in the
  *Performance Log Users* group (then sign out and in).
- **Mouse DPI** (Logitech, HID++): shows the DPI and preset buttons. It only changes the working DPI, never the mouse's
  memory. In onboard-profile mode (G HUB › the mouse › *On-board memory mode* on) it is read-only: turn that off in G HUB.
- **Clipboard history**: the last 10 copied texts, in memory only, and only while the widget is on an enabled page.
  Copies a password manager marks private are skipped. Tap one to paste it again.
- **Local music**: plays a folder (blank = Music) in the default player through a temporary playlist, so Now Playing
  controls it. Play from a track, queue tracks (+), play the queue, or shuffle.

Pages added in config (backup: `%APPDATA%\PhoneBox\config.before-gaming-work.json`): **Gaming**, **Work**, **Game tools**,
**Desk**; rules: Gaming page while a game runs, and a notification when the mouse or headset battery is at 20% or lower.
## 7. CS2 live match and game sessions (code change)

- **CS2 live match** (on the Gaming page): map, score, round, bomb, your health, armor, money, K/A/D, kills this round
  and the weapon in hand. It uses Valve's official Game State Integration (the feed tournament overlays use, safe with
  VAC): once the widget is on an enabled page, the agent writes `gamestate_integration_phonebox.cfg` into CS2's
  `game\csgo\cfg` folder with a token only it knows, and CS2 posts the match to `127.0.0.1` only. Restart CS2 once.
- **FPS counter** additions: a one-minute FPS graph (on a card tall enough), how long the game has been running, an
  optional break reminder (widget option, off by default) and, when the game closes, a summary: play time, average FPS
  and 1% low. Kept in memory only.
- Already in PhoneBox, so not built again: low battery alerts (the "Mouse or headset battery low" rule, threshold in the
  rule), the Pomodoro timer (Work page) and CPU/GPU temperature and load (GPU details, Metric tiles).
## Building

- Agent (Windows): `scripts\build.ps1`, or `dotnet run --project agent\PhoneBox.Agent`.
- Tests: `dotnet test agent\PhoneBox.Agent.Tests --filter MediaAppVolumeTests`.
- Phone app: `cd android` then `gradlew assembleDebug`, and install `android\app\build\outputs\apk\debug\*.apk`.
