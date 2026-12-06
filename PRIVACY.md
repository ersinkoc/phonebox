# Privacy policy

PhoneBox has no accounts, no servers of its own, no telemetry, no analytics and no crash reporting. The project never
receives any data from you. This page lists every place the agent (on your computer) and the Android app (on your
phone) connect to, so you can see exactly what leaves your machine and turn it off.

Last updated: 2026-12-05. This is the privacy policy of a personal fork, trimmed to a macOS-only desktop agent with the Android and iOS phone apps. It was written from upstream PhoneBox 0.9.30, and integrations this fork no longer has are not listed.

## What stays on your devices

- **Settings and layouts**: `config.json` in `~/Library/Application Support/PhoneBox`, plus `data.json` (pushed values and notifications) next to it.
  These files are readable only by your user (0600). The local settings API gives the keys and tokens
  in them (the Wi-Fi and webhook keys and Spotify) only to the
  settings page in your browser; other requests get the settings without them. This is not a login: a program running on
  this computer can imitate the page (see [SECURITY.md](SECURITY.md)). Private addresses you enter (calendars, feeds,
  cameras with their passwords) and your shortcuts' commands are not left out.
- **Slack token**: the user token of your own Slack app is stored in `config.json` on this computer. It is write-only: the
  settings page never gets it back, and it is never sent to the phone, written to the log or shown in an error. The
  unread messages the agent reads with it stay in memory only, never in a file or the log. The phone gets their text
  only while a Slack widget has **Show message text** on (off by default). With a Slack widget's toast option on (off by
  default), each new item's sender and conversation names (never the text) go to every connected phone as a toast (two
  or more at once: one toast with their number, up to two sender names and the number of other senders), and the phone
  keeps its last 30 toasts.
- **Last Claude quota reading**: `claude-quota.json` next to the log (usage percentages and reset times, no token),
  so the panel can show the last values after a restart, and `claude-quota-schedule.json` (when the next check may
  run, the last error message and, after Anthropic refused a token, a 16-character hash of that token, never the token
  itself), so a restart doesn't ask Anthropic again sooner than it should. Both files belong to the agent; other
  scripts shouldn't write files of their own under these names.
- **Log**: `agent.log` in `~/Library/Application Support/PhoneBox`.
- **Phone app**: caches (weather, rates, widget state) and the keys to your paired computers in its own app storage,
  which is left out of Android's cloud backup and device-to-device transfer (a new phone is paired again). The app asks for `INTERNET`,
  `VIBRATE` and `ACCESS_NETWORK_STATE` (only to tell which network is Wi-Fi when the Wake button sends its packet; Android
  grants it without a prompt), and for the microphone (`RECORD_AUDIO`) only when a Dictation widget's button is tapped for
  the first time. It holds `REQUEST_INSTALL_PACKAGES` for one thing: when you tap the status line's update notice on a
  phone that is not on USB, it gets the newer app from your computer over the paired connection and hands it to
  Android's installer, which asks you to allow PhoneBox to install apps and to confirm each install. The phone itself
  contacts no other server: the agent fetches the APK from the same GitHub release as the update check (`github.com`,
  which redirects the download to `release-assets.githubusercontent.com`; the hosts of the Update check row,
  no new host) while an app update is pending, or when the phone first asks for it, checks it against the release's
  SHA256SUMS and hands out only a file that matches.
  For the phone bridge's clipboard sharing (off until you turn it on in the app's Phone bridge screen)
  it also holds `FOREGROUND_SERVICE` and `FOREGROUND_SERVICE_SPECIAL_USE` (a service with a visible notification keeps
  the connection to your computer), `POST_NOTIFICATIONS` (so that notification can show, asked when you turn the
  switch on) and `RECEIVE_BOOT_COMPLETED` (to start that service again after a restart; the receiver is switched off,
  and the app does not start at boot, while the bridge is off). Notification forwarding uses Android's **Notification
  access**, which you grant in Settings. On Samsung phones Android may also ask for **Contacts** so PhoneBox can resolve
  a caller's number as described below. PhoneBox requests no SMS, call-log or phone-state permission for forwarding and lists
  launchable apps so you can choose which ones to send.
- **Computer data shown on the panel** (CPU, GPU, memory, disks, processes, media, volume, AI coding sessions and
  quotas, Docker / Podman) is read locally and goes only to your phone: over the USB cable (`adb reverse` to
  `127.0.0.1`, with a key only the PhoneBox app has) or, after pairing, over Wi-Fi / Tailscale with a pinned certificate and a key.
