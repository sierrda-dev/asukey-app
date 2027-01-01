import CryptoKit
import Foundation

// Fonctions ajoutées pour l'iPhone 0.3.0 (équité avec Windows 0.3.0) : icône des coffres, profil, pièces jointes
// chiffrées, catalogue des services, échéances. Mêmes formats que la version Windows (VaultSession.Extras.cs,
// Extras.cs, Security.cs).

// MARK: - Coffres et profil

extension Vault {
    /// Couleurs des coffres, mêmes valeurs que VaultLook.Colors.
    public static let vaultColors = ["#1a6ef5", "#7c4dff", "#e5484d", "#f5a623", "#1fa463", "#00a3bf", "#d6409f", "#596273"]

    /// La même palette avec un nom pour chaque couleur : le Mac et l'iPhone proposent celle-ci.
    public static let vaultPalette: [(hex: String, name: String)] = zip(vaultColors, [L("Bleu"), L("Violet"), L("Rouge"), L("Orange"), L("Vert"), L("Turquoise"), L("Rose"), L("Graphite")]).map { ($0, $1) }

    /// Icône d'un coffre : propre à chaque utilisateur, même pour un coffre partagé (comme sous Windows).
    public func setVaultIcon(_ id: String, icon: String) throws {
        edit { d in
            var vaults = d["vaults"]?.array ?? []
            if let i = vaults.firstIndex(where: { $0["id"]?.string == id }) { vaults[i]["icon"] = icon.isEmpty ? nil : .string(icon) }
            d["vaults"] = .array(vaults)
        }
        try save()
    }

    /// Prénom, nom et photo (adresse data: d'une image JPEG, comme sous Windows ; "" retire la photo, nil la garde).
    /// Même écriture que `updateProfile` (Mac), noms limités à 80 caractères.
    public func setProfile(firstName: String, lastName: String, photo: String?) throws {
        func clean(_ s: String) -> String { String(s.trimmingCharacters(in: .whitespacesAndNewlines).prefix(80)) }
        try updateProfile(firstName: clean(firstName), lastName: clean(lastName), photo: photo)
    }

    /// Recherche de nouveau les fichiers des coffres partagés (après un accès accordé à un dossier sur iPhone).
    public func reloadShared() { loadShared(searchAgain: true) }

    /// Alerte de la Sentinelle ignorée (ou de nouveau signalée) pour un élément : clé « ignore », comme sous Windows.
    public func setIgnored(_ itemId: String, kind: String, _ on: Bool) throws {
        guard var it = item(itemId) else { return }
        var list = (it.json["ignore"]?.array ?? []).compactMap { $0.string }.filter { $0 != kind }
        if on { list.append(kind) }
        it.json["ignore"] = list.isEmpty ? nil : .array(list.map { .string($0) })
        try upsert(it)
    }
}

// MARK: - Pièces jointes : voir Vault+Attachments.swift (commun au Mac et à l'iPhone)

extension Item {
    /// Champ « Se connecte avec » (Google, Apple…), Windows 0.2.0.
    public var signIn: String { field("signin") }
}

// MARK: - Catalogue des services (Extras.cs)

public struct CatalogEntry: Hashable, Identifiable, Sendable {
    public let name: String
    public let url: String
    public let twoFactor: Bool
    public let passkey: Bool
    public let category: String
    public var id: String { name + "|" + url }
}

