import UIKit
import PhoneBoxKit

// Paste the pairing link (the QR code's link, or the "Open in PhoneBox" button's link): the same rules
// as the SwiftUI build, because the link parsing lives in PhoneBoxKit. The claim itself trades the
// link's one-time code for the agent's Wi-Fi token over TLS pinned to the link's fingerprint.
final class LegacyPairViewController: UIViewController {
    var link: PairLink?
    var onPaired: (() -> Void)?

    private let field = UITextField()
    private let status = UILabel()
    private let connect = UIButton(type: .system)
    private let agent = LegacyAgent()

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .white

        let title = UILabel()
        title.text = "Pair with your computer"
        title.font = .systemFont(ofSize: 24, weight: .bold)

        field.placeholder = "phonebox://pair?…"
        field.borderStyle = .roundedRect
        field.autocapitalizationType = .none
        field.autocorrectionType = .no
        field.textContentType = .none
        field.keyboardAppearance = .dark
        field.font = .systemFont(ofSize: 14)
        field.returnKeyType = .go
        field.delegate = self

        connect.setTitle("Connect", for: .normal)
        connect.titleLabel?.font = .systemFont(ofSize: 17, weight: .semibold)
        connect.addTarget(self, action: #selector(connectTap), for: .touchUpInside)

        let scan = UIButton(type: .system)
        scan.setTitle("Scan the QR code on your computer", for: .normal)
        scan.addTarget(self, action: #selector(scanTap), for: .touchUpInside)

        status.font = .systemFont(ofSize: 13)
        status.textColor = .lightGray
        status.textAlignment = .center
        status.numberOfLines = 0

        let stack = UIStackView(arrangedSubviews: [title, field, connect, scan, status])
        stack.axis = .vertical
        stack.spacing = 14
        stack.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: view.leadingAnchor, constant: 24),
            stack.trailingAnchor.constraint(equalTo: view.trailingAnchor, constant: -24),
            stack.centerYAnchor.constraint(equalTo: view.centerYAnchor),
        ])

        // Opened from a phonebox://pair link (the pairing page's button): claim it right away
        if let link { connectWith(link) }
    }

    @objc private func connectTap() {
        guard let link = PairLink(urlString: field.text?.trimmingCharacters(in: .whitespacesAndNewlines) ?? "") else {
            status.text = "That is not a PhoneBox pairing link."
            return
        }
        connectWith(link)
    }

    // The QR code on the computer: scanned with the same PairLink rules, and the claim follows at once
    @objc private func scanTap() {
        let scanner = LegacyQRScannerViewController()
        scanner.onLink = { [weak self] link in self?.connectWith(link) }
        scanner.modalPresentationStyle = .fullScreen
        present(scanner, animated: true)
    }

    private func connectWith(_ link: PairLink) {
        connect.isEnabled = false
        status.text = "Claiming a token from \(link.computerName)…"
        agent.claim(link) { [weak self] result in
            guard let self else { return }
            self.connect.isEnabled = true
            switch result {
            case .success(let computer):
                do {
                    let store = KeychainStore()
                    try store.save([computer] + store.load().filter { $0.id != computer.id })
                    self.onPaired?()
                } catch {
                    self.status.text = "The token could not be saved in the Keychain."
                }
            case .failure(let error):
                self.status.text = LegacyAgent.describe(error, computer: link.computerName)
            }
        }
    }
}

extension LegacyPairViewController: UITextFieldDelegate {
    func textFieldShouldReturn(_ textField: UITextField) -> Bool {
        textField.resignFirstResponder()
        connectTap()
        return true
    }
}