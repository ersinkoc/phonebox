# Material wallpaper colours

The panel uses the official [Material Color Utilities](https://github.com/material-foundation/material-color-utilities)
npm package to sample a source colour with Celebi quantization and scoring and generate the primary colours of
nine Material 3 phone schemes. Tonal Spot, Vibrant, Neutral and Expressive use the 2025 specification. The
other schemes use the 2021 specification. The panel samples each wallpaper once. Some schemes produce the same
primary colour for a given picture.

The Android app, iOS app and desktop preview use the checked-in browser ES module and its Apache 2.0 license.
To regenerate or verify these files, run from the repository root with Node.js and npm:

    npm --prefix tools/material-palette ci
    npm --prefix tools/material-palette run build
    npm --prefix tools/material-palette run check

The package and build tool versions are locked by package-lock.json.
