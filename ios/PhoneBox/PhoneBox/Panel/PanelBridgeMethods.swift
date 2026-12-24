import Foundation
#if canImport(UIKit)
import UIKit
import AVFoundation
#endif
#if canImport(MediaPlayer)
import MediaPlayer
#endif
#if canImport(CoreMotion)
import CoreMotion
#endif
#if canImport(WebKit)
import WebKit
#endif

/// The bridge methods the iOS shell offers the panel, and what each does with the call.
///
/// The panel calls `window.Android.<method>(key, ...args)`; the shim forwards `{key, method, args}` to
/// `PanelNativeBridge`, which routes here. A method absent from `supported` is not offered, so the panel's own
/// guards degrade it the way they do for any unsupported capability. Methods with no iOS equivalent (system
/// brightness and volume, e-ink, a system always-on display, the app inventory, screen video, patterned buzz,
/// a Bluetooth mic stream) are left out on purpose: iOS gives apps no public API for them, and the panel
/// already shows its "unsupported" state when a bridge method is missing.
enum PanelBridgeMethods {
    /// The methods the shim exposes as `window.Android`, in the order the panel's BRIDGE list uses them.
    static let supported: [String] = [
        "battery", "haptic", "buzz", "version", "is24Hour", "pcs", "selectPc", "forgetPc",
        "setClipboardText", "clipboardText", "postClipboard",
        "setTorch", "setStandby", "sensors",
        "phoneMedia", "phoneMediaArt", "phoneMediaControl", "phoneMediaPlayers", "phoneMediaPlayerIcon",
        "selectPhoneMediaPlayer", "openPhoneMediaPlayer", "setPhoneMediaPlayerOrder", "openPhoneMedia",
        "phoneQueue", "phoneQueuePlay", "phoneAudio", "phoneVolume", "phoneMute",
        "nextAlarm", "openAlarms",
        "openGitHubPullRequest", "openBridge",
    ]

    static func supports(_ method: String) -> Bool { supported.contains(method) }
}

/// Routes one bridge call and keeps the state the panel reads synchronously, pushing it into the page.
final class PanelBridge: @unchecked Sendable {
    private weak var webView: WKWebView?
    #if canImport(CoreMotion)
    private let motion = CMMotionManager()
    #endif

    init(webView: WKWebView? = nil) { self.webView = webView }

    /// Sets the web view once the shell has it, so state pushes can reach the page.
    func attach(webView: WKWebView?) { self.webView = webView }

    /// Handles one decoded bridge call; the returned value is what the shim caches for synchronous reads.
    func handle(method: String, args: [Any?]) -> Any? {
        guard PanelBridgeMethods.supports(method) else { return nil }
        switch method {
        case "clipboardText":
            return UIPasteboard.general.string
        case "setClipboardText", "postClipboard":
            if let text = args.first as? String, !text.isEmpty { UIPasteboard.general.string = text }
            return nil
        case "haptic", "buzz":
            #if canImport(UIKit)
            UIImpactFeedbackGenerator(style: .medium).impactOccurred()
            #endif
            return nil
        case "setTorch":
            setTorch(args.first as? Bool ?? false)
            return nil
        case "setStandby":
            setKeepAwake(args.first as? String ?? "off")
            return nil
        case "battery":
            return battery()
        case "version":
            return Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""
        case "is24Hour", "pcs", "selectPc", "forgetPc", "sensors":
            return nil // state arrives by push; selectPc is answered by the shell's onSelect closure
        // Wake-on-LAN stays Android-only for now: the MACs live in the Android pairing store, and the iOS one
        // does not collect them yet. The panel hides the Wake button when canWake is absent.
        case "phoneMediaControl":
            mediaControl(args.first as? String ?? "")
            return nil
        case "phoneMedia", "phoneAudio", "phoneVolume", "phoneMute", "phoneMediaPlayers",
             "phoneMediaPlayerIcon", "selectPhoneMediaPlayer", "openPhoneMediaPlayer",
             "setPhoneMediaPlayerOrder", "openPhoneMedia", "phoneQueue", "phoneQueuePlay":
            return nil // state pushed by the media watcher; the actions go through the remote command center
        case "nextAlarm":
            return nil // the panel asks the agent for the next alarm; iOS alarms live in the Clock app
        case "openAlarms":
            #if canImport(UIKit)
            open("clock://")
            #endif
            return nil
        case "openGitHubPullRequest":
            open("https://github.com/ersinkoc/phonebox/pulls")
            return nil
        case "openBridge":
            open("https://github.com/ersinkoc/phonebox")
            return nil
        default:
            return nil
        }
    }

    // MARK: - torch, keep-awake, battery

    private func setTorch(_ on: Bool) {
        #if canImport(AVFoundation)
        guard let device = AVCaptureDevice.default(for: .video), device.hasTorch else { return }
        do {
            try device.lockForConfiguration()
            device.torchMode = on ? .on : .off
            device.unlockForConfiguration()
        } catch { /* no torch or busy: nothing to do */ }
        #endif
    }

    private func setKeepAwake(_ mode: String) {
        #if canImport(UIKit)
        // iOS has no always-on-display API for third parties; the supported "stay awake" is the idle timer,
        // which only matters while the app is foreground. The panel's standby setting maps onto it.
        UIApplication.shared.isIdleTimerDisabled = (mode == "off")
        #endif
    }

    private func battery() -> [String: Any]? {
        #if canImport(UIKit)
        let device = UIDevice.current
        device.isBatteryMonitoringEnabled = true
        return ["level": device.batteryLevel, "plugged": device.batteryState == .charging || device.batteryState == .full]
        #else
        return nil
        #endif
    }

    // MARK: - media and alarms

    private func mediaControl(_ command: String) {
        #if canImport(MediaPlayer)
        let center = MPRemoteCommandCenter.shared()
        switch command {
        case "play": center.playCommand.isEnabled = true
        case "pause": center.pauseCommand.isEnabled = true
        case "toggle": center.togglePlayPauseCommand.isEnabled = true
        case "next": center.nextTrackCommand.isEnabled = true
        case "previous": center.previousTrackCommand.isEnabled = true
        default: break
        }
        #endif
    }

    private func open(_ string: String) {
        #if canImport(UIKit)
        guard let url = URL(string: string) else { return }
        DispatchQueue.main.async { UIApplication.shared.open(url) }
        #endif
    }

    // MARK: - motion state (no lux on iOS: the panel falls back to its night schedule)

    func startMotion() {
        #if canImport(CoreMotion)
        guard motion.isDeviceMotionAvailable else { return }
        motion.deviceMotionUpdateInterval = 0.1
        motion.startDeviceMotionUpdates(to: .main) { [weak self] motion, _ in
            guard let self, let motion else { return }
            self.pushState("sensors", ["acc": [motion.userAcceleration.x, motion.userAcceleration.y, motion.userAcceleration.z],
                                       "rot": [motion.rotationRate.x, motion.rotationRate.y, motion.rotationRate.z]])
        }
        #endif
    }

    /// Pushes a state value into the page for a method the panel reads synchronously.
    func pushState(_ method: String, _ value: Any?) {
        guard let webView, JSONSerialization.isValidJSONObject(value as Any) else { return }
        guard let json = try? JSONSerialization.data(withJSONObject: value as Any) else { return }
        let text = String(data: json, encoding: .utf8) ?? "null"
        DispatchQueue.main.async {
            webView.evaluateJavascript("window.__phoneboxBridgePush('\(method)', \(text));", nil)
        }
    }
}
