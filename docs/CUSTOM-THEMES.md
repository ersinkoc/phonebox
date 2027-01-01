# Custom theme packages

A custom theme package is a folder (or `.zip`) that gives PhoneBox a complete look: CSS stylesheets, custom fonts,
images or vector artwork, sound cues, a dark mode, an optional light mode, and translated names. Nothing has to be
rebuilt, and both the **Android** app and the **Browser Panel** render the active theme identically.

For a complete, ready-to-install example, see [docs/examples/themes/atelier/](examples/themes/atelier/).

## Security model

Custom theme packages are **declarative and offline-only** (`api: 1`):

- **No code runs.** JavaScript, HTML, executables, and arbitrary files are refused on install.
- **No external network loads.** `@import` rules and external `url()` references (`http:`, `https:`, `//`, `file:`,
  etc.) are rejected. Only relative paths inside the package and safe `data:image/*` URIs are allowed.
- **Strict format checks.** Every image (`.png`, `.jpg`, `.jpeg`, `.webp`, `.svg`), font (`.woff2`, `.ttf`, `.otf`),
  and audio file (`.ogg`, `.wav`, `.mp3`) is validated by magic bytes. SVGs are scanned and rejected if they contain
  `<script>`, `<foreignObject>`, inline `on*=` handlers, or external links.
- **Read-only panel delivery.** Management routes (`/api/themes/*`) stay strictly on the local settings port. Paired
  panels can only read the compiled stylesheet and assets (`/api/theme/{id}/css`, `/api/theme/{id}/asset/{path}`) with
  `X-Content-Type-Options: nosniff` and a sandboxed CSP for images.

## Installing a theme

1. Open **Settings › General › Custom themes**.
2. Click **Install .zip** for a `.zip` package, or **Install folder** for a theme folder.
3. Or copy the `<id>/` folder directly into the `themes` folder next to `config.json`, then click **Rescan**:

| System | Folder |
|---|---|
| Windows | `%APPDATA%\PhoneBox\themes\<id>\` |
| Linux | `~/.config/PhoneBox/themes/<id>/` |
| macOS | `~/Library/Application Support/PhoneBox/themes/<id>/` |

The folder name must match the manifest's `id`. Once installed, select the theme under **Display › Theme**. When a
theme declares `"lightSide": true`, the **Light or dark** selector appears automatically.

## Folder layout

```text
atelier/                      <- folder name must equal manifest id
  theme.json                  <- required manifest (<= 32 KB)
  theme.css                   <- dark (default) stylesheet(s)
  theme-light.css             <- optional light-mode stylesheet(s)
  fonts/
    ShareTechMono-Regular.ttf <- referenced in fonts[] and @font-face
  images/
    backdrop-dark.svg         <- referenced from CSS with relative url(...)
    backdrop-light.svg
    preview.svg               <- thumbnail shown in Settings
    corner-dark.svg
  sounds/
    tap.wav                   <- optional sound cues
    page.wav
    finish.wav
    approval.wav
    notify.wav
  locales/
    en.json                   <- optional translated metadata
    de.json
  LICENSE                     <- kept in folder, never served to panels
  README.md                   <- kept in folder, never served to panels
```

Files named `LICENSE`, `COPYING`, `NOTICE`, `README`, `*.md`, and `*.txt` are kept in the folder for attribution and
documentation, and are never served over HTTP.

## `theme.json` reference (`api: 1`)

Unknown fields are rejected. JSON must be strict UTF-8 without comments, trailing commas, or duplicate keys.

| Field | Required | Rules |
|---|---|---|
| `api` | Yes | Integer API version. Must be `1`. Higher values report "needs a newer PhoneBox". |
| `id` | Yes | 2–40 chars: lowercase ASCII letters, digits, and `-`, starting with a letter or digit (`my-theme`). Must equal folder name. Config stores it as `custom:<id>`. |
| `name` | Yes | English display name, up to 40 characters (shown as plain text). |
| `description` | No | English summary, up to 200 characters. |
| `version` | Yes | SemVer (`MAJOR.MINOR.PATCH`, optional pre-release). |
| `author` | Yes | Author name, up to 80 characters. |
| `license` | Yes | SPDX identifier, or `"SEE LICENSE"` when a top-level `LICENSE` file is included. |
| `homepage` | No | Optional `https://` URL (displayed as text, never fetched). |
| `minPhoneBox` | No | Optional SemVer minimum agent version. |
| `accent` | No | Default RGB triple such as `"217, 138, 64"` (`0–255` each). |
| `lightSide` | No | `true` to enable the **Light or dark** selector (`false` by default). |
| `lightBase` | No | `"white"` (default when `lightSide: true`) or `"none"`. Controls the base `body[data-theme]` when light mode is active. |
| `pagerFadeMs` | No | Optional page transition fade duration in milliseconds (`0–1000`). |
| `preview` | No | Relative path to a preview image (`.png`, `.jpg`, `.jpeg`, `.webp`, `.svg`, up to 256 KB). |
| `css` | Yes | Non-empty array of up to 8 CSS files (loaded for both modes). |
| `lightCss` | No | Array of up to 8 extra CSS files appended when light mode is active. |
| `fonts` | No | Up to 12 entries: `{ "family": "...", "src": "fonts/...", "weight": "400 700", "style": "normal" }` (`style`: `normal`, `italic`, or `oblique`). |
| `sounds` | No | Map of sound slot to audio file path. Valid slots: `tap`, `page`, `finish`, `approval`, `notify`. |
| `locales` | No | Array of PhoneBox language codes shipped under `locales/<code>.json` (must match the files present). |

