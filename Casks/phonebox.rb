# Written by packaging/homebrew/make-cask.py for every release.
cask "phonebox" do
  arch arm: "arm64", intel: "x64"

  version "0.13.6"
  sha256 arm:   "0b9524b31ba2a84fbb1650009949ca59eeb218c9ca8e5176df00c6281b462215",
         intel: "46da5317111d008c064a9446b686755cf4488c8d8186ba3277e4948662e16ff8"

  url "https://github.com/ersinkoc/phonebox/releases/download/v#{version}/PhoneBox-#{version}-osx-#{arch}.dmg"
  name "PhoneBox"
  desc "Desk panel for this computer on an old Android phone"
  homepage "https://github.com/ersinkoc/phonebox"

  auto_updates true
  depends_on macos: :monterey

  app "PhoneBox.app"

  uninstall launchctl: "net.oxog.phonebox.app",
            quit:      "net.oxog.phonebox.agent"

  zap trash: "~/Library/Application Support/PhoneBox"

  caveats <<~EOS
    PhoneBox is not notarized by Apple, so macOS blocks its first start.
    Open it once, then allow it in System Settings > Privacy & Security > Open Anyway.

    It lives in the menu bar; its settings are at http://127.0.0.1:8765.
    Putting the app on the phone over USB needs adb:
      brew install --cask android-platform-tools
  EOS
end
