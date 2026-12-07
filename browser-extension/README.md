# PhoneBox browser extension

Sends the video playing in a browser tab to a PhoneBox **Camera** widget: only the video, without the browser's
"sharing this tab" bar and without cropping. The video keeps playing on the computer, with its sound. It works in
Chrome, Edge and other Chromium browsers (version 116 or later).

## Set it up

1. In PhoneBox, open **Settings › General › Cameras**, turn on **Show this computer’s screen in Camera widgets**,
   press **Add a browser tab**, save, and pick that camera in a Camera widget.
2. In the browser, open `chrome://extensions` (Edge: `edge://extensions`), turn on **Developer mode**, press
   **Load unpacked** and choose this `browser-extension` folder.
3. Play a video, press the extension's button and **Send this tab’s video**. A red dot on the button shows the tab is
   being sent. If you run more than one browser-tab camera, pick which one first.

The page can stay in the background. Pictures go out only while a Camera widget on the phone shows that camera; the
rest of the time the extension only asks once a second. **Stop sending**, closing the tab or reloading the page ends it.

A video the site protects (Netflix, Prime Video, Disney+ and other DRM players) can't be read by the browser, so it
can't be sent.

## What it can reach

- `activeTab` and `scripting`: when you press the button, it looks for the video in that tab only, and copies its
  picture there. It reads no other tab and nothing else of the page.
- `http://127.0.0.1/*`: it talks to the PhoneBox agent on this computer only (port 8765, or the one under
  **Advanced**). The agent lets this extension's fixed id reach the browser-tab camera's two paths and nothing else.
- `storage`: the port, and which tabs are being sent.

Nothing goes to any other address. See [PRIVACY.md](../PRIVACY.md).
