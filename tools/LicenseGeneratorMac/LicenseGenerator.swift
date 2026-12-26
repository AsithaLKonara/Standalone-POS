import Cocoa
import Foundation

// MARK: - Models

struct LicensePayload: Codable {
    let product: String
    let customerName: String
    let edition: String
    let installationId: String
    let issuedAtUtc: String
}

struct IssuedLicenseRecord: Codable {
    let customerName: String
    let edition: String
    let deviceCode: String
    let activationCode: String
    let issuedAtUtc: String
    var status: String?
    var notes: String?
}

// MARK: - Crypto & Storage Engine

final class LicenseEngine {
    static let expectedProduct = "XONIT-RETAIL-POS"
    static let codePrefix = "XONIT1"

    let storageDir: URL
    var privateKeyURL: URL { storageDir.appendingPathComponent("private_key.pem") }
    var publicKeyURL: URL { storageDir.appendingPathComponent("public_key.pem") }
    var historyURL: URL { storageDir.appendingPathComponent("issued_licenses.json") }

    init() {
        let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first!
        storageDir = appSupport.appendingPathComponent("XONIT/LicenseGenerator", isDirectory: true)
        try? FileManager.default.createDirectory(at: storageDir, withIntermediateDirectories: true)
    }

    func ensureKeyPair() throws {
        let fm = FileManager.default
        if fm.fileExists(atPath: privateKeyURL.path) && fm.fileExists(atPath: publicKeyURL.path) {
            return
        }

        // Generate RSA-2048 private key (PKCS#8/PEM compatible with .NET & openssl)
        try runOpenSSL(["genrsa", "-out", privateKeyURL.path, "2048"])
        // Restrict private key permissions to owner only (chmod 600)
        try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: privateKeyURL.path)
        // Extract SPKI public key PEM (compatible with .NET RSA.ImportFromPem)
        try runOpenSSL(["rsa", "-in", privateKeyURL.path, "-pubout", "-out", publicKeyURL.path])
    }

    func readPublicKeyPem() throws -> String {
        try ensureKeyPair()
        return try String(contentsOf: publicKeyURL, encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines)
    }

    func generateActivationCode(customerName: String, edition: String, deviceCode: String) throws -> IssuedLicenseRecord {
        try ensureKeyPair()

        let normalizedDevice = deviceCode
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .uppercased()
            .replacingOccurrences(of: " ", with: "")

        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime]
        let issuedAt = formatter.string(from: Date())

        let payload = LicensePayload(
            product: Self.expectedProduct,
            customerName: customerName.trimmingCharacters(in: .whitespacesAndNewlines),
            edition: edition,
            installationId: normalizedDevice,
            issuedAtUtc: issuedAt
        )

        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        let payloadData = try encoder.encode(payload)

        // Sign payload with RSA-SHA256 PKCS#1 v1.5 using /usr/bin/openssl
        let tmpDir = FileManager.default.temporaryDirectory
        let payloadFile = tmpDir.appendingPathComponent("xonit_payload_\(UUID().uuidString).json")
        let sigFile = tmpDir.appendingPathComponent("xonit_sig_\(UUID().uuidString).bin")
        defer {
            try? FileManager.default.removeItem(at: payloadFile)
            try? FileManager.default.removeItem(at: sigFile)
        }

        try payloadData.write(to: payloadFile)
        try runOpenSSL(["dgst", "-sha256", "-sign", privateKeyURL.path, "-out", sigFile.path, payloadFile.path])
        let sigData = try Data(contentsOf: sigFile)

        let code = "\(Self.codePrefix).\(Self.base64UrlEncode(payloadData)).\(Self.base64UrlEncode(sigData))"
        let record = IssuedLicenseRecord(
            customerName: payload.customerName,
            edition: payload.edition,
            deviceCode: payload.installationId,
            activationCode: code,
            issuedAtUtc: issuedAt,
            status: "Active",
            notes: nil
        )
        appendHistory(record)
        return record
    }

    func markTransferred(deviceCode: String, issuedAtUtc: String) {
        var list = loadHistory()
        for i in list.indices {
            if list[i].deviceCode == deviceCode && list[i].issuedAtUtc == issuedAtUtc {
                list[i].status = "Transferred"
            }
        }
        saveHistory(list)
    }

    func loadHistory() -> [IssuedLicenseRecord] {
        guard let data = try? Data(contentsOf: historyURL),
              let records = try? JSONDecoder().decode([IssuedLicenseRecord].self, from: data) else {
            return []
        }
        return records
    }

    private func appendHistory(_ record: IssuedLicenseRecord) {
        var list = loadHistory()
        list.insert(record, at: 0)
        saveHistory(list)
    }

    private func saveHistory(_ list: [IssuedLicenseRecord]) {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        if let data = try? encoder.encode(list) {
            try? data.write(to: historyURL)
        }
    }

    private func runOpenSSL(_ args: [String]) throws {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/openssl")
        proc.arguments = args
        let errPipe = Pipe()
        proc.standardError = errPipe
        proc.standardOutput = Pipe()
        try proc.run()
        proc.waitUntilExit()
        if proc.terminationStatus != 0 {
            let errData = errPipe.fileHandleForReading.readDataToEndOfFile()
            let errStr = String(data: errData, encoding: .utf8) ?? "Unknown openssl error"
            throw NSError(domain: "XONITLicense", code: Int(proc.terminationStatus), userInfo: [NSLocalizedDescriptionKey: errStr])
        }
    }

    static func base64UrlEncode(_ data: Data) -> String {
        return data.base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }
}

