import CryptoKit
import Foundation

// Fonctions ajoutées pour l'iPhone 0.3.0 (équité avec Windows 0.3.0) : icône des coffres, profil, pièces jointes
// chiffrées, catalogue des services, échéances. Mêmes formats que la version Windows (VaultSession.Extras.cs,
// Extras.cs, Security.cs).

// MARK: - Coffres et profil

extension Vault {
    /// Icônes des coffres, mêmes clés que VaultLook.Icons (Windows 0.2.0).
    public static let vaultIcons = ["lock", "briefcase", "home", "people", "heart", "card", "code", "game", "plane", "school", "star", "shield"]
    /// Couleurs des coffres, mêmes valeurs que VaultLook.Colors.
    public static let vaultColors = ["#1a6ef5", "#7c4dff", "#e5484d", "#f5a623", "#1fa463", "#00a3bf", "#d6409f", "#596273"]

    /// Icône d'un coffre : propre à chaque utilisateur, même pour un coffre partagé (comme sous Windows).
    public func setVaultIcon(_ id: String, icon: String) throws {
        edit { d in
            var vaults = d["vaults"]?.array ?? []
            if let i = vaults.firstIndex(where: { $0["id"]?.string == id }) { vaults[i]["icon"] = icon.isEmpty ? nil : .string(icon) }
            d["vaults"] = .array(vaults)
        }
        try save()
    }

    public var profileFirstName: String { data["profile"]?["firstName"]?.string ?? "" }
    public var profileLastName: String { data["profile"]?["lastName"]?.string ?? "" }

    /// Prénom, nom et photo (adresse data: d'une image JPEG, comme sous Windows ; "" retire la photo, nil la garde).
    public func setProfile(firstName: String, lastName: String, photo: String?) throws {
        func clean(_ s: String) -> String { String(s.trimmingCharacters(in: .whitespacesAndNewlines).prefix(80)) }
        edit { d in
            var p = d["profile"]?.object ?? [:]
            p["firstName"] = .string(clean(firstName))
            p["lastName"] = .string(clean(lastName))
            if let photo { p["photo"] = photo.isEmpty ? nil : .string(photo) }
            p["updated"] = .number(Double(Bytes.nowMs()))
            d["profile"] = .object(p)
        }
        audit("profile")
        try save()
    }

    /// Recherche de nouveau les fichiers des coffres partagés (après un accès accordé à un dossier sur iPhone).
    public func reloadShared() { loadShared() }

    /// Alerte de la Sentinelle ignorée (ou de nouveau signalée) pour un élément : clé « ignore », comme sous Windows.
    public func setIgnored(_ itemId: String, kind: String, _ on: Bool) throws {
        guard var it = item(itemId) else { return }
        var list = (it.json["ignore"]?.array ?? []).compactMap { $0.string }.filter { $0 != kind }
        if on { list.append(kind) }
        it.json["ignore"] = list.isEmpty ? nil : .array(list.map { .string($0) })
        try upsert(it)
    }
}

// MARK: - Pièces jointes (VaultSession.Extras.cs)

public struct Attachment: Identifiable, Hashable {
    public let id: String
    public let name: String
    public let size: Int64
    public let mime: String
    public let created: Int64
}

extension Item {
    public var attachments: [Attachment] {
        (json["attachments"]?.array ?? []).compactMap { a in
            guard let id = a["id"]?.string, !id.isEmpty else { return nil }
            return Attachment(id: id, name: a["name"]?.string ?? "pièce jointe", size: a["size"]?.int64 ?? 0,
                              mime: a["mime"]?.string ?? "application/octet-stream", created: a["created"]?.int64 ?? 0)
        }
    }

    /// Champ « Se connecte avec » (Google, Apple…), Windows 0.2.0.
    public var signIn: String { field("signin") }
}

extension Vault {
    public static let maxAttachmentBytes = 50 * 1024 * 1024

    /// Dossier des pièces jointes d'un coffre : « fichier.vault.pj » ou « fichier.coffre-partage.pj ».
    public func attachmentFolder(_ vaultId: String) -> URL {
        let base = isShared(vaultId) ? (shared[vaultId]?.url ?? url) : url
        return base.appendingPathExtension("pj")
    }

    private static func safeId(_ id: String) -> Bool { !id.isEmpty && !id.contains("/") && !id.contains("..") && !id.contains("\\") }

