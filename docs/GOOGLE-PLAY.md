# PhoneBox on Google Play

For the owner of the Play Console account. The texts, the form answers and the pictures are in
[discussion 2583](https://github.com/ersinkoc/phonebox/discussions/2583). The app for Google Play is the `play` flavour
([DEVELOPMENT.md](DEVELOPMENT.md)): it does not update itself and has no Contacts permission.

## The signing key comes first

The APK on GitHub and the app from Google Play must have **the same signing key**. Android refuses to install one over the other
when the keys differ, and removing the app first loses the pairing.

- Google makes a **new** key for a new app unless told otherwise. Before the first release: Play app signing › **Change key**, and
  give Google a copy of PhoneBox's own key. After a release in open testing or production, this can't be changed any more
  ([Google's page](https://support.google.com/googleplay/android-developer/answer/9842756)).
- Creating the app in the Play Console also registers the package name `net.oxog.phonebox.deskpanel` to the account.
- The certificate Play app signing shows afterwards must have this SHA-256, the one of the APK on GitHub:
  `75:69:09:A2:2C:89:E8:2E:5E:7C:8C:D7:BB:0C:DC:32:B4:D7:97:E5:C5:4E:9C:73:16:B1:5D:5B:B8:6B:73:C1`
- Keep a copy of the key file and its passwords offline. Never put them into an issue, a chat or the repository.

## The first release

1. Create the app: name *PhoneBox: PC desk panel*, app, free.
2. Change the signing key as above, and compare the SHA-256.
3. Get the bundle: the run of the `release` workflow for the version › Artifacts › `play-bundle`. It is signed with PhoneBox's key,
   which is then the upload key too. Google recommends a different upload key; it can be changed later.
4. Turn **automatic protection** off (Protected with Play): it needs Android 7, PhoneBox runs from Android 5, and the app is also
   given out on GitHub. Upload the bundle to **internal testing** and install it from there on a phone that has an older APK from GitHub: it must install over it and
   stay paired. Then the other way round, with a newer APK.
5. Fill in the store page, data safety, permissions and the foreground service. Google asks for a video of that service: turn on
   Phone bridge, the notification appears, copy on the Mac, paste on the phone.
6. For the reviewer, who has no computer with PhoneBox: the App access text from the discussion, and a video of pairing and the panel.
7. Send it to production. The first release goes to everyone in the countries chosen. Take the EU as a
   whole or not at all: Google points to its rules against geo-blocking.

## Each release after that

Upload `play-bundle` from the release's run. The version code is the APK's, and `release.yml` builds both from the same commit.
GitHub keeps the artifact for 90 days. An update can go to a part of the users first.
