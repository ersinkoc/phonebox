import UIKit
import WebKit
import PhoneBoxKit

// The panel in a WKWebView, served from the app bundle under phonebox://localhost/www/…: the same web
// app the SwiftUI build hosts, with the shim bridging the panel's fetch() calls to LegacyPanelClient.
// The bridge key is per launch and lives only in the injected scripts; the token and the pin never
// reach the page.
final class LegacyPanelViewController: UIViewController, WKNavigationDelegate {
    private let computer: PairedComputer
    private let client: LegacyPanelClient
    private let bridgeKey = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
    private var webView: WKWebView?

    init(computer: PairedComputer) {
        self.computer = computer
        self.client = LegacyPanelClient(computer: computer)
        super.init(nibName: nil, bundle: nil)
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    deinit {
        client.invalidate()
    }

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .black

        let configuration = WKWebViewConfiguration()
        let schemeHandler = LegacyPanelSchemeHandler(client: client)
        configuration.setURLSchemeHandler(schemeHandler, forURLScheme: LegacyPanelSchemeHandler.scheme)
        configuration.websiteDataStore = .default()
        configuration.allowsInlineMediaPlayback = true

        let controller = configuration.userContentController
        // The shim reads the bridge state and key at document start, before the panel's own scripts.
        let pcs: [[String: Any]] = [["id": computer.id, "name": computer.name, "active": true]]
        let state = (try? JSONSerialization.data(withJSONObject: ["pcs": pcs, "version": DeviceIdentity.appVersion, "is24Hour": Self.is24HourClock]))
            .flatMap { String(data: $0, encoding: .utf8) } ?? "{\"pcs\":[],\"version\":\"\",\"is24Hour\":true}"
        let quotedKey = bridgeKey.replacingOccurrences(of: "'", with: "")
        controller.addUserScript(WKUserScript(
            source: "window.__phoneboxBridgeState = \(state); window.__phoneboxBridgeKey = '\(quotedKey)'; window.__phoneboxIOS = true;",
            injectionTime: .atDocumentStart,
            forMainFrameOnly: true
        ))
        if let url = Bundle.main.url(forResource: "PanelShim", withExtension: "js"),
           let shim = try? String(contentsOf: url, encoding: .utf8) {
            controller.addUserScript(WKUserScript(source: shim, injectionTime: .atDocumentStart, forMainFrameOnly: true))
        }

        let proxyHandler = LegacyPanelProxyHandler(client: client, bridgeKey: bridgeKey)
        // The iOS 12 API: the plain handler, because the content-world and WithReply ones need iOS 14.
        controller.add(proxyHandler, name: LegacyPanelProxyHandler.messageName)

        let webView = WKWebView(frame: view.bounds, configuration: configuration)
        webView.navigationDelegate = self
        webView.isOpaque = false
        webView.backgroundColor = .black
        webView.scrollView.backgroundColor = .black
        webView.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(webView)
        NSLayoutConstraint.activate([
            webView.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            webView.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            webView.topAnchor.constraint(equalTo: view.topAnchor),
            webView.bottomAnchor.constraint(equalTo: view.bottomAnchor),
        ])
        proxyHandler.webView = webView
        self.webView = webView

        let panelURL = URL(string: "\(LegacyPanelSchemeHandler.scheme)://\(LegacyPanelSchemeHandler.host)/www/index.html")!
        webView.load(URLRequest(url: panelURL))
    }

    private static var is24HourClock: Bool {
        // the same template check the modern build uses; the API is iOS 8+, and Locale.HourCycle is newer
        let format = DateFormatter.dateFormat(fromTemplate: "j", options: 0, locale: .current) ?? ""
        return !format.contains("a")
    }
}