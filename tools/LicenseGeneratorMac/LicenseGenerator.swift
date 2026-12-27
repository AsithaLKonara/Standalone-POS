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

    // Palette matching XONIT design system (Light-only, WCAG >= 4.5:1 contrast)
    private let primaryColor = NSColor(calibratedRed: 0.082, green: 0.369, blue: 0.937, alpha: 1.0) // #155EEF
    private let navyColor = NSColor(calibratedRed: 0.063, green: 0.165, blue: 0.337, alpha: 1.0)    // #102A56
    private let bgColor = NSColor(calibratedRed: 0.969, green: 0.976, blue: 0.988, alpha: 1.0)      // #F7F9FC
    private let textPrimary = NSColor(calibratedRed: 0.090, green: 0.125, blue: 0.200, alpha: 1.0)  // #172033
    private let textSecondary = NSColor(calibratedRed: 0.278, green: 0.329, blue: 0.404, alpha: 1.0)// #475467
    private let softBg = NSColor(calibratedRed: 0.949, green: 0.957, blue: 0.969, alpha: 1.0)       // #F2F4F7
    private let borderColor = NSColor(calibratedRed: 0.816, green: 0.835, blue: 0.867, alpha: 1.0)  // #D0D5DD

    func applicationDidFinishLaunching(_ notification: Notification) {
        // Force Light Aqua appearance so macOS Dark Mode never turns text white-on-white or table dark
        NSApp.appearance = NSAppearance(named: .aqua)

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
        let frame = NSRect(x: 0, y: 0, width: 820, height: 660)
        window = NSWindow(
            contentRect: frame,
            styleMask: [.titled, .closable, .miniaturizable],
            backing: .buffered,
            defer: false
        )
        window.title = "XONIT Retail POS — Lifetime License Generator"
        window.appearance = NSAppearance(named: .aqua)
        window.backgroundColor = bgColor
        window.center()

        let root = NSView(frame: frame)
        root.wantsLayer = true
        root.layer?.backgroundColor = bgColor.cgColor
        root.appearance = NSAppearance(named: .aqua)
        window.contentView = root

        // Header banner
        let header = NSView(frame: NSRect(x: 0, y: 584, width: 820, height: 76))
        header.wantsLayer = true
        header.layer?.backgroundColor = navyColor.cgColor
        root.addSubview(header)

        let title = makeLabel("XONIT License Key Generator", size: 19, bold: true, color: .white)
        title.frame = NSRect(x: 24, y: 36, width: 520, height: 28)
        header.addSubview(title)

        let subtitle = makeLabel("Offline RSA-2048 Lifetime Licensing · Private key stored securely on this Mac", size: 11.5, bold: false, color: NSColor(white: 0.85, alpha: 1))
        subtitle.frame = NSRect(x: 24, y: 14, width: 540, height: 18)
        header.addSubview(subtitle)

        let copyPubBtn = makeHeaderButton("Copy Public Key", action: #selector(copyPublicKey))
        copyPubBtn.frame = NSRect(x: 652, y: 22, width: 144, height: 32)
        header.addSubview(copyPubBtn)

        // Form card
        let card = makeCard(frame: NSRect(x: 20, y: 312, width: 780, height: 252))
        root.addSubview(card)

        let custLbl = makeLabel("CUSTOMER / STORE NAME", size: 10.5, bold: true, color: textSecondary)
        custLbl.frame = NSRect(x: 20, y: 212, width: 320, height: 16)
        card.addSubview(custLbl)

        styleTextField(customerField, placeholder: "e.g. City Super Mart", frame: NSRect(x: 20, y: 180, width: 452, height: 28))
        card.addSubview(customerField)

        let edLbl = makeLabel("EDITION", size: 10.5, bold: true, color: textSecondary)
        edLbl.frame = NSRect(x: 492, y: 212, width: 240, height: 16)
        card.addSubview(edLbl)

        editionPopup.frame = NSRect(x: 492, y: 180, width: 268, height: 28)
        editionPopup.appearance = NSAppearance(named: .aqua)
        editionPopup.addItems(withTitles: ["Lifetime Standard", "Lifetime Pro", "Lifetime Multi-Counter"])
        card.addSubview(editionPopup)

        let devLbl = makeLabel("CUSTOMER DEVICE CODE (FROM POS ACTIVATION SCREEN)", size: 10.5, bold: true, color: textSecondary)
        devLbl.frame = NSRect(x: 20, y: 148, width: 480, height: 16)
        card.addSubview(devLbl)

        styleTextField(deviceField, placeholder: "XDEV-XXXX-XXXX-XXXX-XXXX", frame: NSRect(x: 20, y: 116, width: 452, height: 28))
        deviceField.font = NSFont.monospacedSystemFont(ofSize: 12.5, weight: .medium)
        card.addSubview(deviceField)

        let genBtn = makePrimaryButton("Generate Lifetime License Key", action: #selector(generateKey))
        genBtn.frame = NSRect(x: 492, y: 114, width: 268, height: 32)
        card.addSubview(genBtn)

        let outLbl = makeLabel("GENERATED ACTIVATION CODE", size: 10.5, bold: true, color: textSecondary)
        outLbl.frame = NSRect(x: 20, y: 86, width: 320, height: 16)
        card.addSubview(outLbl)

        let outScroll = NSScrollView(frame: NSRect(x: 20, y: 38, width: 536, height: 44))
        outScroll.hasVerticalScroller = true
        outScroll.borderType = .lineBorder
        outScroll.wantsLayer = true
        outScroll.layer?.cornerRadius = 6
        outScroll.layer?.borderWidth = 1
        outScroll.layer?.borderColor = borderColor.cgColor
        outScroll.backgroundColor = softBg
        outputView.frame = NSRect(x: 0, y: 0, width: 536, height: 44)
        outputView.isEditable = false
        outputView.isSelectable = true
        outputView.backgroundColor = softBg
        outputView.textColor = navyColor
        outputView.insertionPointColor = primaryColor
        outputView.textContainerInset = NSSize(width: 6, height: 6)
        outputView.font = NSFont.monospacedSystemFont(ofSize: 10.5, weight: .regular)
        outScroll.documentView = outputView
        card.addSubview(outScroll)

        let copyBtn = makeSecondaryButton("Copy Code", action: #selector(copyCode))
        copyBtn.frame = NSRect(x: 568, y: 44, width: 94, height: 32)
        card.addSubview(copyBtn)

        let saveBtn = makeSecondaryButton("Save .lic", action: #selector(saveLicFile))
        saveBtn.frame = NSRect(x: 670, y: 44, width: 90, height: 32)
        card.addSubview(saveBtn)

        statusLabel.frame = NSRect(x: 20, y: 10, width: 740, height: 18)
        statusLabel.font = NSFont.systemFont(ofSize: 11)
        statusLabel.textColor = textSecondary
        statusLabel.stringValue = "Ready. Keys stored at: \(engine.storageDir.path)"
        card.addSubview(statusLabel)

        // History card
        let histCard = makeCard(frame: NSRect(x: 20, y: 20, width: 780, height: 272))
        root.addSubview(histCard)

        let histTitle = makeLabel("ISSUED LICENSES HISTORY", size: 10.5, bold: true, color: textSecondary)
        histTitle.frame = NSRect(x: 20, y: 238, width: 190, height: 16)
        histCard.addSubview(histTitle)

        styleTextField(searchField, placeholder: "Search store or device...", frame: NSRect(x: 215, y: 233, width: 225, height: 26))
        searchField.delegate = self
        histCard.addSubview(searchField)

        let transferBtn = makeSecondaryButton("Mark Transferred", action: #selector(transferSelectedHistory))
        transferBtn.frame = NSRect(x: 454, y: 232, width: 146, height: 28)
        histCard.addSubview(transferBtn)

        let copyHistBtn = makeSecondaryButton("Copy Selected Key", action: #selector(copySelectedHistory))
        copyHistBtn.frame = NSRect(x: 610, y: 232, width: 150, height: 28)
        histCard.addSubview(copyHistBtn)

        let scroll = NSScrollView(frame: NSRect(x: 20, y: 16, width: 740, height: 206))
        scroll.hasVerticalScroller = true
        scroll.borderType = .lineBorder
        scroll.wantsLayer = true
        scroll.layer?.cornerRadius = 6
        scroll.layer?.borderWidth = 1
        scroll.layer?.borderColor = borderColor.cgColor
        scroll.backgroundColor = .white

        let cols: [(String, String, CGFloat)] = [
            ("customer", "Customer / Store", 180),
            ("device", "Device Code", 190),
            ("edition", "Edition", 132),
            ("status", "Status", 78),
            ("date", "Issued (UTC)", 148)
        ]
        for (id, heading, width) in cols {
            let col = NSTableColumn(identifier: NSUserInterfaceItemIdentifier(id))
            col.title = heading
            col.width = width
            tableView.addTableColumn(col)
        }
        tableView.appearance = NSAppearance(named: .aqua)
        tableView.backgroundColor = .white
        tableView.gridColor = NSColor(calibratedRed: 0.90, green: 0.91, blue: 0.93, alpha: 1.0)
        tableView.gridStyleMask = .solidHorizontalGridLineMask
        tableView.dataSource = self
        tableView.delegate = self
        tableView.usesAlternatingRowBackgroundColors = true
        tableView.rowHeight = 26
        scroll.documentView = tableView
        histCard.addSubview(scroll)
    }

    private func styleTextField(_ field: NSTextField, placeholder: String, frame: NSRect) {
        field.frame = frame
        field.placeholderString = placeholder
        field.appearance = NSAppearance(named: .aqua)
        field.backgroundColor = .white
        field.textColor = textPrimary
        field.isBezeled = true
        field.bezelStyle = .roundedBezel
        field.drawsBackground = true
    }

    private func makePrimaryButton(_ title: String, action: Selector) -> NSButton {
        let btn = NSButton(title: title, target: self, action: action)
        btn.isBordered = false
        btn.wantsLayer = true
        btn.layer?.backgroundColor = primaryColor.cgColor
        btn.layer?.cornerRadius = 6
        btn.attributedTitle = NSAttributedString(
            string: title,
            attributes: [
                .foregroundColor: NSColor.white,
                .font: NSFont.systemFont(ofSize: 12.5, weight: .semibold)
            ]
        )
        return btn
    }

    private func makeSecondaryButton(_ title: String, action: Selector) -> NSButton {
        let btn = NSButton(title: title, target: self, action: action)
        btn.isBordered = false
        btn.wantsLayer = true
        btn.layer?.backgroundColor = NSColor.white.cgColor
        btn.layer?.cornerRadius = 6
        btn.layer?.borderWidth = 1
        btn.layer?.borderColor = borderColor.cgColor
        btn.attributedTitle = NSAttributedString(
            string: title,
            attributes: [
                .foregroundColor: textPrimary,
                .font: NSFont.systemFont(ofSize: 12, weight: .medium)
            ]
        )
        return btn
    }

    private func makeHeaderButton(_ title: String, action: Selector) -> NSButton {
        let btn = NSButton(title: title, target: self, action: action)
        btn.isBordered = false
        btn.wantsLayer = true
        btn.layer?.backgroundColor = NSColor(white: 1.0, alpha: 0.14).cgColor
        btn.layer?.cornerRadius = 6
        btn.layer?.borderWidth = 1
        btn.layer?.borderColor = NSColor(white: 1.0, alpha: 0.35).cgColor
        btn.attributedTitle = NSAttributedString(
            string: title,
            attributes: [
                .foregroundColor: NSColor.white,
                .font: NSFont.systemFont(ofSize: 12, weight: .medium)
            ]
        )
        return btn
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
        if tableColumn?.identifier.rawValue == "status" {
            lbl.textColor = text == "Transferred"
                ? NSColor(calibratedRed: 0.710, green: 0.278, blue: 0.031, alpha: 1.0) // #B54708
                : NSColor(calibratedRed: 0.024, green: 0.463, blue: 0.278, alpha: 1.0) // #067647
            lbl.font = NSFont.systemFont(ofSize: 11, weight: .semibold)
        } else {
            lbl.textColor = textPrimary
        }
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
