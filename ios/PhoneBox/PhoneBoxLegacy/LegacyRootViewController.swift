import UIKit
import PhoneBoxKit

// One screen at a time: the pairing form while nothing is paired, the paired computers once a token is
// saved. The tokens stay in the Keychain (the same KeychainStore the SwiftUI build uses). With several
// computers the panel's own switcher picks among them (selectPc), and this screen rebuilds the panel
// around the picked one; the bar always names the active computer.
final class LegacyRootViewController: UIViewController {
    private let keychain = KeychainStore()
    private var computers: [PairedComputer] = []
    private var activeID: String?

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .white
        showCurrent()
    }

    /// A phonebox://pair link arrived (the pairing page's "Open in PhoneBox" button).
    func open(_ url: URL) {
        showPair(with: PairLink(url: url))
    }

    private func showCurrent() {
        computers = keychain.load()
        if computers.isEmpty {
            activeID = nil
            showPair(with: nil)
        } else {
            if let activeID, computers.contains(where: { $0.id == activeID }) {} else { activeID = computers.first?.id }
            showPaired()
        }
    }

    private func showPair(with link: PairLink?) {
        resetView()
        let pair = LegacyPairViewController()
        pair.link = link
        pair.onPaired = { [weak self] in self?.showCurrent() }
        addChild(pair)
        pair.view.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(pair.view)
        NSLayoutConstraint.activate([
            pair.view.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            pair.view.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            pair.view.topAnchor.constraint(equalTo: view.safeAreaLayoutGuide.topAnchor),
            pair.view.bottomAnchor.constraint(equalTo: view.bottomAnchor),
        ])
        pair.didMove(toParent: self)
    }

    private func showPaired() {
        resetView()
        guard let active = computers.first(where: { $0.id == activeID }) ?? computers.first else { return }

        // A slim bar over the panel: the active computer's name and the way out. The panel itself is the
        // web app in a WKWebView, served from the bundle and bridged to the agent natively.
        let bar = UIView()
        bar.translatesAutoresizingMaskIntoConstraints = false
        bar.backgroundColor = .white

        let name = UILabel()
        name.text = active.name
        name.font = .systemFont(ofSize: 15, weight: .semibold)
        name.textColor = .black

        let unpair = UIButton(type: .system)
        unpair.setTitle("Unpair", for: .normal)
        unpair.addTarget(self, action: #selector(unpairTap), for: .touchUpInside)

        bar.addSubview(name)
        bar.addSubview(unpair)
        view.addSubview(bar)
        NSLayoutConstraint.activate([
            bar.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            bar.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            bar.topAnchor.constraint(equalTo: view.safeAreaLayoutGuide.topAnchor),
            bar.heightAnchor.constraint(equalToConstant: 44),
            name.leadingAnchor.constraint(equalTo: bar.leadingAnchor, constant: 16),
            name.centerYAnchor.constraint(equalTo: bar.centerYAnchor),
            unpair.trailingAnchor.constraint(equalTo: bar.trailingAnchor, constant: -16),
            unpair.centerYAnchor.constraint(equalTo: bar.centerYAnchor),
        ])

        let panel = LegacyPanelViewController(computer: active, computers: computers) { [weak self] id in
            self?.select(id)
        }
        panel.view.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(panel.view)
        NSLayoutConstraint.activate([
            panel.view.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            panel.view.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            panel.view.topAnchor.constraint(equalTo: bar.bottomAnchor),
            panel.view.bottomAnchor.constraint(equalTo: view.bottomAnchor),
        ])
        addChild(panel)
        panel.didMove(toParent: self)
    }

    /// The panel's computer switcher picked another paired computer: rebuild the panel around it.
    private func select(_ id: String) {
        guard id != activeID, computers.contains(where: { $0.id == id }) else { return }
        activeID = id
        showCurrent()
    }

    @objc private func unpairTap() {
        try? keychain.delete()
        showCurrent()
    }

    private func resetView() {
        for child in children {
            child.willMove(toParent: nil)
            child.view.removeFromSuperview()
            child.removeFromParent()
            child.didMove(toParent: nil)
        }
        for sub in view.subviews { sub.removeFromSuperview() }
    }
}