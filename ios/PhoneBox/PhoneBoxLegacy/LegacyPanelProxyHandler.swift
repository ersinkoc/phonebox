import Foundation
import WebKit
import PhoneBoxKit

// Receives the panel's /agent/* fetches from PanelShim.js and runs them through LegacyPanelClient.
//
// iOS 12 has no WKScriptMessageHandlerWithReply (that arrived with iOS 14), so the shim's message
// carries a replyId and the answer travels back by evaluating the shim's global reply function.
// Only the main frame may call it, and only with the per-launch bridge key injected at document
// start (the same defence the modern shell uses): a sandboxed iframe has neither.
final class LegacyPanelProxyHandler: NSObject, WKScriptMessageHandler {
    static let messageName = "phoneboxProxy"

    private let client: LegacyPanelClient
    private let bridgeKey: String
    weak var webView: WKWebView?

    init(client: LegacyPanelClient, bridgeKey: String) {
        self.client = client
        self.bridgeKey = bridgeKey
        super.init()
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.frameInfo.isMainFrame,
              let body = message.body as? [String: Any],
              body["key"] as? String == bridgeKey,
              let method = body["method"] as? String,
              let path = body["path"] as? String,
              let replyId = body["replyId"] as? NSNumber else {
            refuse(replyId: nil)
            return
        }

        let headers = body["headers"] as? [String: Any] ?? [:]
        let hasPanelHeader = headers.keys.contains { $0.caseInsensitiveCompare("X-PhoneBox-Panel") == .orderedSame }
        guard let target = PanelProxyPolicy.agentRequest(method: method, pathAndQuery: path, hasPanelHeader: hasPanelHeader) else {
            refuse(replyId: replyId)
            return
        }

        let contentType = headers.first { $0.key.caseInsensitiveCompare("Content-Type") == .orderedSame }?.value as? String
        var payload: Data?
        if let encoded = body["body"] as? String, !encoded.isEmpty {
            guard let decoded = Data(base64Encoded: encoded), decoded.count <= PanelProxyPolicy.bodyLimit(for: target) else {
                refuse(replyId: replyId, reason: "bad request")
                return
            }
            payload = decoded
        }

        client.request(method: method, pathAndQuery: target, body: payload, contentType: contentType) { [weak self] reply in
            guard let self else { return }
            let result: [String: Any]
            if let reply {
                result = [
                    "status": reply.status,
                    "statusText": Self.statusText(for: reply.status),
                    "headers": ["Content-Type": reply.contentType ?? "application/octet-stream"],
                    "body": reply.body.base64EncodedString(),
                ]
            } else {
                result = [
                    "status": 503,
                    "statusText": "Service Unavailable",
                    "headers": ["Content-Type": "application/json"],
                    "body": Data("{\"error\":\"offline\"}".utf8).base64EncodedString(),
                ]
            }
            let json = (try? JSONSerialization.data(withJSONObject: result)).flatMap { String(data: $0, encoding: .utf8) } ?? "{}"
            let script = "window.__phoneboxProxyReply && window.__phoneboxProxyReply(\(replyId.intValue), \(json));"
            DispatchQueue.main.async {
                self.webView?.evaluateJavaScript(script, completionHandler: nil)
            }
        }
    }

    private func refuse(replyId: NSNumber?, reason: String = "forbidden") {
        guard let replyId else { return }
        let result: [String: Any] = [
            "status": 403,
            "statusText": "Forbidden",
            "headers": ["Content-Type": "application/json"],
            "body": Data("{\"error\":\"\(reason)\"}".utf8).base64EncodedString(),
        ]
        let json = (try? JSONSerialization.data(withJSONObject: result)).flatMap { String(data: $0, encoding: .utf8) } ?? "{}"
        let script = "window.__phoneboxProxyReply && window.__phoneboxProxyReply(\(replyId.intValue), \(json));"
        DispatchQueue.main.async {
            self.webView?.evaluateJavaScript(script, completionHandler: nil)
        }
    }

    private static func statusText(for status: Int) -> String {
        switch status {
        case 200: return "OK"
        case 201: return "Created"
        case 400: return "Bad Request"
        case 401: return "Unauthorized"
        case 403: return "Forbidden"
        case 404: return "Not Found"
        case 500: return "Internal Server Error"
        case 503: return "Service Unavailable"
        default: return ""
        }
    }
}