- **ADB over Wi-Fi** (Settings › Phone connection › Wi-Fi ADB, Android 11 or later): the agent runs `adb pair` or
  `adb connect` with the IP address and port you enter (an address on your network or Tailscale; host names and internet
  addresses are refused), and adb then talks to the phone's Wireless debugging port. The six-digit pairing code goes to
  the local adb process on standard input: PhoneBox does not save it, log it or send it anywhere else, and it is not in
  any command line. adb keeps the pairing itself (in your user's `.android` folder, as for USB debugging), and while
  mDNS discovery is on in adb (the default in current Platform Tools) it can reconnect to the paired phone by itself,
  without another press of **Pair** or **Connect**. The agent never sets up or updates a phone that adb reaches over the
  network, by address or by mDNS name, unless **Settings › Phone connection › Phone to use** names exactly that adb
  serial; USB phones are used as before. To stop, turn Wireless debugging off on the phone, or remove this computer
  under *Paired devices* there.
- **Claude Code conversation** (off by default): with Settings › Claude Code › "Show the conversation on the phone" on,
  tapping a Claude Code session in the sessions widget asks the agent for its last 30 messages (your prompts and
  Claude's replies, each cut at 4000 characters) and its last 12 steps. The agent reads them from that chat's file in
  `~/.claude/projects` and sends them only to your phone, only for a session that is running, and only while the
  details are open. A step is the tool name plus a file name, the program a command starts with (never the command
  line) or a web host; tool output, thinking and file contents are never sent. Nothing is stored on the phone or the
  computer. With the switch off the agent refuses the request and no prompt or reply text is sent.
- **Reply from the phone** (off by default): *Install hook* adds a `Stop` hook to Claude Code that sends the agent, on
  `127.0.0.1` only, the end of each turn: the session id and folder, and Claude's last reply when Claude Code includes
  it. The hook is there whether the option is on or off; with it off the agent drops what the hook sent at once, and
  no card is shown. *Remove hook* takes the hook out, which stops this local transfer too. With Settings › General ›
  "Reply from the phone when Claude Code finishes a turn" on, the phone gets a card with the project, and Claude's last
  reply only while "Show the conversation on the phone" is also on. What you type goes from the phone to the agent and
  back to Claude Code as the hook's answer, on this computer only. Nothing is stored or logged.
- **Answer Claude Code's questions** (off by default): with Settings › General › "Answer Claude Code's questions on
  the phone" on, a Claude Code question (the `AskUserQuestion` tool, through the permission hook) that has one question
  and one set of choices is shown with its choices as buttons. The phone gets the question, the choices and their
  descriptions, which it already showed as text. The choice you tap goes from the phone to the agent and back to Claude
  Code as the hook's answer, on this computer only. With "Also type your own answer on the phone" on too, the phone can
  send a typed answer the same way, which Claude Code acts on like a reply. Nothing is stored or logged.
- **Grok sessions** (on, the same as Codex): the agent reads recent metadata under `~/.grok/sessions`
  (or `GROK_HOME`) and `active_sessions.json`. The phone gets the project folder, status, model, reasoning
  effort, token counters and times. Prompts, replies, generated titles, turn summaries and costs are not sent.
  A session shows as working while its turn is still open and a metadata file was written in the last three
  minutes, and as waiting while that turn is sitting on a permission prompt and the Grok process is still
  running. Sessions with nothing written in the last three hours are skipped. This stays on this computer
  except for the same local USB / paired Wi-Fi link as the rest of the panel.
- **Cursor sessions** (off by default; **Settings › General › Cursor sessions**): while enabled, the agent scans recent
  `*.jsonl` files under `~/.cursor/projects/*/agent-transcripts` (about every 30 seconds for discovery) and reads a
  bounded tail of each file to parse the last record's `role` in memory. Only that role and the file times are kept for
  the panel; chat text is never shown, stored or sent. Project labels use the folder basename from Cursor's
  `workspaceStorage/*/workspace.json` `folder` URI (cached about a minute), sent to the phone as the session's project
  name over the same local USB / paired Wi-Fi link as other panel data. Turning the setting off stops the scan.
- **Antigravity sessions** (off by default; **Settings › General › Antigravity sessions**): while enabled, the agent
  scans recent `transcript.jsonl` files under `~/.gemini/antigravity/brain` and `~/.gemini/antigravity-cli/brain`
  (about every 30 seconds for discovery) together with local `annotations/*.pbtxt` metadata and the Antigravity CLI's
  `history.jsonl` workspace basename. Only step types, statuses, timestamps, model names, tool names and token counters
  are kept; prompts, replies, thinking and tool arguments are never shown, stored or sent. Titles reach the phone only
  while **Show Antigravity chat titles on the phone** is also on; otherwise the widget shows the project name or
  `Antigravity`. Turning the setting off stops the scan.
- **Pi sessions** (off by default; **Settings › General › Pi sessions**): while enabled, the agent scans recent
  `*.jsonl` files under `~/.pi/agent/sessions` (or `$PI_CODING_AGENT_DIR/sessions`; a leading `~` there is expanded as
  Pi expands it; about every 30 seconds for discovery) and follows appended records.
  Only the working directory, session id, model and provider names, thinking level, token counters, stop reasons,
  tool names and timestamps are kept for the panel; prompts, replies, thinking and tool arguments are never shown,
  stored or sent. The model context window, when Pi has cached that model in its own model store (the
  `models-store.json` next to the sessions folder; built-in models may not be there), is read from that file. Titles
  reach the phone only while **Show Pi session titles on the phone** is
  also on, and with it off no title is read at all. Turning the setting off stops the scan and forgets what was read.
- **Gentle Shell sessions** (off by default; **Settings › General › Gentle Shell sessions**): while enabled, the
  agent scans recent `*.jsonl` files under `~/.gentle-shell/agent/sessions` (about every 30 seconds for discovery)
  with the same reader and the same fields as Pi sessions, and follows appended records. The model context window is
  read from the `models-store.json` next to that folder. Titles reach the phone only while **Show Gentle Shell session
  titles on the phone** is also on. Turning the setting off stops the scan and forgets what was read, and the two
  switches are independent: turning one off leaves the other's cache alone. When Pi's folder (`PI_CODING_AGENT_DIR`)
  is the Gentle Shell folder, it is read once, as Gentle Shell; with Gentle Shell off it is still read as Pi's, and
  kept, until Pi's switch is off too.
- **Vibe sessions** (off by default; **Settings › General › Vibe sessions**): while enabled, the agent scans recent
  session folders under `~/.vibe/logs/session/unified` (or `$VIBE_HOME/logs/session/unified`; about every 30 seconds
  for discovery) and reads each `listing-summary.json` (with `meta.json` as a fallback), plus the
  `active/<id>.lock.json` files for liveness. Only the session id, title, status, token counters, working directory,
  model and reasoning effort are kept for the panel; the `preview` field, the `journal/` transcripts, tool results and
  any conversation content are never shown, stored or sent. Titles are read only while **Show Vibe session titles on
  the phone** is also on, and with it off no title is kept or sent. Turning the setting off stops the
  scan and forgets what was read.
- **Pi and Gentle Shell permission prompts** (off by default; **Settings › General › AI coding agent permission
  prompts › Pi**): *Install hook* writes a small Pi extension (`phonebox-approvals.ts`) into the extensions folder of
  each agent folder on this computer that already exists (`~/.pi/agent`, or the folder `PI_CODING_AGENT_DIR` names,
  and `~/.gentle-shell/agent`); it never creates one, and a file someone else wrote at that path is left alone. Once
  installed, the extension sends the agent, on `127.0.0.1` only, each `bash`, `write` and `edit` tool call of that
  session: the tool name, its arguments (the command, the file path and its content or the edit) and the working
  folder. Every other tool call makes no request. What reaches the phone is what the card shows: the command, the
  file path and its content or the edit, plus the working folder. The extension posts whenever it is installed and PhoneBox runs; while that agent's switch is
  off, the agent drops the request and no card is shown. What comes back is `{ block, reason }` or nothing: only a
  Deny blocks the call on this computer, and every other answer (Allow, no phone, no answer within the card's seconds,
  PhoneBox closed) leaves the call alone, so the extension can stop a tool but never run one. While a card waits for
  its answer, PhoneBox holds that command or path and the folder in memory only, and drops them when the request ends.
  PhoneBox writes no file from this and keeps no history of it; its own log records the approval's id, the tool, the
  project and the answer it gave, never the command, the path or the content. *Remove hook* deletes the file; a Pi or
  Gentle Shell session that already loaded the hook keeps sending until it runs `/reload` or restarts.
- **llama-swap stats** (off by default; **Settings › General › llama-swap stats**): while a server address is set, the
  agent asks the [llama-swap](https://github.com/mostlygeek/llama-swap) router you point it at (its `/api/version`,
  `/v1/models` and `/api/metrics/activity` endpoints) on a configurable interval (default: every minute), and keeps
  its `/api/events` stream open to count the requests the router is serving right now. Each request carries the
  `User-Agent: PhoneBox/<version>` header; the activity request also carries the local-midnight timestamp with its
  UTC offset and the page/limit parameters. What reaches the phone is the counters — requests and tokens today, the
  in-flight count (with the id, model and elapsed time of each in-flight request), generation speed, the loaded model
  names and the time of the last request — and the router's version. Prompts and responses are never read, stored or
  sent. Each in-flight request's path (`req_path`) and response byte count (`resp_bytes`) are parsed and kept in
  memory with that list; they are never sent to the phone, written to disk or logged. Clearing the address stops the
  polling and the stream.
- **OpenCode sessions (off by default):** with Settings › General › "Show OpenCode sessions" on, the agent asks
  OpenCode's own background service — the native one — for its recent
  sessions: the same local HTTP API the desktop app uses, authenticated with the password OpenCode wrote to
  `~/.local/state/opencode/service.json`; that password never leaves the computer. Only session metadata is requested
  (the folder, title, model, token counters, start and update times and the outcome); prompts, replies and tool
  arguments are never fetched, and sessions older than three hours are ignored. Titles reach the phone only while Settings › General › "Show OpenCode session titles" is also on;
  otherwise the widget shows the project folder. The data goes only to your phone over the same local USB / paired
  Wi-Fi link as other panel data.
- **OpenCode permission prompts and questions (off by default):** when OpenCode's background service asks for
  permission, the agent reads the pending request from its local API (`127.0.0.1`, with the password OpenCode wrote
  to `~/.local/state/opencode/service.json` in a Basic header, over loopback only — it is never sent anywhere else).
  What goes to the phone is the card's content only: the project, the action (run a command, edit a file…), the
  command or paths it names, any message OpenCode attached, and the pattern an Allow always would save for the
  project. The phone's answer (allow once, allow always, deny) is posted back to the same local API. The same card
  carries OpenCode's agent questions: the question, its choices and whether a typed answer is allowed go to the
  phone, and the pick or typed answer comes back — nothing else about the conversation is read. Nothing is offered or
  sent until Settings › General is turned on (or `"phoneApprovals": true` in the `opencode` section of
  `config.json`); turning it off again stops this entirely.
- **Claude Code chat titles** (off by default): with Settings › Claude Code › "Show Claude Code chat titles on the
  phone" on, the sessions widget shows each chat's title, the name you gave it or the one Claude Code wrote, which it
  often draws from your first prompt. The agent reads only the title records at the end of the chat's file in
  `~/.claude/projects`, never the prompts, replies or tool arguments, and sends the title only to your phone, like the
  rest of this list. With the switch off the file is not opened and no title is sent.
- **Clipboard sharing, the phone bridge** (macOS only, off by default; **Settings › Phone bridge**): while it is on,
  the agent looks at the clipboard's change counter about every 400 ms and, when you copy plain text (up to 64 KiB),
  sends it over the same USB / paired Wi-Fi link as other panel data. This assumes that users and software with access
  to the local agent API are trusted. Text a phone sends is put on this computer's clipboard. The agent skips copies
  when it detects concealed, transient or auto-generated markers. Password managers can omit or add markers after the
  clipboard has been read. Turn off sharing before copying sensitive text. The text is held in memory
  only: the last 20 copies are kept so a phone that reconnects within two minutes gets what it missed, and they are
  forgotten when the setting is turned off. It is never written to disk, `data.json` or the log (the log records no
  clipboard text), and it goes nowhere except your own phones. Turning the setting off stops both directions at once.
  If macOS denies PhoneBox the clipboard (its paste permission in Privacy & Security), nothing is read or sent, and the
  settings card says so.
  On the phone the app puts the text you copied on the computer onto the phone's clipboard, and
  reads the phone's clipboard only when you ask it to (Send to Mac in the text-selection menu, the Share sheet, a
  Quick Settings tile or a button on the service's notification); it never sends a clip Android marks as sensitive.
  Text that another app hands to Send to Mac (the selection menu, the Share sheet) is shown first and sent only when
  you tap **Send to Mac**. To pick up again after a dropped connection, the phone keeps the number of the last
  clipboard event in memory (not the text) and sends it when it reconnects. **On Android 9 and older, every app on the
  phone can read the clipboard at any time**, not only the app in front: there, text you copy on the Mac is readable
  by all apps installed on the phone. Android 10 and later let only the app in front (and the keyboard) read it.
- **The phone's own music in Now playing** (Android, off by default; **Phone bridge › Show the phone's music in Now
  playing**): while it is on, the app reads the title, artist, album, position and cover picture of the song another app
  is playing on the phone (Android's media sessions, which needs Notification access to PhoneBox) and shows it in the
  panel's Now playing widget when the computer plays nothing; its buttons then control that app on the phone. The song
  stays on the phone: it is not sent to the computer, stored, or logged, and nothing is read from notifications for it.
- **The phone's own apps** (the **Apps (this device)** widget): when the widget asks (on start, every ten minutes and
  after an app is installed or removed), the app reads the names and icons of the phone's launcher apps and keeps the
  icons in its cache, deleting those of removed apps. Once no widget has asked for 12 minutes (it was removed, or its
  page is gone), installs and removals no longer start a read. The list stays on the phone: it is not sent to the
  computer, logged or kept anywhere else.
- **Phone notifications on the computer, the phone bridge** (macOS only, off by default; **Settings › Phone bridge ›
  Show phone notifications on this Mac**): while it is on, the agent shows the call, message and app notifications your
  phone sends it, as ordinary macOS notifications: the app's name, the title (who is calling or who wrote) and the text. Only the apps you allow on the phone are sent, and only to this computer over the same USB / paired Wi-Fi
  link as other panel data. macOS shows them with the PhoneBox icon and the phone app's icon as the picture
  when the agent can build its small notifier program (PhoneBox.app, in the agent's folder: built on this Mac from source
  inside the agent with Apple's Swift compiler when Xcode or the command line tools are installed, nothing is downloaded,
  and macOS asks once whether PhoneBox may show notifications). The agent keeps the app icons in memory only and forgets
  them within half a minute of the setting being turned off; to attach one, the notifier writes it to a temporary file, which macOS moves into
  its own notification store and keeps with the notification (a file macOS does not take is deleted). Otherwise they appear
  under Script Editor's name, which is how a program without its own app shows a notification. macOS keeps them in
  Notification Center like any other. The agent does not store them or
  write their text to its log (the log never holds their words). With **Copy one-time codes from
  messages** also on, a login code the agent finds in a message is put on this computer's clipboard, and is not sent on
  to your phones. Turning the setting off stops all of it at once, also
  for notifications that were waiting to be shown.
- **Phone notifications, on the phone side of the phone bridge** (off by default; the app's **Phone bridge** screen › Show
  notifications on the Mac, plus Android's Notification access): the app reads the notifications of the apps you switched
  on (their name, title, text and kind; for a call, who is calling) and sends them only to your paired computer over the
  same USB / paired Wi-Fi link, together with the posting app's icon (a small PNG, so the computer can show it as the
  notification's picture). The **All apps** switch on the Phone bridge screen (off until you turn it on) sends every app's
  notifications instead of the list, which includes banking, security and other private ones. On a Samsung phone, opening
  the Phone bridge screen while forwarding is on can prompt once for **Contacts**. With permission, PhoneBox can look up the number shown
  in a Samsung in-call UI notification and use a matching contact name as its title. Selecting the default dialer also
  allows Samsung's in-call UI call notifications because that app posts calls for the dialer. Its incoming and outgoing
  calls use the same format, so either can be forwarded. If PhoneBox learns the name later for a Samsung call, it sends
  an update with the title, text, app metadata and icon when available. PhoneBox always excludes its own notifications
  and ongoing media. The app holds up to 20 unsent notifications in memory. At the next delivery attempt, it discards
  entries at least two minutes old. Notification contents stay out of the phone's log and storage. If you enable
  `PhoneBoxBridge` debug logging with adb, the phone can log app package names and call flags, including for skipped calls.
  Until you turn the switch on, the app does not even appear in Android's Notification access list.
- **Mouse control for the Trackpad widget**: touches and scroll gestures are sent directly from the phone to the agent
  on your computer (over USB or pinned-TLS Wi-Fi) to control the cursor and scroll. No mouse or gesture data is ever
  recorded, stored or sent outside your local connection. It is active only while an enabled page contains the Trackpad
  widget with **Allow controlling the mouse from the phone** enabled (off by default).
  On a Mac, a three-, four- or five-finger gesture from the phone opens Mission Control or Apps, signals the Dock, or
  presses a key (moving between desktops or pages). While you gesture, the agent reads the Mac's Trackpad, `com.apple.dock`
  and `com.apple.symbolichotkeys` preferences (at most once every 2 seconds) to do what your own trackpad would do. Only
  the gesture settings are kept, in memory, and nothing is stored or sent.
- **Local services**: a running Antigravity language server (loopback, over HTTP or HTTPS) and the Docker / Podman socket are local connections.

[`scripts/uninstall.sh --purge`](scripts/uninstall.sh)
removes the agent together with its settings, pushed data and log (without the switch, settings are kept). Uninstalling
the Android app removes everything on the phone.

The Water intake widget stores the current local day's total and the next reminder in panel storage on that device.
It sends no intake data to the desktop agent or an external service.

## Connections made by default

Each of these servers sees your IP address, like any web request. PhoneBox sends none of them an identifier for you
or your devices, with these exceptions: the update check and the GitHub stars widget can retry with your GitHub CLI
token (see below), which identifies your GitHub account to GitHub, and the Claude quota check sends the Claude Code
sign-in token, which identifies your account, to Anthropic only. The Grok quota check (below) does the same for Grok,
but only while a page shows it, and the Ollama quota check (below, off by default) sends your Ollama API key to
`ollama.com` only, also only while a page shows it.

| What | Where | What is sent | How to turn it off |
|---|---|---|---|
| Update check | `api.github.com` (release info; `CHANGELOG.md` of the latest release only when you open **Settings › General › Updates › See changelog**), `github.com` (downloads, which it redirects to `release-assets.githubusercontent.com`; also the phone app for a phone that updates itself over the paired connection) | The repository name; with `gh` signed in and only when GitHub turns away an anonymous request, your GitHub CLI token, to `api.github.com` only | **Settings › General › Updates › Install new releases automatically** turns off installing. The check every 6 hours stays; it sends nothing about you. While a newer phone app is out, the agent also fetches its APK ahead (so a phone that updates over the paired connection gets it at once), with installing on or off; it stops once the phone runs the new version, and there is no separate switch for it |
| Network latency (ping metric, "ping high" rule) | `1.1.1.1` (Cloudflare DNS) by default, an ICMP echo every 5 seconds | An empty ping packet | From 0.9.6: empty **Settings › General › Ping**, or enter another host. 0.9.5 and earlier: not switchable; block ICMP to `1.1.1.1` in your firewall |
| Weather (phone) | `api.open-meteo.com`, every 15 minutes | The coordinates of the city you chose (Tallinn by default), and the forecast model when one is picked in **Settings › General › Weather** | From 0.9.6: asked only while a page has a widget that shows the weather (weather, forecast, sun & moon, a clock with its weather line, or a Custom HTML widget, which gets the weather too), or while AOD is on with a place set (its weather line); remove those, turn off the clock's weather line, and turn off AOD. 0.9.5 and earlier: asked while the panel runs; choose a city you are comfortable sharing in **Settings › General › Weather** |
| Air quality widget (phone) | `air-quality-api.open-meteo.com`, while the widget is on a page | The same coordinates | Remove the widget |
| City search (settings page) | `geocoding-api.open-meteo.com` | The city name you type, only when you search | Don't search |
| Claude quota | `api.anthropic.com/api/oauth/usage`, every 3 minutes after a successful check (sooner after a failed one, as often as every 30 seconds while the network is down; less often when Anthropic asks it to wait; agents running on this computer share one schedule) while Claude Code is signed in on this computer, whether or not a page shows a quota widget | The OAuth token Claude Code stores in `~/.claude/.credentials.json`, or on macOS, when that file doesn't exist or its token is missing or expired, the "Claude Code-credentials" item from the default keychain search list (normally the login Keychain), read with `security find-generic-password`; read-only, PhoneBox never refreshes it, and `agent.log` names only what the item holds (its top-level key names), never a value. Only the Claude Code command-line sign-in is used; the Claude Desktop app's own sign-in is never read. Each folder listed under Settings › General › Claude Code › other accounts (`claude.extraCredentialDirs`) is a token source too: the token in its `.credentials.json` is sent in a request of its own, on a schedule of its own (on macOS, when that file doesn't exist or its token is missing or expired, the folder's own Keychain item, "Claude Code-credentials-" and the first 8 hex digits of the SHA-256 of the folder path, read the same way); the phone sees only the label you gave it | No switch yet for the default sign-in: it stops when Claude Code is signed out on this computer. An extra account keeps being checked whether or not the default one is signed in; removing its row in Settings stops the checks for that folder |

## Connections made only when you use a feature

| Feature | Where | What is sent |
|---|---|---|
| iPhone USB connection | The local usbmuxd service (`/var/run/usbmuxd` on macOS), while the agent’s Wi-Fi & Tailscale listener is enabled. Turn it off in the agent settings and restart the agent to stop connections | Device discovery and a connection request for a USB device’s local relay. The response to the iPhone’s fresh challenge uses the existing pairing key. The service relays encrypted HTTPS between the agent and the paired iPhone |
| Grok quota | Only while an enabled page shows Grok quotas (a Quotas or CodexBar widget, or a Clock with its status line, whose providers include Grok, or a Quota ring set to Grok) and the Grok CLI is signed in on this computer. `cli-chat-proxy.grok.com/v1/billing?format=credits` every 3 minutes after a successful check (sooner after a failed one, as often as every 30 seconds while the network is down; later when Grok asks it to wait), and `cli-chat-proxy.grok.com/v1/settings` for the plan name at most every 6 hours (that request gives up after 2 seconds). Remove those widgets, or take Grok out of their providers, to stop the requests | The bearer token the Grok CLI stores in `~/.grok/auth.json` (`GROK_HOME` overrides that folder); read-only, PhoneBox never refreshes it, never logs it and never sends it to the phone |
| Ollama quota (off by default) | Only while an enabled page shows Ollama quotas (a Quotas or CodexBar widget, or a Clock with its status line, whose providers include Ollama, or a Quota ring set to Ollama); Ollama is not in the default provider list, so nothing is asked until you tick it in **Settings › General › AI quotas & CodexBar** or pick it in a widget, and an API key is set. `ollama.com/api/balance` ([docs](https://docs.ollama.com/api/balance)) every 3 minutes after a successful check (sooner after a failed one, as often as every 30 seconds while the network is down; later when Ollama asks it to wait). To stop the requests, untick Ollama there, take it out of the provider list of each widget that has its own, and set any Quota ring on Ollama to another provider; or remove the key both in Settings and from `OLLAMA_API_KEY` | Only the API key, nothing else: the one pasted in **Settings › General › AI quotas & CodexBar › Ollama API key** (kept in `config.json` on this computer and write-only there: the settings page never shows it again), or without one the key in the `OLLAMA_API_KEY` environment variable, as a bearer token; PhoneBox never logs it and never sends it to the phone. Ollama returns the plan's included usage, the included dollars left and the purchased credit balance, which reach the phone on the quota card |
| Codex live quota (opt-in) | Off by default until turned on in **Settings › General › AI quotas & CodexBar › Read live Codex quotas with the Codex CLI**, and only while Codex is selected in the provider list and fresh CodexBar data is unavailable. This also serves custom widgets that read the quota API. Runs the local `codex` CLI (`codex app-server`), which contacts its configured OpenAI/ChatGPT endpoints (by default `chatgpt.com` / `api.openai.com`) about every 3 minutes, backing off up to 30 minutes on failure. Turn off by unchecking **Read live Codex quotas with the Codex CLI** | PhoneBox sends only `initialize` metadata and `account/rateLimits/read` over local stdio (no prompt or thread) and never reads or logs credentials; the Codex CLI uses its own sign-in and may refresh and rewrite `~/.codex/auth.json` |
| Slack widget | `slack.com/api/` only (redirects are not followed), once a minute while Slack is on in **Settings › General › Slack** and an enabled page has a Slack widget, and when the widget's ↻ is tapped (at most once every 30 seconds after the end of the last poll, and never during a rate-limit wait); after a failure 1 minute later, then 2, 4, 8 and 15 minutes while the failures continue; after a rate limit as long as Slack asks, up to an hour. After Slack refuses the token, nothing until the token changes or Slack or the widget is turned off and on again. Turn off Slack, clear the token or remove the widget to stop requests. The previous token stays in `config.json.bak` until the next save, so to retire a token, revoke it in Slack (remove the app or its token). See [docs/SLACK.md](docs/SLACK.md) | The user token of your own Slack app in the `Authorization` header; your Slack user id in the mention search; and the ids of the people, conversations and threads whose names and read positions are looked up (at most 10 people and 20 read positions per poll). Slack returns the matching messages, names and read positions. The phone gets, for each of the newest 50 unread mentions and direct messages, only the kind, the sender's and the conversation's names and the time, never ids, permalinks, pictures or files. With the widget's **Show message text** on (off by default) it also gets at most 140 characters of plain text, in which a link shows only as its host (or as `[link]`) unless its label is plain words; when the polls have failed for more than an hour, the text is left out until one succeeds. All of it is kept in memory only. With the widget's **Toast for new mentions and messages** on (off by default), a toast with the sender's and the conversation's names, never the text (also with **Show message text** on), goes to every connected phone for each new unread item (two or more at once: one toast with their number, up to two sender names and the number of other senders), and the phone keeps its last 30 toasts |
| Synced lyrics widget | `lrclib.net` (LRCLIB, free and open, no account), off until you turn on a Synced lyrics widget's **Look up lyrics on LRCLIB** (per widget). Then asked by the agent when a song starts, only for a widget on an enabled page with the option on; the phone never contacts it. The exact lookup sends the title, artist, album and length; when it finds nothing (or the song is longer than an hour), a search sends the title and artist only. A song is asked again only once its answer has expired or was dropped from the 100. Answers are kept in memory only, never on disk: an answer is reused for 6 hours for a song that was found and 30 minutes for one that was not, at most 100 songs; an expired answer is dropped the next time any widget asks for lyrics, and all of them when the agent stops; after a failure nothing is asked for a while (1 minute, doubling up to 30, or as long as LRCLIB's Retry-After asks). Turn the option off or remove the widget to stop the requests | The title, artist, album and length of the track playing on this computer, and a `PhoneBox/<version> (+https://github.com/ersinkoc/phonebox)` user agent; nothing about you |
| Stocks widget (phone) | `qt.gtimg.cn` (Tencent), and `proxy.finance.qq.com` for intraday charts. The agent requests data over HTTPS for the saved watchlist when a Stocks widget on an enabled page asks for it. Remove the widget to stop the requests | The watchlist codes you chose (e.g. `sh000001`); nothing about you |
| GitHub widget | `api.github.com`, through your own GitHub CLI (`gh`). The phone gets your pull requests and the number of unread notifications; the notifications' titles, repositories, reasons and times only while a GitHub widget on an enabled page has **List the unread notifications** on (off by default). They come from every repository you watch, private and organisation ones included, and from security alerts and CI runs | Whatever `gh` sends with its own sign-in |
| GitHub stars widget | `api.github.com`, each listed repository every 20 minutes, only while a GitHub stars widget on an enabled page lists it (up to 8 repositories). Remove the widget, or the repository from its list, to stop it | The repository names you list; with `gh` signed in and only when GitHub turns away an anonymous request with a server error, your GitHub CLI token, to `api.github.com` only (never for a repository that is not found, and a private one read that way is treated as not found). One star count per repository and day is kept in `github-stars.json` next to `config.json`, for 15 days |
| Hacker News widget (phone) | `hacker-news.firebaseio.com` | Nothing but the request |
| Exchange rates widget (phone) | `api.frankfurter.dev` | The currencies you chose |
| Crypto widget (phone) | `api.coingecko.com` | The coins and currency you chose |
| Internet radio | `*.api.radio-browser.info`, `opml.radiotime.com`, the station's own stream server and logo host | Station searches, the station you play and its logo request |
| Spotify control | `accounts.spotify.com`, `api.spotify.com` | Your own Spotify app's client ID and the sign-in you approve; the token is saved in `config.json.spotify.json` next to your settings |
| Spotify queue covers (phone) | `i.scdn.co`, while a Spotify queue widget shows covers. Turn off with the widget's **Show covers** option | The request for each cover image |
| Pairing over Wi-Fi without USB | `ersinkoc.github.io` (the page the QR code opens), then your computer | GitHub Pages serves the page and sees your IP address; the pairing details are after `#` in the link, which browsers never send, and the page removes them from the history. The phone then sends the one-time code only to your computer, over TLS pinned to its certificate |
| Calendars | The iCal addresses you add | The request to that address |
| Dictation widget | Only while you hold a dictation open (the microphone button is red, at most a minute): the phone's own speech recognizer hears you. On most phones that is Google's, which may send the audio to Google. With the widget's **Recognize on the phone only** option the app uses Android's on-device recognizer, which keeps the audio on the phone; that needs Android 12 or later and the offline language, and on older Android the option refuses to listen rather than fall back. The recognized text goes from the phone to the agent and is typed into the app in front if the widget's **Type the text on the computer** option is on (off by default). The same switch covers the text written in the widget's own field and its keys (**Show a text field and keys**). Neither the audio, the text nor the keys are stored or logged by PhoneBox. Android asks for the microphone the first time the button is tapped; you can take it back in Android's app settings | Google (or your phone's recognizer), only while dictating; nothing with on-device recognition |
| App console widget | Nothing. The phone only gets the profile's name and key labels (a key without a label shows its keys, such as ctrl+z). With the widget's **Send keys to the computer** option on (off by default), a tap sends the profile's id and the key's slot, and the agent presses the keys only if the app in front still matches that profile | Nothing |
| News feeds widget | The RSS and Atom addresses you add in **Settings › General**, fetched by the agent at most every 15 minutes and only while a page shows the widget; the phone never contacts the feed sites. With the widget's **Open articles on the PC** option on (off by default), tapping a headline opens its article in the computer's browser. Turn the requests off by removing the feeds in **Settings › General › News feeds**, or the widget from your pages | The request to that address, with the feed's last `ETag` / `Last-Modified` so an unchanged feed is not sent again |
| Web page in a Custom HTML widget | The address you enter in the widget: the phone loads it, like a browser, while a page shows the widget, and only once an address is entered. Clear the address or remove the widget to stop it | Whatever that page asks for, as a browser would, over plain http if the address is http; PhoneBox adds nothing. The page cannot keep third-party cookies (a sign-in kept in the page's own storage works) |
| ADB over Wi-Fi (Android 11 or later) | The phone's Wireless debugging ports on your network, at the IP address and port you enter in **Settings › Phone connection › Wi-Fi ADB** (a private, link-local, loopback, unique local or Tailscale address; host names and internet addresses are refused before adb is started). **Pair** talks once to the pairing port the phone shows under its code, only when you press it. **Connect** opens a connection to the debugging port on the Wireless debugging screen, only when you press it. While mDNS discovery is on in adb (the default in current Platform Tools), the adb server on this computer can also reconnect to the paired phone by itself, without either button, whenever the phone announces Wireless debugging on the network; it is then listed under a name like `adb-<serial>-<id>._adb-tls-connect._tcp`. The agent sets up and updates a phone reached over the network (by address or by such a name) only when **Phone to use** names exactly that adb serial; with **Phone to use** empty, or naming another serial for the same phone, it gets nothing over Wi-Fi. adb keeps a connection open until Wireless debugging is turned off or the phone leaves the network, and stops reconnecting once you remove this computer under *Paired devices* on the phone | Pairing: adb's pairing handshake (SPAKE2 inside TLS), which proves the six-digit code without sending it and exchanges this computer's adb key; the agent hands the code to adb on standard input and keeps no copy. Connecting: the usual adb traffic, over TLS, as over USB (the panel's setup and app installs) |
| Wake-on-LAN | Your own network only: a UDP broadcast (port 9) to the machine's MAC address, sent only when you press a *wake a computer* key, or the phone's **Wake the PC** button while the paired computer is unreachable | The magic packet, which holds the MAC address you entered (or, for the button, the paired computer's own MAC addresses); nothing leaves your local network (a broadcast address you add must be one of this computer's own networks' or `255.255.255.255`). The paired computer's MAC addresses are kept on the phone next to its pairing details, and the button sends only on a network the computer is on (the phone's network must hold one of the computer's paired addresses, or the address where the Wi-Fi search found it showing its certificate; never an address typed on the phone) |
| Wi-Fi search for the computer (phone) | Your own network only: the phone's own private subnet (10/8, 172.16/12 or 192.168/16) on Wi-Fi or Ethernet, never more than the /24 around the phone's address (a narrower subnet only as it is), never a public range or Tailscale. Each address gets a TCP connection to the computer's Wi-Fi port (8766 by default) and, where the port is open, a TLS handshake; 8 addresses at a time, each given up after 0.4 seconds to connect and 2 seconds for the handshake, and the search stops at the first address that shows the paired computer's certificate. It runs when you press **Search this Wi-Fi** in the **Wi-Fi** dialog of the page overview and, only with **Search automatically when the computer does not answer** on in that dialog (off by default), when none of the computer's addresses answers while the panel is on screen: at most every 45 seconds, after repeated misses up to 10 minutes apart, starting over when the phone's network changes. The clipboard and notification services never search. Turn the switch off to stop the automatic search | The TLS handshake and nothing else: no token and no request. The token goes only to an address that shows the paired computer's certificate, whether it was paired, found or typed. The address found and the addresses you type are kept on the phone next to the pairing, and removed with it |
| Image widget | The image address you enter | The request to that address |
| Camera widget | The RTSP cameras you add in **Settings › General › Cameras**, pulled by ffmpeg on this computer only while an enabled page shows a Camera widget for them, and stopped a few seconds after it leaves the screen. The phone gets JPEG pictures (5 a second by default, 1 to 10 per camera) over USB or the paired Wi-Fi link and never contacts the camera. The addresses, with the user names and passwords in them, stay in `config.json` and never go to the phone, but while a camera runs its address is visible in this computer's process list (ffmpeg's command line). The pictures are not stored, and the log names the camera, never its address | The camera's own RTSP login and stream requests |
| Photo frame widget | Nothing outside your network: the photos in the folder you choose in **Settings › General** go from the agent to the phone over USB or the paired Wi-Fi link (on macOS large JPEG and PNG photos are scaled down first), one at a time and only while an enabled page shows the widget. Clearing the folder setting or removing the widget stops it, and clearing the folder also deletes the scaled copies. Photos that are only in the cloud (OneDrive Files On-Demand and the like) are skipped, so nothing is downloaded for the slideshow. The folder path never goes to the phone. With the widget's **Show the file name** option on (off by default), the phone also gets each photo's file name without its folder or extension (`IMG_2041` for `~/Pictures/2024/IMG_2041.jpg`) as that widget shows it; with it off, no file name is sent | Nothing |
| OSC controls (Control Deck) | The OSC host and port you configure, over UDP | The control value |
| Antigravity quota through its CLI | Whatever the Antigravity CLI contacts with its own sign-in (PhoneBox only starts it) | Decided by the CLI |
| Webhooks | Inbound only: scripts and services you set up post to the agent | Nothing is sent out |
| Setup script (`setup.sh`), when you run it | `raw.githubusercontent.com` (the script), `api.github.com` and `github.com` (release info and downloads); only for what is missing and after asking: Homebrew, or `dl.google.com` (adb) | The requests themselves; nothing about you or the computer. With `gh` 2.93.0 or later signed in, the GitHub CLI checks the build provenance with its own sign-in, which also contacts `tuf-repo.github.com` and Sigstore's servers (`tuf-repo-cdn.sigstore.dev`) |

When the phone has no internet connection of its own, the agent can fetch the public widget feeds above (Open-Meteo,
Hacker News, Frankfurter, CoinGecko) on its behalf. Only those hosts are allowed, and the same data is sent.

Third-party services have their own privacy policies; PhoneBox does not control what they log.

## Contact

Questions or concerns: open an issue at <https://github.com/juandf/PhoneDeck/issues>, or for anything sensitive see
[SECURITY.md](SECURITY.md).
