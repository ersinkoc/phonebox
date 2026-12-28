import UIKit
import PhoneBoxKit

// One screen at a time: the pairing form while nothing is paired, the paired computer once a token is
// saved. The token itself stays in the Keychain (the same KeychainStore the SwiftUI build uses); this
// screen only ever shows its name and check code.
final class LegacyRootViewController: UIViewController {
    private let keychain = KeychainStore()

    override func viewDidLoad() {
        super.viewDidLoad()
        // iOS 12 has no systemBackground/secondaryLabel/dark-mode adaptation: the legacy build is light-only
        view.backgroundColor = .white
        showCurrent()
    }

    /// A phonebox://pair link arrived (the pairing page's "Open in PhoneBox" button).
    func open(_ url: URL) {
        showPair(with: PairLink(url: url))
    }

    private func showCurrent() {
        let computers = keychain.load()
        if let computer = computers.first {
            showPaired(computer)
        } else {
            showPair(with: nil)
        }
    }

    private func showPair(with link: PairLink?) {
        let pair = LegacyPairViewController()
        pair.link = link
        pair.onPaired = { [weak self] in self?.showCurrent() }
        embed(pair)
    }

    private func showPaired(_ computer: PairedComputer) {
        let stack = UIStackView()
        stack.axis = .vertical
        stack.spacing = 14
        stack.alignment = .center
        stack.translatesAutoresizingMaskIntoConstraints = false

        let name = UILabel()
        name.text = computer.name
        name.font = .systemFont(ofSize: 28, weight: .bold)
        name.textAlignment = .center

        let check = UILabel()
        check.text = "Check code: \(computer.checkCode)"
        check.font = .systemFont(ofSize: 17, weight: .regular)
        check.textColor = .lightGray
        check.textAlignment = .center

        // The panel host (the WKWebView with the proxied agent) arrives with the next step of this build;
        // until then the screen says so instead of showing an empty web view.
        let note = UILabel()
        note.text = "Paired. The panel arrives in the next step of the iOS 12 build."
        note.font = .systemFont(ofSize: 14)
        note.textColor = .lightGray
        note.textAlignment = .center
        note.numberOfLines = 0

        let unpair = UIButton(type: .system)
        unpair.setTitle("Unpair", for: .normal)
        unpair.addTarget(self, action: #selector(unpairTap), for: .touchUpInside)

        stack.addArrangedSubview(name)
        stack.addArrangedSubview(check)
        stack.addArrangedSubview(note)
        stack.addArrangedSubview(unpair)
        view.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.centerXAnchor.constraint(equalTo: view.centerXAnchor),
            stack.centerYAnchor.constraint(equalTo: view.centerYAnchor),
            stack.leadingAnchor.constraint(greaterThanOrEqualTo: view.leadingAnchor, constant: 24),
            stack.trailingAnchor.constraint(lessThanOrEqualTo: view.trailingAnchor, constant: -24),
        ])
        self.pairedComputer = computer
    }

    private var pairedComputer: PairedComputer?

    @objc private func unpairTap() {
        try? keychain.delete()
        showCurrent()
    }

    private func embed(_ child: UIViewController) {
        for sub in view.subviews where sub != child { sub.removeFromSuperview() }
        child.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(child)
        NSLayoutConstraint.activate([
            child.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            child.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            child.topAnchor.constraint(equalTo: view.safeAreaLayoutGuide.topAnchor),
            child.bottomAnchor.constraint(equalTo: view.bottomAnchor),
        ])
    }
}