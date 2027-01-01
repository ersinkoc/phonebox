# Using an older browser

[Back to PhoneBox](../README.md) · [Browser panel](GUIDE.md#browser-panel-any-phone-tablet-or-computer) · [Development](DEVELOPMENT.md)

This experimental build targets Safari 12 on devices such as the original **iPad Air** and **iPhone 5s**.
You need only Safari on the device. No app, jailbreak or iCloud account is required. Rendering and touch on a
physical iPad Air running iOS 12.5.5 still need checking.

The Wi-Fi iPad Air identifies itself as `iPad4,1`. The **fourth-generation iPad** is a different device that
stopped at iOS 10 and falls outside this target. See [Apple's iOS 12 device list](https://support.apple.com/en-us/103157).

## Why the panel stays black

The regular panel targets **Chromium 80**. Safari 12 understands JavaScript modules but cannot parse optional
chaining (`?.`) or nullish coalescing (`??`). A single occurrence in a dependency can stop the whole panel before
it draws the pairing screen. The server can return HTTP 200 for every file while Safari reports
`Unexpected token '?'`. A runtime shim cannot fix a parse error.

Android System WebViews from before 2020 can hit the same problem. Update the active WebView or Chrome first.
The Android app still requires Chromium 80 or newer. This build is for browsers with native modules and ES2018
support. A very old WebView may lack both.

## Build the panel

Use a checkout containing `scripts/build-legacy-panel.sh`. On the computer, install Bash and Node.js 22 with npm
and `npx`. Run the following from the repository root.

```sh
bash scripts/build-legacy-panel.sh
```

This writes a complete panel to `dist/www-legacy/`. The first run needs access to the npm registry for
`esbuild@0.25.0`. Each script keeps its path and imports. HTML, styles, fonts and images are copied unchanged.
The source stays in `android/app/src/main/assets/www/`. Building this directory alone leaves a running agent
unchanged.

## Build the agent

The [agent project](../agent/PhoneBox.Agent/PhoneBox.Agent.csproj) embeds the panel from the Android asset
directory as .NET resources. To serve the older syntax at the usual address, publish from a **clean checkout**
with the **.NET 10 SDK**. On a Mac, install the Xcode Command Line Tools for the native helpers.

For Apple silicon, run the following in that checkout. For an Intel Mac, use `osx-x64` in place of `osx-arm64`.

```sh
bash scripts/build-legacy-panel.sh --in-place
dotnet publish agent/PhoneBox.Agent -c Release -f net10.0 -r osx-arm64 \
  --self-contained true -p:PublishSingleFile=true -o out
```

`--in-place` rewrites the panel scripts. Restore them **after publishing**, before building the Android app or
making a commit. This command discards any local edits in the panel directory, so use it only in that clean
checkout. If the publish failed, restore the sources before trying again.

```sh
git restore -- android/app/src/main/assets/www
```

Leave `out/` untracked. The executable already contains the converted scripts. Quit the installed agent first,
or [stop its login service](SETUP.md#stop-and-start-the-agent) if it starts automatically. A second launch can
simply open the old agent's settings. The new copy uses your usual PhoneBox settings. From the repository root,
start it and leave the terminal open.

```sh
./out/PhoneBoxAgent
```

To switch back, press **Ctrl+C** and start the installed agent again. A regular release or update will serve the
regular panel again.

## Pair the iPad

1. Connect the iPad and computer to the same trusted Wi-Fi network. On the computer, open
   [Settings](http://127.0.0.1:8765) and go to **General › Wi-Fi & Tailscale**. Enable **Let the phone connect
   without the USB cable** and **Browser panel**. Click **Save**, then **Restart to apply** if offered.
2. Choose **View only** for a display anyone can reach, or **Full control** if you need buttons that control the
   computer. Click **Add a browser**. Keep the dialog open for the address, certificate check and eight-character
   pairing code. The code works once and expires in five minutes.
3. In Safari, open the exact address shown, usually `https://<computer-address>:8766/panel/`. On the local network
   Safari may warn about the agent's self-signed certificate. Use **Show Details** and compare the certificate
   fingerprint with the check code on the computer. Continue with **visit this website** only if they match.
4. Enter the pairing code (for example `ABCD-EFGH`) and a device name, then tap **Pair**. Check that the first
   page appears and a clock or another live widget updates. Try switching pages and rotating the iPad.
5. Tap **Share › Add to Home Screen**. Open the icon and pair again with a fresh code if asked. If iOS does not
   keep the shortcut for a self-signed site, use Safari directly. The [browser panel guide](GUIDE.md#browser-panel-any-phone-tablet-or-computer)
   also covers trusted HTTPS through Tailscale for devices already on a tailnet.
6. Safari 12 lacks [Screen Wake Lock](https://webkit.org/blog/13966/). For a display that should stay on,
   set **Settings › Display & Brightness › Auto-Lock › Never**. Restore your usual timeout after use.
7. To keep the iPad in the panel, enable **Settings › General › Accessibility › Guided Access** on iOS 12,
   set a passcode, return to the panel, triple-click **Home** and tap **Start**. Triple-click **Home** again,
   enter the passcode and tap **End** to leave.

## What changes on older browsers

- Missing browser APIs are filled in by `compat.js` before the language packs and widgets load. Resize updates
  can arrive later. Page fades and card glides finish immediately when Web Animations are unavailable.
- Spacing, widget sizing and colours can differ where Safari ignores flex gaps, `@container`, `:has()` or
  `color-mix()`. The usual [browser-only limits](GUIDE.md#browser-panel-any-phone-tablet-or-computer) still apply.
- The initial Android WebView warning can appear briefly while the scripts load. It clears when the browser
  panel starts. If it stays up, check that the newly published agent is the one running and reload Safari.

This custom agent serves the converted panel to every browser and the editor preview. The normal build still
uses the original files directly. A future **Wi-Fi & Tailscale** option could select a second set of embedded
assets built from the same sources. That would increase package size and require testing both sets, including
cache behaviour. There is no automatic browser detection or second asset set in this build.

## Check the build

With Python 3 and Node.js 22 installed, run the focused Playwright tests from the repository root.

```sh
cd tools/ui-tests
npm ci
npx playwright install chromium
npx playwright test legacy-panel.spec.js syntax-level.spec.js boot-watchdog.spec.js
```

The legacy test rebuilds the output, parses every script with Acorn in ES2018 mode, compares imports and
non-script assets, and exercises pairing and a clock with a mock agent and newer APIs removed. These checks
cannot verify Safari 12's rendering, certificate prompt or Home Screen behaviour on the device.
