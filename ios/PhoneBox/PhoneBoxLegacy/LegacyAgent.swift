import Foundation
import PhoneBoxKit
import CommonCrypto
import Security

// The pairing claim, without async/await (the concurrency runtime needs iOS 13): a pinned URLSession
// per attempt, completion handlers, and the leaf certificate's SHA-256 compared with the fingerprint
// the user confirmed in the pairing link — the same rule the SwiftUI build's PinnedSession follows.
enum LegacyClaimError: Error {
    case unreachable(String)
    case wrongCertificate(String)
    case codeRejected(String)
    case badAnswer(String, Int)
    case malformed(String)
}

final class LegacyAgent: NSObject {
    func claim(_ link: PairLink, completion: @escaping (Result<PairedComputer, Error>) -> Void) {
        claimNext(link, index: 0, failure: LegacyClaimError.unreachable(link.computerName), completion: completion)
    }

    // The failure travels by value, not inout: the data-task closure below is escaping, and an escaping
    // closure may not capture an inout parameter. Each retry carries the failure it just learned.
    private func claimNext(_ link: PairLink, index: Int, failure: LegacyClaimError, completion: @escaping (Result<PairedComputer, Error>) -> Void) {
        guard index < link.hosts.count, let url = URL(string: "https://\(link.hosts[index]):\(link.port)/api/pair/claim") else {
            completion(.failure(failure))
            return
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.timeoutInterval = 8
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue(DeviceIdentity.model, forHTTPHeaderField: "X-PhoneBox-Model")
        request.setValue(DeviceIdentity.appVersion, forHTTPHeaderField: "X-PhoneBox-App")
        request.setValue("ios", forHTTPHeaderField: "X-PhoneBox-Platform")
        request.httpBody = try? JSONSerialization.data(withJSONObject: ["code": link.code])

        let session = URLSession(configuration: .ephemeral, delegate: PinnedDelegate(fingerprint: link.fingerprint), delegateQueue: nil)
        let task = session.dataTask(with: request) { data, response, error in
            defer { session.invalidateAndCancel() }
            if let http = response as? HTTPURLResponse {
                if http.statusCode == 403 {
                    completion(.failure(LegacyClaimError.codeRejected(link.computerName)))
                    return
                }
                if http.statusCode != 200 {
                    self.claimNext(link, index: index + 1, failure: LegacyClaimError.badAnswer(link.computerName, http.statusCode), completion: completion)
                    return
                }
            }
            guard let data,
                  let answer = try? JSONDecoder().decode(ClaimAnswer.self, from: data),
                  let token = answer.token, !token.isEmpty,
                  let fingerprint = answer.fingerprint?.lowercased(),
                  fingerprint == link.fingerprint.lowercased() else {
                // a connection that was never made may be retried on the next address; a certificate the
                // pin refused may not be retried at all — that answer is not from this computer
                switch (error as? URLError)?.code {
                case .secureConnectionFailed:
                    completion(.failure(LegacyClaimError.wrongCertificate(link.computerName)))
                default:
                    self.claimNext(link, index: index + 1, failure: LegacyClaimError.unreachable(link.computerName), completion: completion)
                }
                return
            }
            let port = answer.port ?? link.port
            guard (1...65535).contains(port) else {
                completion(.failure(LegacyClaimError.malformed(link.computerName)))
                return
            }
            let reportedHosts = (answer.hosts ?? []).filter(PairLink.isLocalAddress)
            completion(.success(PairedComputer(
                name: link.computerName,
                hosts: reportedHosts.isEmpty ? link.hosts : reportedHosts,
                port: port,
                token: token,
                fingerprint: fingerprint
            )))
        }
        task.resume()
    }

    private struct ClaimAnswer: Decodable {
        let token: String?
        let fingerprint: String?
        let port: Int?
        let hosts: [String]?
    }

    static func describe(_ error: Error, computer: String) -> String {
        switch error {
        case LegacyClaimError.unreachable: return "No address of \(computer) answered. Check that the agent is running and try again."
        case LegacyClaimError.wrongCertificate: return "The computer's certificate does not match the fingerprint in the pairing link, so PhoneBox did not trust it and did not save a token. Start again from the computer's QR code."
        case LegacyClaimError.codeRejected: return "The pairing code was refused. Start again from the computer's QR code."
        case LegacyClaimError.badAnswer(_, let status): return "The computer answered \(status). Start again from the computer's QR code."
        case LegacyClaimError.malformed: return "The computer's answer was not a PhoneBox answer. Start again from the computer's QR code."
        default: return "Pairing failed. Start again from the computer's QR code."
        }
    }
}

/// Accepts the server trust only when the leaf certificate's SHA-256 is the fingerprint the pairing
/// link carried; every other certificate is refused, which is the whole point of the pairing link.
/// Shared with the panel client below (the same target compiles both).
final class PinnedDelegate: NSObject, URLSessionDelegate {
    private let fingerprint: String

    init(fingerprint: String) {
        self.fingerprint = fingerprint.lowercased()
        super.init()
    }

    func urlSession(_ session: URLSession, didReceive challenge: URLAuthenticationChallenge,
                    completionHandler: @escaping (URLSession.AuthChallengeDisposition, URLCredential?) -> Void) {
        guard challenge.protectionSpace.authenticationMethod == NSURLAuthenticationMethodServerTrust,
              let trust = challenge.protectionSpace.serverTrust,
              let certificate = SecTrustGetCertificateAtIndex(trust, 0) else {
            completionHandler(.cancelAuthenticationChallenge, nil)
            return
        }
        guard let certData = SecCertificateCopyData(certificate) as Data? else {
            completionHandler(.cancelAuthenticationChallenge, nil)
            return
        }
        var digest = [UInt8](repeating: 0, count: Int(CC_SHA256_DIGEST_LENGTH))
        certData.withUnsafeBytes { _ = CC_SHA256($0.baseAddress, CC_LONG(certData.count), &digest) }
        let hash = digest.map { String(format: "%02x", $0) }.joined()
        if hash == fingerprint {
            completionHandler(.useCredential, URLCredential(trust: trust))
        } else {
            completionHandler(.cancelAuthenticationChallenge, nil)
        }
    }
}