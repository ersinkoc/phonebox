import UIKit

// The UIKit shell for devices that cannot update past iOS 12: the same PhoneBox app, paired the same
// way, with the panel hosted in a WKWebView. SwiftUI needs iOS 13, so this target is UIKit — there is
// no SwiftUI code here, and none of the iOS 15+ compatibility wrappers the main build uses.
@UIApplicationMain
final class AppDelegate: UIResponder, UIApplicationDelegate {
    var window: UIWindow?
    private var root: LegacyRootViewController?

    func application(_ application: UIApplication, didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]?) -> Bool {
        let root = LegacyRootViewController()
        let window = UIWindow(frame: UIScreen.main.bounds)
        window.rootViewController = root
        window.makeKeyAndVisible()
        self.root = root
        self.window = window
        return true
    }

    // The "Open in PhoneBox" button on the pairing page, and any phonebox://pair link: the old open-URL
    // API, because the scene-based one needs iOS 13.
    func application(_ app: UIApplication, open url: URL, options: [UIApplication.OpenURLOptionsKey: Any] = [:]) -> Bool {
        root?.open(url)
        return true
    }
}