import Foundation
import PhoneBoxKit

// The panel's view of the paired computer: every /agent/* request goes through here, with the Bearer
// token and the certificate pin applied natively — neither is ever visible to the web page. iOS 12 has
// no async/await, so every method takes a completion handler; the rules are the ones AgentClient
// follows: GETs may be retried on the next address, a POST is never resent (it may already have run).

struct LegacyReply {
    let status: Int
    let contentType: String?
    let body: Data
}

final class LegacyPanelClient {
    private let computer: PairedComputer
    private let session: URLSession

    init(computer: PairedComputer) {
        self.computer = computer
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 8
        configuration.timeoutIntervalForResource = 30
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.httpShouldSetCookies = false
        configuration.urlCache = nil
        self.session = URLSession(configuration: configuration,
                                  delegate: PinnedDelegate(fingerprint: computer.fingerprint),
                                  delegateQueue: nil)
    }

    /// Only GET and POST are accepted, like AgentClient: anything else is a caller mistake, not an
    /// outage, and must not count as a failed attempt.
    func request(method: String, pathAndQuery: String, body: Data? = nil, contentType: String? = nil,
                 completion: @escaping (LegacyReply?) -> Void) {
        let upper = method.uppercased()
        guard upper == "GET" || upper == "POST", pathAndQuery.hasPrefix("/") else { completion(nil); return }
        send(index: 0, method: upper, pathAndQuery: pathAndQuery, body: body, contentType: contentType, completion: completion)
    }

    private func send(index: Int, method: String, pathAndQuery: String, body: Data?, contentType: String?,
                      completion: @escaping (LegacyReply?) -> Void) {
        guard index < computer.hosts.count,
              let url = URL(string: "https://\(computer.hosts[index]):\(computer.port)\(pathAndQuery)") else {
            completion(nil)
            return
        }
        var request = URLRequest(url: url)
        request.httpMethod = method
        // A POST can start a macro or toggle a switch: it gets the agent's long timeout, like on Android.
        request.timeoutInterval = method == "POST" ? 30 : 8
        request.setValue("Bearer \(computer.token)", forHTTPHeaderField: "Authorization")
        request.setValue(DeviceIdentity.appVersion, forHTTPHeaderField: "X-PhoneBox-App")
        request.setValue("ios", forHTTPHeaderField: "X-PhoneBox-Platform")
        request.setValue(DeviceIdentity.deviceID, forHTTPHeaderField: "X-PhoneBox-Device")
        request.setValue(DeviceIdentity.model, forHTTPHeaderField: "X-PhoneBox-Model")
        if let contentType { request.setValue(contentType, forHTTPHeaderField: "Content-Type") }
        request.httpBody = body

        session.dataTask(with: request) { [weak self] data, response, _ in
            guard let self else { completion(nil); return }
            if let http = response as? HTTPURLResponse {
                let status = http.statusCode
                if !(100...599).contains(status) || (300..<400).contains(status) {
                    completion(LegacyReply(status: 502, contentType: "application/json",
                                           body: Data("{\"error\":\"unexpected response\"}".utf8)))
                    return
                }
                // value(forHTTPHeaderField:) needs iOS 13; allHeaderFields carries the same fields on iOS 12
                completion(LegacyReply(status: status, contentType: http.allHeaderFields["Content-Type"] as? String,
                                       body: data ?? Data()))
                return
            }
            // No answer at all: a POST may already have run on the computer, so it is never retried.
            if method == "POST" { completion(nil); return }
            self.send(index: index + 1, method: method, pathAndQuery: pathAndQuery, body: body,
                      contentType: contentType, completion: completion)
        }.resume()
    }

    func invalidate() {
        session.invalidateAndCancel()
    }
}