    /// Contenu déchiffré d'une pièce jointe (fichier : nonce 12 octets, étiquette 16 octets, puis le texte chiffré ;
    /// AES-256-GCM, données associées = identifiant de la pièce jointe).
    public func readAttachment(itemId: String, attachmentId: String) throws -> Data {
        guard let it = item(itemId), let a = (it.json["attachments"]?.array ?? []).first(where: { $0["id"]?.string == attachmentId }),
              Vault.safeId(attachmentId), let key = Data(base64Encoded: a["key"]?.string ?? "") else { throw VaultError("NOT_FOUND") }
        let file = attachmentFolder(it.vaultId).appendingPathComponent(attachmentId + ".bin")
        let all: Data
        do { all = try FileIO.read(file) } catch {
            throw VaultError("MISSING", "Fichier de la pièce jointe introuvable. Sur iPhone, donne accès au dossier du coffre (Réglages › Synchronisation).")
        }
        guard all.count >= 28 else { throw VaultError("INVALID", "Pièce jointe altérée") }
        do {
            let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: all.prefix(12)), ciphertext: all.dropFirst(28), tag: all.dropFirst(12).prefix(16))
            let plain = try AES.GCM.open(box, using: SymmetricKey(data: key), authenticating: Data(attachmentId.utf8))
            audit("attach_open", id: it.id, title: it.title, detail: a["name"]?.string)
            return plain
        } catch {
            throw VaultError("INVALID", "Pièce jointe altérée")
        }
    }

    @discardableResult
    public func addAttachment(itemId: String, name: String, content: Data, mime: String) throws -> Attachment {
        guard content.count <= Vault.maxAttachmentBytes else { throw VaultError("TOO_BIG", "Pièce jointe limitée à 50 Mo") }
        guard var it = item(itemId) else { throw VaultError("NOT_FOUND") }
        guard canEdit(it.vaultId) else { throw ShareError("READ_ONLY") }
        let id = Bytes.newId()
        let key = Bytes.random(32)
        let nonce = try AES.GCM.Nonce(data: Data(Bytes.random(12)))
        let box = try AES.GCM.seal(content, using: SymmetricKey(data: Data(key)), nonce: nonce, authenticating: Data(id.utf8))
        var file = Data(nonce.withUnsafeBytes { Data($0) })
        file.append(box.tag)
        file.append(box.ciphertext)
        let dir = attachmentFolder(it.vaultId)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        try FileIO.write(file, dir.appendingPathComponent(id + ".bin"))
        let clean = String((name as NSString).lastPathComponent.prefix(200))
        let now = Bytes.nowMs()
        let ref: JSON = .object([
            "id": .string(id), "name": .string(clean.isEmpty ? "pièce jointe" : clean), "size": .number(Double(content.count)),
            "mime": .string(mime.isEmpty ? "application/octet-stream" : mime), "key": .string(Bytes.base64(key)), "created": .number(Double(now)),
        ])
        it.json["attachments"] = .array((it.json["attachments"]?.array ?? []) + [ref])
        audit("attach", id: it.id, title: it.title, detail: clean)
        try upsert(it)
        return Attachment(id: id, name: clean, size: Int64(content.count), mime: mime, created: now)
    }

    public func removeAttachment(itemId: String, attachmentId: String) throws {
        guard var it = item(itemId) else { throw VaultError("NOT_FOUND") }
        it.json["attachments"] = .array((it.json["attachments"]?.array ?? []).filter { $0["id"]?.string != attachmentId })
        try upsert(it)
        if Vault.safeId(attachmentId) {
            try? FileManager.default.removeItem(at: attachmentFolder(it.vaultId).appendingPathComponent(attachmentId + ".bin"))
        }
    }
}

// MARK: - Catalogue des services (Extras.cs)

public struct CatalogEntry: Hashable, Identifiable {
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

    public static func forURL(_ url: String) -> CatalogEntry? {
        let h = Sentinel.host(of: url)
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
        var cal = Calendar(identifier: .gregorian)
        cal.timeZone = .current
        if it.category == .card {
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

    public static func parseDate(_ raw: String) -> Date? {
        let t = raw.trimmingCharacters(in: .whitespaces)
        guard !t.isEmpty else { return nil }
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = .current
        f.isLenient = false
        for format in ["yyyy-MM-dd", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "yyyy/MM/dd"] {
            f.dateFormat = format
            if let d = f.date(from: t) { return d }
        }
        return nil
    }
}

// MARK: - Sauvegardes : lecture du coffre d'une archive (restauration sur iPhone, écriture coordonnée par l'app)

extension Backups {
    /// Fichier « Coffre.vault » d'une sauvegarde, vérifié.
    public static func vaultData(_ zip: URL) throws -> Data {
        let dir = try Zip.extract(zip)
        defer { try? FileManager.default.removeItem(at: dir) }
        let data = try Data(contentsOf: dir.appendingPathComponent("Coffre.vault"))
        _ = try VaultFile.parse(data)
        return data
    }
}

extension Vault.VaultRef {
    /// Aperçu d'un coffre (couleur et icône choisies avant l'enregistrement).
    public init(preview id: String, name: String, color: String, shared: Bool, icon: String) {
        self.id = id; self.name = name; self.color = color; self.shared = shared; self.icon = icon; self.status = nil
    }
}
