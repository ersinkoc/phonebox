# Written by packaging/homebrew/make-cask.py for every release.
cask "phonebox" do
  arch arm: "arm64", intel: "x64"

  version "0.13.11"
  sha256 arm:   "d18fd0f9886d5edf8fc0edab0e25f4f070a4e6396b334b3959af11ddce6a4604",
         intel: "465bda9de13373c23d80cec518bc35b2565376d46b1cef7b09c952aa32fa0de6"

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