// MARK: - CLI mode for automation & cross-language testing

let cliArgs = CommandLine.arguments
if cliArgs.contains("--init-keys") {
    let engine = LicenseEngine()
    try! engine.ensureKeyPair()
    print(try! engine.readPublicKeyPem())
    exit(0)
}
if let idx = cliArgs.firstIndex(of: "--sign"), idx + 3 < cliArgs.count {
    let engine = LicenseEngine()
    let rec = try! engine.generateActivationCode(customerName: cliArgs[idx + 1], edition: cliArgs[idx + 2], deviceCode: cliArgs[idx + 3])
    print(rec.activationCode)
    exit(0)
}

// MARK: - macOS AppKit UI (macOS 12 Monterey compatible)

final class AppDelegate: NSObject, NSApplicationDelegate, NSTableViewDataSource, NSTableViewDelegate, NSTextFieldDelegate {
    private var window: NSWindow!
    private let engine = LicenseEngine()
    private var allHistory: [IssuedLicenseRecord] = []
    private var history: [IssuedLicenseRecord] = []

    private let customerField = NSTextField()
    private let deviceField = NSTextField()
    private let editionPopup = NSPopUpButton()
    private let searchField = NSTextField()
    private let outputView = NSTextView()
    private let statusLabel = NSTextField(labelWithString: "")
    private let tableView = NSTableView()

    // Palette matching XONIT design system
    private let primaryColor = NSColor(calibratedRed: 0.082, green: 0.369, blue: 0.937, alpha: 1.0) // #155EEF
    private let navyColor = NSColor(calibratedRed: 0.063, green: 0.165, blue: 0.337, alpha: 1.0)    // #102A56
    private let bgColor = NSColor(calibratedRed: 0.969, green: 0.976, blue: 0.988, alpha: 1.0)      // #F7F9FC

