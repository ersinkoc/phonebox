# Written by packaging/homebrew/make-cask.py for every release.
cask "phonebox" do
  arch arm: "arm64", intel: "x64"

  version "0.13.10"
  sha256 arm:   "7025b993e0f33c80967f9c37c1763b61748f8a26d48171167ebbf3bdecc66caa",
         intel: "b0caf7720a0423b54fb180632128aee428776f292d580e4aa534fdb47e6d0fca"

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