### Limits

| Limit | Cap |
|---|---|
| Installed themes | 30 |
| Files per package | 120 (max folder depth 4) |
| Total package / `.zip` size | 16 MB (max 240 zip entries) |
| Single CSS file | 512 KB |
| Single image / font | 4 MB (`preview` image: 256 KB) |
| Single sound file | 512 KB |
| Single locale JSON file | 16 KB |

## Dark and light modes

When a custom theme `<id>` is active, the panel sets:

- `html[data-theme="custom:<id>"]` (always)
- `data-theme-side="light"` on `<html>` and `<body>` when the user chooses light mode (and `lightSide: true`)
- `body[data-theme="white"]` when `lightBase` is `"white"` (or `body[data-theme="custom:<id>"]` in dark mode or when
  `lightBase` is `"none"`)

When light mode is active, the agent compiles and serves `css[]` followed by `lightCss[]`. Scope dark rules under
`html[data-theme="custom:<id>"]` and light overrides under `html[data-theme="custom:<id>"][data-theme-side="light"]`.

The theme stylesheet is inserted directly before `media-looks.css`, so PhoneBox's media looks, e-ink contrast, and safe
graphics sheets remain in control when enabled.

## Assets, fonts, and sounds

- **Relative URLs.** Write `url("images/backdrop-dark.svg")` relative to the CSS file. When the agent compiles your
  stylesheet, it rewrites each local URL to a revision-pinned `/agent/api/theme/<id>/asset/<path>?v=<rev>` route.
- **Automatic `@font-face`.** Every entry in `fonts[]` is emitted as an `@font-face` rule with `font-display: swap` at
  the top of the compiled stylesheet. Use that `family` name inside CSS variables such as
  `var(--w-font, var(--panel-font, "Atelier Mono", monospace))` so user **Appearance** font choices still override it.
- **Sound precedence.** User-uploaded custom sounds (`Settings › Sounds`) always take priority over theme pack sounds,
  which in turn take priority over PhoneBox's built-in chimes and clicks.

## Chromium 80 and Appearance checklist

PhoneBox runs on Android System WebViews back to Chromium 80. Keep your stylesheets compatible:

- Avoid `:is()`, `:where()`, `:has()`, and selector-list `:not(a, b)` (write `:not(a):not(b)` instead).
- Avoid `inset` shorthand (write `top`, `right`, `bottom`, `left`) and logical shorthands (`margin-inline`,
  `padding-block`, `border-inline`). Their `-start` and `-end` longhands are supported.
- Keep every `:focus-visible` rule standalone and duplicate it with a `.pb-focus-visible` twin with identical
  declarations.
- Respect Appearance overrides: style default button/slider variables on `.w:not([data-widget-controls])` and
  `.w:not([data-widget-sliders])`, and exclude `[data-widget-surface="flat"|"borderless"|"glass"]` where appropriate.
- Degrade cleanly for `@media (prefers-reduced-motion: reduce)` (stop animations/transitions), `body.no-shadows` (drop
  box shadows), and `body.e-ink` (hide backdrops, shadows, filters, and animations).
- Keep bottom clearance for page dots (`#dots:not(.pagebar)` and `body:not(.dots-hidden):not(.pagebar-docked) .page`).