    func applicationDidFinishLaunching(_ notification: Notification) {
        do {
            try engine.ensureKeyPair()
        } catch {
            let alert = NSAlert(error: error)
            alert.runModal()
        }

        allHistory = engine.loadHistory()
        history = allHistory
        buildUI()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    private func buildUI() {
        let frame = NSRect(x: 0, y: 0, width: 780, height: 640)
        window = NSWindow(
            contentRect: frame,
            styleMask: [.titled, .closable, .miniaturizable],
            backing: .buffered,
            defer: false
        )
        window.title = "XONIT Retail POS — Lifetime License Generator"
        window.center()

        let root = NSView(frame: frame)
        root.wantsLayer = true
        root.layer?.backgroundColor = bgColor.cgColor
        window.contentView = root

        // Header banner
        let header = NSView(frame: NSRect(x: 0, y: 564, width: 780, height: 76))
        header.wantsLayer = true
        header.layer?.backgroundColor = navyColor.cgColor
        root.addSubview(header)

        let title = makeLabel("XONIT License Key Generator", size: 19, bold: true, color: .white)
        title.frame = NSRect(x: 24, y: 36, width: 520, height: 28)
        header.addSubview(title)

        let subtitle = makeLabel("Offline RSA-2048 Lifetime Licensing · Private key stored securely on this Mac", size: 11.5, bold: false, color: NSColor(white: 0.82, alpha: 1))
        subtitle.frame = NSRect(x: 24, y: 14, width: 540, height: 18)
        header.addSubview(subtitle)

        let copyPubBtn = NSButton(title: "Copy Public Key", target: self, action: #selector(copyPublicKey))
        copyPubBtn.bezelStyle = .rounded
        copyPubBtn.frame = NSRect(x: 616, y: 22, width: 140, height: 32)
        header.addSubview(copyPubBtn)

        // Form card
        let card = makeCard(frame: NSRect(x: 20, y: 300, width: 740, height: 244))
        root.addSubview(card)

        let custLbl = makeLabel("CUSTOMER / STORE NAME", size: 10.5, bold: true, color: .secondaryLabelColor)
        custLbl.frame = NSRect(x: 20, y: 204, width: 320, height: 16)
        card.addSubview(custLbl)

        customerField.frame = NSRect(x: 20, y: 174, width: 420, height: 26)
        customerField.placeholderString = "e.g. City Super Mart"
        card.addSubview(customerField)

        let edLbl = makeLabel("EDITION", size: 10.5, bold: true, color: .secondaryLabelColor)
        edLbl.frame = NSRect(x: 460, y: 204, width: 240, height: 16)
        card.addSubview(edLbl)

        editionPopup.frame = NSRect(x: 460, y: 173, width: 260, height: 28)
        editionPopup.addItems(withTitles: ["Lifetime Standard", "Lifetime Pro", "Lifetime Multi-Counter"])
        card.addSubview(editionPopup)

        let devLbl = makeLabel("CUSTOMER DEVICE CODE (FROM POS ACTIVATION SCREEN)", size: 10.5, bold: true, color: .secondaryLabelColor)
        devLbl.frame = NSRect(x: 20, y: 142, width: 480, height: 16)
        card.addSubview(devLbl)

        deviceField.frame = NSRect(x: 20, y: 112, width: 420, height: 26)
        deviceField.placeholderString = "XDEV-XXXX-XXXX-XXXX-XXXX"
        deviceField.font = NSFont.monospacedSystemFont(ofSize: 12.5, weight: .medium)
        card.addSubview(deviceField)

        let genBtn = NSButton(title: "Generate Lifetime License Key", target: self, action: #selector(generateKey))
        genBtn.bezelStyle = .rounded
        genBtn.wantsLayer = true
        genBtn.contentTintColor = primaryColor
        genBtn.font = NSFont.systemFont(ofSize: 12.5, weight: .semibold)
        genBtn.frame = NSRect(x: 460, y: 109, width: 260, height: 32)
        card.addSubview(genBtn)

        let outLbl = makeLabel("GENERATED ACTIVATION CODE", size: 10.5, bold: true, color: .secondaryLabelColor)
        outLbl.frame = NSRect(x: 20, y: 84, width: 320, height: 16)
        card.addSubview(outLbl)

        let outScroll = NSScrollView(frame: NSRect(x: 20, y: 38, width: 510, height: 42))
        outScroll.hasVerticalScroller = true
        outScroll.borderType = .bezelBorder
        outputView.frame = NSRect(x: 0, y: 0, width: 510, height: 42)
        outputView.isEditable = false
        outputView.font = NSFont.monospacedSystemFont(ofSize: 10, weight: .regular)
        outScroll.documentView = outputView
        card.addSubview(outScroll)

        let copyBtn = NSButton(title: "Copy Code", target: self, action: #selector(copyCode))
        copyBtn.bezelStyle = .rounded
        copyBtn.frame = NSRect(x: 540, y: 46, width: 88, height: 30)
        card.addSubview(copyBtn)

        let saveBtn = NSButton(title: "Save .lic", target: self, action: #selector(saveLicFile))
        saveBtn.bezelStyle = .rounded
        saveBtn.frame = NSRect(x: 632, y: 46, width: 88, height: 30)
        card.addSubview(saveBtn)

        statusLabel.frame = NSRect(x: 20, y: 10, width: 700, height: 18)
        statusLabel.font = NSFont.systemFont(ofSize: 11)
        statusLabel.textColor = .secondaryLabelColor
        statusLabel.stringValue = "Ready. Keys stored at: \(engine.storageDir.path)"
        card.addSubview(statusLabel)

        // History card
        let histCard = makeCard(frame: NSRect(x: 20, y: 20, width: 740, height: 262))
        root.addSubview(histCard)

        let histTitle = makeLabel("ISSUED LICENSES HISTORY", size: 10.5, bold: true, color: .secondaryLabelColor)
        histTitle.frame = NSRect(x: 20, y: 230, width: 190, height: 16)
        histCard.addSubview(histTitle)

        searchField.frame = NSRect(x: 215, y: 225, width: 195, height: 24)
        searchField.placeholderString = "Search store or device..."
        searchField.delegate = self
        histCard.addSubview(searchField)

        let transferBtn = NSButton(title: "Mark Transferred", target: self, action: #selector(transferSelectedHistory))
        transferBtn.bezelStyle = .rounded
        transferBtn.frame = NSRect(x: 422, y: 224, width: 142, height: 28)
        histCard.addSubview(transferBtn)

        let copyHistBtn = NSButton(title: "Copy Selected Key", target: self, action: #selector(copySelectedHistory))
        copyHistBtn.bezelStyle = .rounded
        copyHistBtn.frame = NSRect(x: 572, y: 224, width: 148, height: 28)
        histCard.addSubview(copyHistBtn)

        let scroll = NSScrollView(frame: NSRect(x: 20, y: 16, width: 700, height: 202))
        scroll.hasVerticalScroller = true
        scroll.borderType = .bezelBorder

        let cols: [(String, String, CGFloat)] = [
            ("customer", "Customer / Store", 170),
            ("device", "Device Code", 180),
            ("edition", "Edition", 125),
            ("status", "Status", 82),
            ("date", "Issued (UTC)", 130)
        ]
        for (id, heading, width) in cols {
            let col = NSTableColumn(identifier: NSUserInterfaceItemIdentifier(id))
            col.title = heading
            col.width = width
            tableView.addTableColumn(col)
        }
        tableView.dataSource = self
        tableView.delegate = self
        tableView.usesAlternatingRowBackgroundColors = true
        tableView.rowHeight = 24
        scroll.documentView = tableView
        histCard.addSubview(scroll)
    }

    @objc private func generateKey() {
        let customer = customerField.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        let device = deviceField.stringValue.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        let edition = editionPopup.titleOfSelectedItem ?? "Lifetime Standard"

        guard !customer.isEmpty else {
            statusLabel.textColor = .systemRed
            statusLabel.stringValue = "Please enter the customer or store name."
            return
        }
        guard device.hasPrefix("XDEV-") && device.count >= 19 else {
            statusLabel.textColor = .systemRed
            statusLabel.stringValue = "Invalid Device Code. Expected format: XDEV-XXXX-XXXX-XXXX-XXXX"
            return
        }

        do {
            let record = try engine.generateActivationCode(customerName: customer, edition: edition, deviceCode: device)
            outputView.string = record.activationCode
            allHistory = engine.loadHistory()
            applySearchFilter()
            statusLabel.textColor = .systemGreen
            statusLabel.stringValue = "Generated lifetime license for \(customer) (\(device))."
        } catch {
            statusLabel.textColor = .systemRed
            statusLabel.stringValue = "Error: \(error.localizedDescription)"
        }
    }

    @objc private func copyCode() {
        guard !outputView.string.isEmpty else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(outputView.string, forType: .string)
        statusLabel.textColor = primaryColor
        statusLabel.stringValue = "Activation code copied to clipboard."
    }

    @objc private func saveLicFile() {
        guard !outputView.string.isEmpty else { return }
        let panel = NSSavePanel()
        let safeName = customerField.stringValue.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: " ", with: "_")
        panel.nameFieldStringValue = "\(safeName.isEmpty ? "xonit_license" : safeName).lic"
        if panel.runModal() == .OK, let url = panel.url {
            try? outputView.string.write(to: url, atomically: true, encoding: .utf8)
            statusLabel.textColor = .systemGreen
            statusLabel.stringValue = "Saved license file to \(url.lastPathComponent)"
        }
    }

    @objc private func copyPublicKey() {
        if let pem = try? engine.readPublicKeyPem() {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(pem, forType: .string)
            statusLabel.textColor = primaryColor
            statusLabel.stringValue = "RSA Public Key PEM copied to clipboard."
        }
    }

    @objc private func copySelectedHistory() {
        let row = tableView.selectedRow
        guard row >= 0 && row < history.count else { return }
        let rec = history[row]
        outputView.string = rec.activationCode
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(rec.activationCode, forType: .string)
        statusLabel.textColor = primaryColor
        statusLabel.stringValue = "Copied license key for \(rec.customerName)."
    }

    @objc private func transferSelectedHistory() {
        let row = tableView.selectedRow
        guard row >= 0 && row < history.count else { return }
        let rec = history[row]
        engine.markTransferred(deviceCode: rec.deviceCode, issuedAtUtc: rec.issuedAtUtc)
        allHistory = engine.loadHistory()
        applySearchFilter()
        // Pre-fill customer & edition for fast replacement-PC re-issue
        customerField.stringValue = rec.customerName
        editionPopup.selectItem(withTitle: rec.edition)
        deviceField.stringValue = ""
        deviceField.becomeFirstResponder()
        statusLabel.textColor = primaryColor
        statusLabel.stringValue = "Marked \(rec.deviceCode) as Transferred. Enter the new computer's Device Code to re-issue."
    }

    func controlTextDidChange(_ obj: Notification) {
        applySearchFilter()
    }

    private func applySearchFilter() {
        let q = searchField.stringValue.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if q.isEmpty {
            history = allHistory
        } else {
            history = allHistory.filter {
                $0.customerName.lowercased().contains(q)
                    || $0.deviceCode.lowercased().contains(q)
                    || $0.edition.lowercased().contains(q)
                    || ($0.status ?? "Active").lowercased().contains(q)
            }
        }
        tableView.reloadData()
    }

    func numberOfRows(in tableView: NSTableView) -> Int { history.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let rec = history[row]
        let text: String
        switch tableColumn?.identifier.rawValue {
        case "customer": text = rec.customerName
        case "device": text = rec.deviceCode
        case "edition": text = rec.edition
        case "status": text = rec.status ?? "Active"
        case "date": text = String(rec.issuedAtUtc.prefix(19)).replacingOccurrences(of: "T", with: " ")
        default: text = ""
        }
        let lbl = NSTextField(labelWithString: text)
        lbl.font = tableColumn?.identifier.rawValue == "device"
            ? NSFont.monospacedSystemFont(ofSize: 11, weight: .regular)
            : NSFont.systemFont(ofSize: 11.5)
        lbl.lineBreakMode = .byTruncatingTail
        return lbl
    }

    private func makeCard(frame: NSRect) -> NSView {
        let v = NSView(frame: frame)
        v.wantsLayer = true
        v.layer?.backgroundColor = NSColor.white.cgColor
        v.layer?.cornerRadius = 8
        v.layer?.borderWidth = 1
        v.layer?.borderColor = NSColor(calibratedRed: 0.894, green: 0.906, blue: 0.925, alpha: 1.0).cgColor // #E4E7EC
        return v
    }

    private func makeLabel(_ text: String, size: CGFloat, bold: Bool, color: NSColor) -> NSTextField {
        let l = NSTextField(labelWithString: text)
        l.font = bold ? NSFont.systemFont(ofSize: size, weight: .semibold) : NSFont.systemFont(ofSize: size)
        l.textColor = color
        return l
    }
}

let app = NSApplication.shared
app.setActivationPolicy(.regular)
let delegate = AppDelegate()
app.delegate = delegate
app.run()
