import AVFoundation
import UIKit
import PhoneBoxKit

// The pairing QR code the computer's agent shows, scanned with the same rules as the modern build:
// the camera preview, a metadata output for QR codes, and PairLink on what comes back — a code that
// is not a pairing link is ignored and scanning goes on. Every API here is iOS 12: the permission
// request is the callback one (the async one needs iOS 16), and the session runs on its own serial
// queue like the modern scanner's.
final class LegacyQRScannerViewController: UIViewController {
    /// The pairing link the scanned code carried; absent when the user cancelled or denied the camera.
    var onLink: ((PairLink) -> Void)?

    private let session = AVCaptureSession()
    private let sessionQueue = DispatchQueue(label: "phonebox.legacy.qr")
    private let preview = UIView()
    private var previewLayer: AVCaptureVideoPreviewLayer?
    private var configured = false
    private var hasDelivered = false

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .black

        preview.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(preview)
        NSLayoutConstraint.activate([
            preview.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            preview.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            preview.topAnchor.constraint(equalTo: view.topAnchor),
            preview.bottomAnchor.constraint(equalTo: view.bottomAnchor),
        ])

        let cancel = UIButton(type: .system)
        cancel.setTitle("Cancel", for: .normal)
        cancel.addTarget(self, action: #selector(cancelTap), for: .touchUpInside)
        cancel.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(cancel)
        NSLayoutConstraint.activate([
            cancel.trailingAnchor.constraint(equalTo: view.trailingAnchor, constant: -16),
            cancel.bottomAnchor.constraint(equalTo: view.safeAreaLayoutGuide.bottomAnchor, constant: -16),
        ])

        AVCaptureDevice.requestAccess(for: .video) { [weak self] granted in
            DispatchQueue.main.async {
                guard let self else { return }
                if granted { self.configure() } else { self.dismiss(animated: true) }
            }
        }
    }

    override func viewDidLayoutSubviews() {
        super.viewDidLayoutSubviews()
        previewLayer?.frame = preview.bounds
    }

    override func viewWillDisappear(_ animated: Bool) {
        super.viewWillDisappear(animated)
        sessionQueue.async { if self.session.isRunning { self.session.stopRunning() } }
    }

    private func configure() {
        guard !configured else { return }
        configured = true
        sessionQueue.async {
            guard let device = AVCaptureDevice.default(for: .video),
                  let input = try? AVCaptureDeviceInput(device: device),
                  self.session.canAddInput(input) else { return }
            self.session.beginConfiguration()
            self.session.addInput(input)
            let output = AVCaptureMetadataOutput()
            if self.session.canAddOutput(output) {
                self.session.addOutput(output)
                output.setMetadataObjectsDelegate(self, queue: .main)
                if output.availableMetadataObjectTypes.contains(.qr) {
                    output.metadataObjectTypes = [.qr]
                }
            }
            self.session.commitConfiguration()
            self.session.startRunning()
            DispatchQueue.main.async {
                let layer = AVCaptureVideoPreviewLayer(session: self.session)
                layer.videoGravity = .resizeAspectFill
                layer.frame = self.preview.bounds
                self.preview.layer.sublayers?.forEach { $0.removeFromSuperlayer() }
                self.preview.layer.addSublayer(layer)
                self.previewLayer = layer
            }
        }
    }

    @objc private func cancelTap() {
        dismiss(animated: true)
    }
}

extension LegacyQRScannerViewController: AVCaptureMetadataOutputObjectsDelegate {
    func metadataOutput(
        _ output: AVCaptureMetadataOutput,
        didOutput metadataObjects: [AVMetadataObject],
        from connection: AVCaptureConnection
    ) {
        guard !hasDelivered,
              let object = metadataObjects.first as? AVMetadataMachineReadableCodeObject,
              object.type == .qr,
              let value = object.stringValue,
              let link = PairLink(urlString: value) else { return }
        hasDelivered = true
        sessionQueue.async { if self.session.isRunning { self.session.stopRunning() } }
        onLink?(link)
        dismiss(animated: true)
    }
}