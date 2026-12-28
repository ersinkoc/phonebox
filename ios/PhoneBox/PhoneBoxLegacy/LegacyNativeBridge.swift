import Foundation
import WebKit
import PhoneBoxKit

// The native side of the panel's window.Android calls, with the Android app's calling convention:
// every call carries the bridge key and the method name, main frame only.
//
// iOS 12 has no WKScriptMessageHandlerWithReply, but none is needed: the shim discards the reply
// (its window.Android methods answer synchronously from the pushed state), so results travel back
// the way they do on the modern build's push path — through window.__phoneboxBridgePush(method, value).
final class LegacyNativeBridge: NSObject, WKScriptMessageHandler {
    static let messageName = "phoneboxNative"

    private let bridgeKey: String
    private let computerIDs: Set<String>
    private let onSelect: (String) -> Void
    private let methods = PanelBridge()
    weak var webView: WKWebView?

    init(bridgeKey: String, computers: [PairedComputer], onSelect: @escaping (String) -> Void) {
        self.bridgeKey = bridgeKey
        self.computerIDs = Set(computers.map(\.id))
        self.onSelect = onSelect
        super.init()
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.frameInfo.isMainFrame,
              let body = message.body as? [String: Any],
              body["key"] as? String == bridgeKey,
              let method = body["method"] as? String else { return }

        if method == "selectPc" {
            guard let id = body["id"] as? String, computerIDs.contains(id) else { return }
            DispatchQueue.main.async { [onSelect] in onSelect(id) }
            return
        }

        guard PanelBridgeMethods.supports(method) else { return }
        let args = (body["args"] as? [Any]) ?? []
        DispatchQueue.main.async { [methods] in
            let value = methods.handle(method: method, args: args)
            self.push(method: method, value: value)
        }
    }

    /// The value the shim caches for the panel's synchronous reads: JSON, null when there is none.
    /// Dictionaries and arrays serialize as they are; a string is quoted; a number or a bool interpolates.
    /// (Every bridge method answers nil today — this is the shape a future one will travel in.)
    func push(method: String, value: Any?) {
        guard let webView else { return }
        var json = "null"
        if let value {
            if JSONSerialization.isValidJSONObject(value) {
                json = (try? JSONSerialization.data(withJSONObject: value)).flatMap { String(data: $0, encoding: .utf8) } ?? "null"
            } else if let text = value as? String {
                json = ([text] as [Any]).data() ?? "\"\""
            } else if let number = value as? NSNumber {
                json = number.stringValue
            } else if let flag = value as? Bool {
                json = flag ? "true" : "false"
            }
        }
        let script = "window.__phoneboxBridgePush && window.__phoneboxBridgePush(\(jsonString(method)), \(json));"
        webView.evaluateJavaScript(script, completionHandler: nil)
    }

    private func jsonString(_ string: String) -> String {
        ([string] as [Any]).data() ?? "\"\""
    }
}

private extension Array {
    /// The JSON text of a one-element array's element, or nil when it cannot be encoded.
    func data() -> String? {
        guard let data = try? JSONSerialization.data(withJSONObject: self) else { return nil }
        var text = String(decoding: data, as: UTF8.self)
        if text.hasPrefix("["), text.hasSuffix("]") { text = String(text.dropFirst().dropLast()) }
        return text
    }
}