import Foundation
import PhoneBoxKit

// The panel's view of the paired computer: every /agent/* request goes through here, with the Bearer
// token and the certificate pin applied natively — neither is ever visible to the web page. iOS 12 has
// no async/await, so every method takes a completion handler; the rules are the ones AgentClient
// follows: GETs may be retried on the next address, a POST is never resent (it may already have run).
//
// Failover, when other computers are paired: one failed request is not enough — only after the
// computer on screen has answered nothing for Failover.unreachableFor (30 s) are the others asked,
// with the same backoff the modern build uses (4 s after a probe that found someone, then 8, 16 …
// at most 60 s while probes find nobody). The first other that answers with its own certificate is
// handed to onSwitch on the main thread; the root screen rebuilds the panel around it.

struct LegacyReply {
    let status: Int
    let contentType: String?
    let body: Data
}

final class LegacyPanelClient {
    private let computer: PairedComputer
    private let others: [PairedComputer]
    private let onSwitch: (PairedComputer) -> Void
    private let session: URLSession
    private let lock = NSLock()
    private var failover = Failover()
    private var probing = false

    init(computer: PairedComputer, others: [PairedComputer] = [], onSwitch: @escaping (PairedComputer) -> Void = { _ in }) {
        self.computer = computer
        self.others = others.filter { $0.id != computer.id }
        self.onSwitch = onSwitch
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
            noteNoAnswer(method: method)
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
                self.lock.lock()
                self.failover.answered()
                self.lock.unlock()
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
            if method == "POST" { self.noteNoAnswer(method: method); completion(nil); return }
            self.send(index: index + 1, method: method, pathAndQuery: pathAndQuery, body: body,
                      contentType: contentType, completion: completion)
        }.resume()
    }

    /// Every address of the computer on screen went silent: remember the outage, and ask the others
    /// once the rule says it is time (a passing failure is not an outage).
    private func noteNoAnswer(method: String) {
        var probeNow = false
        lock.lock()
        if !others.isEmpty && !probing && failover.failed(at: Date()) {
            probing = true
            probeNow = true
        }
        lock.unlock()
        guard probeNow else { return }
        DispatchQueue.global(qos: .utility).async { [weak self] in
            guard let self else { return }
            var found: PairedComputer?
            for candidate in self.others where found == nil {
                if self.answers(candidate) { found = candidate }
            }
            self.lock.lock()
            self.probing = false
            self.failover.probeFinished(found: found != nil, at: Date())
            self.lock.unlock()
            if let found { DispatchQueue.main.async { self.onSwitch(found) } }
        }
    }

    /// Whether a paired computer answers on one of its addresses with its own certificate and accepts
    /// its token. The USB relay is left out: it belongs to the active computer's pairing.
    private func answers(_ candidate: PairedComputer) -> Bool {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 4
        configuration.timeoutIntervalForResource = 4
        let session = URLSession(configuration: configuration,
                                 delegate: PinnedDelegate(fingerprint: candidate.fingerprint),
                                 delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        for host in candidate.hosts {
            guard let url = URL(string: "https://\(host):\(candidate.port)/api/state") else { continue }
            var request = URLRequest(url: url)
            request.timeoutInterval = 4
            request.setValue("Bearer \(candidate.token)", forHTTPHeaderField: "Authorization")
            request.setValue("ios", forHTTPHeaderField: "X-PhoneBox-Platform")
            let group = DispatchGroup()
            group.enter()
            var ok = false
            session.dataTask(with: request) { _, response, _ in
                defer { group.leave() }
                if let http = response as? HTTPURLResponse, http.statusCode == 200 { ok = true }
            }.resume()
            group.wait()
            if ok { return true }
        }
        return false
    }

    /// The app came back to the foreground: failures before and after that are not one outage.
    func appResumed() {
        lock.lock()
        failover.resumed()
        lock.unlock()
    }

    func invalidate() {
        session.invalidateAndCancel()
    }
}