/// Services connus : en tapant le nom d'un service, l'élément est créé avec la bonne adresse ; sert aussi à la
/// Sentinelle (2FA et passkeys disponibles). Liste locale.
public enum ServiceCatalog {
    /// Minuscules, sans accents ni espaces ni ponctuation : « credit agri » trouve « Crédit Agricole ».
    public static func normalize(_ s: String) -> String {
        s.folding(options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive], locale: Locale(identifier: "fr_FR"))
            .lowercased().filter { $0.isLetter || $0.isNumber }
    }

    public static func search(_ query: String, max: Int = 8) -> [CatalogEntry] {
        let q = normalize(query)
        guard !q.isEmpty else { return [] }
        var seen = Set<String>()
        let hits = entries.compactMap { e -> (CatalogEntry, Int)? in
            let n = normalize(e.name), h = normalize(Sentinel.host(of: e.url))
            guard n.contains(q) || h.contains(q), seen.insert(e.name).inserted else { return nil }
            return (e, n.hasPrefix(q) ? 0 : h.hasPrefix(q) ? 1 : 2)
        }
        return hits.sorted { $0.1 != $1.1 ? $0.1 < $1.1 : $0.0.name.localizedCaseInsensitiveCompare($1.0.name) == .orderedAscending }
            .prefix(max).map(\.0)
    }

    /// Domaine enregistrable approché (« compte.exemple.co.uk » → « exemple.co.uk »).
    public static func registrable(_ host: String) -> String {
        let parts = host.split(separator: ".").map(String.init)
        guard parts.count > 2 else { return host }
        let twoLevel: Set<String> = ["co.uk", "org.uk", "ac.uk", "gov.uk", "com.au", "net.au", "co.jp", "co.nz", "com.br", "co.za", "gouv.fr", "asso.fr", "com.fr", "co.in", "com.mx", "com.tr", "com.cn"]
        let last2 = parts.suffix(2).joined(separator: ".")
        return twoLevel.contains(last2) ? parts.suffix(3).joined(separator: ".") : last2
    }

    private static let index: (exact: [String: Int], site: [String: Int]) = {
        var exact: [String: Int] = [:], site: [String: Int] = [:]
        for (i, e) in entries.enumerated() {
            let h = Sentinel.host(of: e.url)
            guard !h.isEmpty else { continue }
            if exact[h] == nil { exact[h] = i }
            let r = registrable(h)
            if site[r] == nil { site[r] = i }
        }
        return (exact, site)
    }()

    public static func forURL(_ url: String) -> CatalogEntry? { forHost(Sentinel.host(of: url)) }

    static func forHost(_ h: String) -> CatalogEntry? {
        guard !h.isEmpty else { return nil }
        var best = Int.max
        if let i = index.exact[h] { best = i }
        var s = Substring(h)
        while true {
            if let j = index.site[String(s)], j < best { best = j }
            guard let dot = s.firstIndex(of: ".") else { break }
            s = s[s.index(after: dot)...]
        }
        return best == Int.max ? nil : entries[best]
    }

    /// Titre d'après l'adresse : nom du service connu, sinon le nom du site avec une majuscule.
    public static func title(for url: String) -> String {
        if let k = forURL(url) { return k.name }
        let h = Sentinel.host(of: url)
        guard !h.isEmpty else { return "" }
        let label = registrable(h).split(separator: ".").first.map(String.init) ?? h
        return label.prefix(1).uppercased() + label.dropFirst()
    }

    /// Saisie qui ressemble à une adresse (« exemple.fr ») : élément proposé avec son adresse et son titre.
    public static func fromAddress(_ text: String) -> CatalogEntry? {
        let t = text.trimmingCharacters(in: .whitespaces)
        guard t.count >= 4, !t.contains(" "), t.contains(".") else { return nil }
        let full = t.contains("://") ? t : "https://" + t
        guard let c = URLComponents(string: full), let scheme = c.scheme, ["http", "https"].contains(scheme.lowercased()),
              let host = c.host?.lowercased(), host.split(separator: ".").count >= 2,
              let tld = host.split(separator: ".").last, tld.count >= 2, tld.allSatisfy({ $0.isLetter }) else { return nil }
        if let k = forURL(full) { return k }
        return CatalogEntry(name: title(for: full), url: "\(scheme)://\(host)", twoFactor: false, passkey: false, category: "login")
    }

    static func knownTwoFactor(_ host: String) -> Bool {
        var s = Substring(host)
        while true {
            if twoFactorSites.contains(String(s)) { return true }
            guard let dot = s.firstIndex(of: ".") else { return false }
            s = s[s.index(after: dot)...]
        }
    }
}

// MARK: - Échéances (Watchtower.ExpiryOf)

extension Sentinel {
    /// Date d'expiration : carte (MM/AA), pièce d'identité, document, clé d'API (AAAA-MM-JJ ou JJ/MM/AAAA), ou champ
    /// personnalisé de type date / dont le libellé commence par « Expir ».
    public static func expiry(of it: Item) -> Date? {
        if it.category == .card {
            var cal = Calendar(identifier: .gregorian)
            cal.timeZone = .current
            let parts = it.field("expiry").split(separator: "/").map { $0.trimmingCharacters(in: .whitespaces) }
            guard parts.count == 2, let mo = Int(parts[0]), var y = Int(parts[1]), (1...12).contains(mo), parts[1].count == 2 || parts[1].count == 4 else { return nil }
            if y < 100 { y += 2000 }
            guard let first = cal.date(from: DateComponents(year: y, month: mo, day: 1)),
                  let next = cal.date(byAdding: .month, value: 1, to: first) else { return nil }
            return cal.date(byAdding: .day, value: -1, to: next)
        }
        var raw = it.category == .identity ? it.field("idExpires") : it.field("expires")
        if raw.isEmpty {
            raw = it.custom.first { $0.type == "date" || $0.label.lowercased().hasPrefix("expir") }?.value ?? ""
        }
        return parseDate(raw)
    }

