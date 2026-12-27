import XCTest
@testable import CoffreKit

/// Accélérations : mêmes résultats qu'avant, et travaux en arrière-plan sans effet après le verrouillage.
final class OptimisationTests: XCTestCase {
    private var folder: URL!

    override func setUpWithError() throws {
        Kdf.targetOverride = .default
        Vault.seenStore = nil
        Vault.sharedLocations = nil
        folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() {
        Vault.sharedLocations = nil
        Strength.clearCache()
        try? FileManager.default.removeItem(at: folder)
    }

    // MARK: JSON

    /// Écriture d'avant, gardée comme référence : le JSON canonique sert aux signatures.
    private enum Reference {
        static func less(_ a: String, _ b: String) -> Bool {
            let ua = Array(a.utf16), ub = Array(b.utf16)
            for i in 0..<min(ua.count, ub.count) where ua[i] != ub[i] { return ua[i] < ub[i] }
            return ua.count < ub.count
        }

        static func quote(_ str: String, into s: inout String) {
            s += "\""
            for u in str.unicodeScalars {
                switch u {
                case "\"": s += "\\\""
                case "\\": s += "\\\\"
                case "\u{08}": s += "\\b"
                case "\u{0C}": s += "\\f"
                case "\n": s += "\\n"
                case "\r": s += "\\r"
                case "\t": s += "\\t"
                default:
                    if u.value < 0x20 { s += String(format: "\\u%04x", u.value) }
                    else { s.unicodeScalars.append(u) }
                }
            }
            s += "\""
        }

        static func write(_ j: JSON, _ s: inout String, sorted: Bool) {
            switch j {
            case .null: s += "null"
            case .bool(let b): s += b ? "true" : "false"
            case .number(let n): s += JSON.number(n)
            case .string(let str): quote(str, into: &s)
            case .array(let a):
                s += "["
                for (i, v) in a.enumerated() {
                    if i > 0 { s += "," }
                    write(v, &s, sorted: sorted)
                }
                s += "]"
            case .object(let o):
                s += "{"
                let keys = sorted ? o.keys.sorted { less($0, $1) } : Array(o.keys)
                for (i, k) in keys.enumerated() {
                    if i > 0 { s += "," }
                    quote(k, into: &s)
                    s += ":"
                    write(o[k]!, &s, sorted: sorted)
                }
                s += "}"
            }
        }

        static func text(_ j: JSON, sorted: Bool) -> String { var s = ""; write(j, &s, sorted: sorted); return s }
    }

    private func sameBytes(_ a: String, _ b: String, file: StaticString = #filePath, line: UInt = #line) {
        XCTAssertEqual(Array(a.utf8), Array(b.utf8), file: file, line: line)
    }

    func testJSONBytesUnchanged() throws {
        var controls = ""
        for v in 0..<0x80 { controls.unicodeScalars.append(Unicode.Scalar(UInt8(v))) }
        let samples = ["", "abc", "\"", "\\", "a\"b\\c", controls, "é\u{301}", "e\u{301}x", "😀 fin\n", "\r\n", "\u{7F}\u{80}\u{2028}\u{FFFF}",
                       String(repeating: "QUJD", count: 5_000), "\"début", "fin\\"]
        for s in samples {
            var expected = "", got = ""
            Reference.quote(s, into: &expected)
            JSON.quote(s, into: &got)
            sameBytes(got, expected)
            sameBytes(JSON.string(s).canonical(), expected)
        }
        var o: [String: JSON] = [:]
        for (i, s) in samples.enumerated() { o[s] = .array([.string(s), .number(Double(i) / 3), .bool(i % 2 == 0), .null]) }
        for k in ["a", "A", "ab", "é", "\u{FF61}", "😀", "z", "Z", "10", "9"] { o[k] = .object(["x": .number(1e20), "y": .number(-0.5)]) }
        let j = JSON.object(o)
        sameBytes(j.canonical(), Reference.text(j, sorted: true))
        sameBytes(j.serialized(), Reference.text(j, sorted: false))
        for name in ["share.json"] {
            let url = try XCTUnwrap(Bundle.module.url(forResource: name, withExtension: nil, subdirectory: "Fixtures"))
            let f = try JSON.parse(Data(contentsOf: url))
            sameBytes(f.canonical(), Reference.text(f, sorted: true))
        }
    }

    func testOrdinalOrderUnchanged() {
        let keys = ["", "a", "A", "aa", "ab", "b", "é", "e\u{301}", "z", "\u{FF61}", "\u{E000}", "😀", "😀a", "日本", "\u{0}"]
        for a in keys {
            for b in keys { XCTAssertEqual(JSON.ordinalLess(a, b), Reference.less(a, b), "\(a) < \(b)") }
        }
    }

    // MARK: Recherche

    func testPreparedSearchMatches() {
        var it = Item.new(category: .login, vaultId: "v", by: "")
        it.title = "Élève"
        it.setField("username", "Camille")
        it.notes = "Code du portail"
        let hay = SearchText.haystack(it)
        for q in ["", " ", "eleve", "ÉLÈVE camille", "portail", "absent", "camille absent"] {
            XCTAssertEqual(SearchText.matches(hay, words: SearchText.words(q)), SearchText.matches(it, q), q)
        }
        XCTAssertTrue(SearchText.matches(hay, words: SearchText.words("portail eleve")))
    }

    // MARK: Sentinelle

    private func login(_ title: String, _ password: String, url: String = "https://exemple.fr") -> Item {
        var it = Item.new(category: .login, vaultId: "v", by: "")
        it.title = title
        it.setField("password", password)
        it.setField("url", url)
        it.setField("username", "moi")
        return it
    }

    func testBackgroundAnalysisMatches() async {
        let items = [login("A", "azerty"), login("B", "azerty", url: "http://autre.fr"), login("C", "Xq7#mP2$vL9!rT4&")]
        let now = Date()
        let here = Sentinel.analyse(items, now: now)
        let there = await Sentinel.analyseInBackground(items, now: now).value
        XCTAssertFalse(here.weak.isEmpty)
        XCTAssertEqual(here.weak, there.weak)
        XCTAssertEqual(here.reused, there.reused)
        XCTAssertEqual(here.insecure, there.insecure)
        XCTAssertEqual(here.duplicates, there.duplicates)
        XCTAssertEqual(here.total, there.total)
    }

    func testAnalysisStartedBeforeLockDoesNotRefillCache() {
        let started = Strength.currentGeneration
        Strength.clearCache()
        let r = Sentinel.analyse([login("A", "azerty")], now: Date(), generation: started)
        XCTAssertEqual(r.weak.count, 1)
        XCTAssertEqual(Strength.cachedCount, 0)
        _ = Strength.evaluate("azerty")
        XCTAssertEqual(Strength.cachedCount, 1)
    }

    func testDatesUnchanged() {
        func reference(_ raw: String) -> Date? {
            let f = DateFormatter()
            f.locale = Locale(identifier: "en_US_POSIX")
            f.timeZone = .current
            f.isLenient = false
            for format in ["yyyy-MM-dd", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "yyyy/MM/dd"] {
                f.dateFormat = format
                if let d = f.date(from: raw) { return d }
            }
            return nil
        }
        for raw in ["2027-03-09", "2027-3-9", "09/03/2027", "9/3/2027", "09.03.2027", "2027/03/09", "31/02/2027", "demain", "12/27"] {
            XCTAssertEqual(Sentinel.parseDate(raw), reference(raw), raw)
        }
        XCTAssertNotNil(Sentinel.parseDate(" 2027-03-09 "))
    }

    // MARK: Coffres partagés

    private func sharedFile(_ id: String, _ name: String, in dir: URL) throws -> URL {
        let url = dir.appendingPathComponent(name + "." + ShareCrypto.fileExtension)
        try JSON.object(["format": .string(ShareCrypto.format), "vaultId": .string(id)]).serialized().write(to: url, atomically: true, encoding: .utf8)
        return url
    }

    func testOneSearchFindsEverySharedVault() throws {
        let inner = folder.appendingPathComponent("coffre")
        try FileManager.default.createDirectory(at: inner, withIntermediateDirectories: true)
        _ = try sharedFile("a", "autre", in: inner)
        let named = try sharedFile("a", "famille", in: folder)
        let b = try sharedFile("b", "travail", in: inner)
        for limit in [nil, SharedFileSearch.macLimit] {
            var search = SharedFileSearch(roots: [inner, folder], limit: limit)
            XCTAssertEqual(search.find("a", name: named.lastPathComponent)?.lastPathComponent, named.lastPathComponent)
            XCTAssertEqual(search.find("b", name: "")?.lastPathComponent, b.lastPathComponent)
            XCTAssertNil(search.find("c", name: ""))
        }
    }

    func testSharedSearchIsBounded() throws {
        for i in 0..<50 { try Data().write(to: folder.appendingPathComponent("f\(i).txt")) }
        _ = try sharedFile("a", "famille", in: folder)
        var none = SharedFileSearch(roots: [folder], limit: .init(entries: 0, seconds: 1, totalSeconds: 1))
        XCTAssertNil(none.find("a", name: ""))
        var enough = SharedFileSearch(roots: [folder], limit: .init(entries: 1_000, seconds: 5, totalSeconds: 5))
        XCTAssertNotNil(enough.find("a", name: ""))
    }

    func testMissedSearchIsRemembered() {
        let memory = SharedSearchMemory()
        let now = Date()
        XCTAssertFalse(memory.recentlyMissed("k", now: now))
        memory.record("k", found: false, now: now)
        XCTAssertTrue(memory.recentlyMissed("k", now: now.addingTimeInterval(60)))
        XCTAssertFalse(memory.recentlyMissed("k", now: now.addingTimeInterval(SharedSearchMemory.pause + 1)))
        memory.record("k", found: true, now: now)
        XCTAssertFalse(memory.recentlyMissed("k", now: now))
    }

    #if os(macOS)
    private final class Locations: SharedLocationStore {
        var all: [String: String] = [:]
        func get(_ vaultId: String) -> String? { all[vaultId] }
        func set(_ vaultId: String, _ path: String) { all[vaultId] = path }
    }

    func testMissingSharedVaultIsNotSearchedOnEveryOpen() async throws {
        let home = folder.appendingPathComponent("coffre")
        try FileManager.default.createDirectory(at: home, withIntermediateDirectories: true)
        let locations = Locations()
        Vault.sharedLocations = locations
        let v = try await Vault.create(url: home.appendingPathComponent("essai.vault"), password: "Un-mot-de-passe-solide-1")
        let id = try v.addVault(name: "Famille", color: "#1a6ef5")
        let file = home.appendingPathComponent("Famille." + ShareCrypto.fileExtension)
        try v.makeShared(id, file: file)
        let key = v.dataKeyForKeychain
        let away = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.moveItem(at: file, to: away)
        defer { try? FileManager.default.removeItem(at: away) }

        let first = try await Vault.openInBackground(url: v.url, dataKey: key)
        XCTAssertEqual(first.shared[id]?.status, "missing")

        let moved = home.appendingPathComponent("Ailleurs." + ShareCrypto.fileExtension)
        try FileManager.default.moveItem(at: away, to: moved)
        let second = try await Vault.openInBackground(url: v.url, dataKey: key)
        XCTAssertEqual(second.shared[id]?.status, "missing")
        second.reloadShared()
        XCTAssertEqual(second.shared[id]?.status, "ok")
        XCTAssertEqual(locations.get(id).map { URL(fileURLWithPath: $0).lastPathComponent }, moved.lastPathComponent)
    }
    #endif

    // MARK: Dérivations

    func testPreparedMasterKeyChangesPassword() async throws {
        let url = folder.appendingPathComponent("essai.vault")
        let v = try await Vault.create(url: url, password: "Un-mot-de-passe-solide-1")
        do { _ = try await MasterKey.prepare("court"); XCTFail("trop court") }
        catch { XCTAssertEqual((error as? VaultError)?.code, "PASSWORD_SHORT") }
        let key = try await MasterKey.prepare("Un-autre-mot-de-passe-2")
        XCTAssertEqual(key.kdf, Kdf.target)
        try v.changeMasterPassword(key)
        XCTAssertThrowsError(try v.changeMasterPassword(key))
        let again = try await Vault.open(url: url, password: "Un-autre-mot-de-passe-2")
        XCTAssertEqual(again.dataKeyForKeychain, v.dataKeyForKeychain)
    }

    func testEmergencyCopyInBackground() async throws {
        let owner = try await Vault.create(url: folder.appendingPathComponent("o.vault"), password: "motdepasse-owner", firstName: "Owner", lastName: "Test")
        let contact = try await Vault.create(url: folder.appendingPathComponent("c.vault"), password: "motdepasse-contact", firstName: "Contact", lastName: "Test")
        let package = try owner.createEmergencyAccess(contactShareCode: try contact.myShareCode(), note: "")
        let copy = folder.appendingPathComponent("copie.vault")
        let opened = try await Vault.openEmergencyInBackground(package: package, contact: contact, destination: copy, newPassword: "nouveau-mdp-copie")
        XCTAssertNil(opened.data["identity"])
        _ = try await Vault.open(url: copy, password: "nouveau-mdp-copie")
    }
}
