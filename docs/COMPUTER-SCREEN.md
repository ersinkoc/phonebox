# The computer's screen on a page

A page that shows your computer's live screen, for a computer without a monitor or as a small second look at one.
It is a [Custom HTML](GUIDE.md#widgets) widget with a **Web page address**, so it needs no change to the agent or the
app. The picture is for looking only: touches do nothing in it, and a sideways swipe turns the page as usual.

**PhoneBox does not do the streaming. You install and run two other programs on the computer yourself:**

| Program | What it does | Licence |
|---|---|---|
| [Sunshine](https://github.com/LizardByte/Sunshine) | Captures the screen and encodes it as video | GPL-3.0 |
| [moonlight-web-stream](https://github.com/MrCreativ3001/moonlight-web-stream) | Plays Sunshine's video in a web page | GPL-3.0 |

Neither is part of PhoneBox, shipped with it or maintained by it. They run with your own rights, Sunshine can see
everything on your screen, and you keep both updated. Report problems with the picture to them, not here.

## What you need

- Android 7 or later on the phone, as for any **Web page address**, and the phone connected over USB.
- `adb` on the computer. PhoneBox's installer offers to install it (see [SETUP.md](SETUP.md)).
- On macOS, the **Screen Recording** permission for Sunshine, in System Settings › Privacy & Security.

This was tried on one setup: a Mac mini and a OnePlus 3 with Android 11, with PhoneBox, Sunshine 2026.914.233613 and
moonlight-web-stream 3.1.1. It has not been tried on Windows or Linux, or over Wi-Fi.

## Set it up

1. Install Sunshine and open its web page, `https://localhost:47990`, to create its login. To keep it on this
   computer only, add these lines to its `sunshine.conf` and restart it:

   ```
   bind_address = 127.0.0.1
   upnp = disabled
   stream_audio = disabled
   ```

2. Unpack moonlight-web-stream and start it from its own folder, on this computer only:

   ```sh
   ./web-server --bind-address 127.0.0.1:8090 --disable-default-webrtc-ice-servers
   ```

   The second option stops it from asking Google's STUN servers for your public address. It only counts while there
   is no `server/config.json`; if you have one, empty `webrtc.ice_servers` there.
3. Open `http://127.0.0.1:8090` on the computer, create the first user, add the host `localhost` and pair it with the
   code Sunshine asks for.
4. The client's login does not work inside the panel, so the page needs a user that is signed in by itself. In the
   client's admin page, add a role with **Allow WebRTC** off and **Allow Web Sockets** on (`adb reverse` carries TCP
   only, and WebRTC's video is UDP), add a user with that role and choose **Set Default** for it. In the list of
   computers, choose **Make Global** for the host so that user sees it.
   **From then on, anything that can reach port 8090 sees your screen without a password.** See
   [Keep it private](#keep-it-private).
5. Open the desktop from the client's list and copy `hostId` and `appId` from the address of the page that plays it.
   Copy [computer-screen-page.html](computer-screen-page.html) into the client's `static` folder and put the two
   values in its `STREAM` line.
6. Let the phone reach the port over the cable:

   ```sh
   adb reverse tcp:8090 tcp:8090
   ```

   With more than one device, add `-s <serial>` after `adb`. The rule is gone when the phone is unplugged or
   restarts, so run it again then. PhoneBox keeps only its own port connected.
7. In the settings, add a page with one **Custom HTML** widget, make it fill the page and set **Web page address** to
   `http://127.0.0.1:8090/computer-screen-page.html`.

## Keep it private

- Leave both programs on `127.0.0.1`. Don't change the web client to `0.0.0.0`, forward its port on your router or
  put it behind a tunnel: with a default user there is no password in front of your screen.
- Other programs on the computer, and apps on the phone while the `adb reverse` rule is there, can open the port too.
- While it plays, the web client also opened a few UDP ports on all network interfaces on the Mac. Keep the
  computer's firewall on.
- Whatever is on the computer's screen is on the phone, notifications and passwords being typed included.

## Good to know

- **It works both devices.** Encoding uses the computer's processor or graphics, and an old phone gets warm from
  playing video. The page asks for 40 frames a second, because the OnePlus 3 could not keep up with 60; change `FPS` in
  the page. It streams only while its page is on screen and stops 3 seconds after you leave it.
- **The night screen does not stop it.** The page cannot tell that the night clock is over it. Leave the page before
  the night, or it keeps streaming underneath.
- **"The stream may experience increased latency"** is the client's own message on a phone whose browser lacks the
  newer video functions. It goes on with an older player, and the picture still works.
- **The picture froze or is black.** Turn to another page, wait a few seconds and come back: that starts a new stream.
  On macOS, connecting with Screen Sharing can replace the display with a virtual one, and Sunshine then keeps
  showing the old one; quit Sunshine and open it again.
- **After you update the web client**, check that the page is still in its `static` folder. It also hides the client's
  side bar by its name, which an update can change.

## Remove it

Delete the page in PhoneBox, run `adb reverse --remove tcp:8090`, uninstall Sunshine and delete the web client's
folder. On macOS, also remove Sunshine from the **Screen Recording** list.