    /// « Expire le 3 mars 2027 » ou « Expiré le … », comme sous Windows.
    public static func expiryText(of it: Item, now: Date = Date()) -> String? {
        guard let d = expiry(of: it) else { return nil }
        let f = DateFormatter()
        f.locale = Lang.locale
        f.dateFormat = L("d MMMM yyyy")
        let past = d < Calendar.current.startOfDay(for: now)
        return (past ? L("Expiré le ") : L("Expire le ")) + f.string(from: d)
    }

    public static func parseDate(_ raw: String) -> Date? {
        let t = raw.trimmingCharacters(in: .whitespaces)
        guard !t.isEmpty else { return nil }
        for f in DateFormats.shared.current() {
            if let d = f.date(from: t) { return d }
        }
        return nil
    }
}

/// Formateurs de date des échéances, créés une fois par fuseau horaire. DateFormatter peut servir depuis plusieurs fils
/// tant qu'on ne le modifie plus.
private final class DateFormats: @unchecked Sendable {
    static let shared = DateFormats()
    private let lock = NSLock()
    private var zone: TimeZone?
    private var formats: [DateFormatter] = []

    func current() -> [DateFormatter] {
        let now = TimeZone.current
        lock.lock(); defer { lock.unlock() }
        if zone != now {
            formats = ["yyyy-MM-dd", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "yyyy/MM/dd"].map { format in
                let f = DateFormatter()
                f.locale = Locale(identifier: "en_US_POSIX")
                f.timeZone = now
                f.isLenient = false
                f.dateFormat = format
                return f
            }
            zone = now
        }
        return formats
    }
}

// MARK: - Sauvegardes : lecture du coffre d'une archive (restauration sur iPhone, écriture coordonnée par l'app)

extension Backups {
    /// Contenu d'une sauvegarde lu en mémoire, avant toute rotation des archives.
    public struct Contents: Sendable {
        public let vault: Data
        public let attachments: [String: Data]
    }

    /// Sauvegarde d'un contenu chiffré tenu en mémoire (modifications qui n'ont pas pu être écrites).
    @discardableResult
    public static func run(snapshot: Data, folder: URL, keep: Int = 30, attachments: URL? = nil) throws -> BackupInfo {
        let dir = try Zip.tempFolder()
        defer { try? FileManager.default.removeItem(at: dir) }
        let file = dir.appendingPathComponent("Coffre.vault")
        try snapshot.write(to: file)
        return try run(vault: file, folder: folder, keep: keep, attachments: attachments)
    }

    public static func contents(_ zip: URL) throws -> Contents {
        let fm = FileManager.default
        let dir = try Zip.extract(zip)
        defer { try? fm.removeItem(at: dir) }
        guard let data = try? Data(contentsOf: dir.appendingPathComponent("Coffre.vault")) else {
            throw VaultError("FORMAT", L("Sauvegarde sans fichier de coffre"))
        }
        _ = try VaultFile.parse(data)
        let src = dir.appendingPathComponent("asukey.vault.pj")
        var files: [String: Data] = [:]
        for b in (try? fm.contentsOfDirectory(atPath: src.path)) ?? [] where b.hasSuffix(".bin") && Vault.isAttachmentId(String(b.dropLast(4))) {
            files[b] = try Data(contentsOf: src.appendingPathComponent(b))
        }
        return Contents(vault: data, attachments: files)
    }
}

/// Copie locale d'un coffre : seul un fichier de coffre valide y entre, et une mise à jour plus ancienne ne remplace
/// jamais une plus récente.
public final class VaultCache: @unchecked Sendable {
    private let lock = NSLock()
    private var issued = 0
    private var applied = 0

    public init() {}

    /// À prendre avant de lire le fichier d'origine.
    public func ticket() -> Int {
        lock.lock(); defer { lock.unlock() }
        issued += 1
        return issued
    }

    /// Écrit `data` si c'est un coffre et si rien de plus récent n'a été écrit depuis `ticket`.
    @discardableResult
    public func store(_ data: Data, ticket: Int? = nil, write: (Data) -> Void) -> Bool {
        guard (try? VaultFile.parse(data)) != nil else { return false }
        lock.lock(); defer { lock.unlock() }
        let t: Int
        if let ticket { t = ticket } else { issued += 1; t = issued }
        guard t > applied else { return false }
        applied = t
        write(data)
        return true
    }

    public func remove(_ erase: () -> Void) {
        lock.lock(); defer { lock.unlock() }
        issued += 1
        applied = issued
        erase()
    }
}

extension Vault.VaultRef {
    /// Aperçu d'un coffre (couleur et icône choisies avant l'enregistrement).
    public init(preview id: String, name: String, color: String, shared: Bool, icon: String) {
        self.id = id; self.name = name; self.color = color; self.shared = shared; self.icon = icon; self.status = nil
    }
}
