import Foundation

/// Imports depuis d'autres gestionnaires et export CSV (Importers.cs). Les éléments importés reçoivent le tag
/// « importé » et le nom du dossier d'origine.
public enum Importers {
    public enum Format: String, CaseIterable, Identifiable {
        case csv, bitwarden, onePux, cxf
        public var id: String { rawValue }
        public var label: String {
            switch self {
            case .csv: return "CSV (Chrome, Safari, Firefox, Edge, LastPass, Dashlane, NordPass, 1Password, Bitwarden…)"
            case .bitwarden: return "Bitwarden (JSON non chiffré)"
            case .onePux: return "1Password (.1pux)"
            case .cxf: return "CXF, format d'échange (Apple Mots de passe, asukey, Bitwarden, 1Password…)"
            }
        }
        public var fileExtension: String { self == .csv ? "csv" : self == .onePux ? "1pux" : "json" }
    }

    private static func new(_ category: String, _ title: String) -> JSON {
        let now = Double(Bytes.nowMs())
        let t = title.trimmingCharacters(in: .whitespacesAndNewlines)
        return .object([
            "id": .string(Bytes.newId()), "category": .string(category), "title": .string(t.isEmpty ? "Sans titre" : t),
            "created": .number(now), "updated": .number(now), "pwChanged": .number(now), "tags": .array([.string("importé")]),
            "fields": .object([:]), "custom": .array([]), "notes": .string(""), "history": .array([]), "fav": .bool(false),
        ])
    }

    private static func set(_ it: inout JSON, _ key: String, _ v: String?) {
        guard let v, !v.isEmpty else { return }
        var f = it["fields"]?.object ?? [:]
        f[key] = .string(v)
        it["fields"] = .object(f)
    }

    private static func tag(_ it: inout JSON, _ folder: String?) {
        guard let t = folder?.trimmingCharacters(in: .whitespacesAndNewlines), !t.isEmpty else { return }
        it["tags"] = .array((it["tags"]?.array ?? []) + [.string(t.replacingOccurrences(of: "/", with: "›"))])
    }

    private static func custom(_ it: inout JSON, label: String, value: String, type: String) {
        it["custom"] = .array((it["custom"]?.array ?? []) + [.object(["id": .string(Bytes.newId()), "label": .string(label), "value": .string(value), "type": .string(type)])])
    }

    static func isCxf(_ data: Data) -> Bool {
        guard let o = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { return false }
        return o["accounts"] is [Any] && o["items"] == nil
    }

    public static func read(_ format: Format, file: URL) throws -> ImportResult {
        switch format {
        case .csv:
            let raw = try Data(contentsOf: file)
            guard let text = String(data: raw, encoding: .utf8) ?? String(data: raw, encoding: .isoLatin1) else {
                throw VaultError("IMPORT", "Fichier CSV illisible")
            }
            return try csv(text)
        case .bitwarden, .cxf:
            // Un fichier .json peut être l'un ou l'autre : le CXF se reconnaît à sa liste « accounts ».
            let data = try Data(contentsOf: file)
            if format == .cxf || isCxf(data) { return try Cxf.read(data) }
            return try bitwarden(data)
        case .onePux:
            let dir = try Zip.extract(file)
            defer { try? FileManager.default.removeItem(at: dir) }
            guard let d = try? Data(contentsOf: dir.appendingPathComponent("export.data")) else {
                throw VaultError("IMPORT", "Fichier .1pux invalide (export.data absent)")
            }
            return try onePux(d)
        }
    }

    // MARK: CSV

    public static func parseCSV(_ input: String) -> [[String]] {
        let text = input.hasPrefix("\u{FEFF}") ? String(input.dropFirst()) : input
        let first = text.split(separator: "\n", maxSplits: 1, omittingEmptySubsequences: false).first ?? ""
        let sep: Character = first.filter { $0 == ";" }.count > first.filter { $0 == "," }.count ? ";" : ","
        var rows: [[String]] = [], row: [String] = [], f = "", q = false
        let chars = Array(text.unicodeScalars)
        var i = 0
        while i < chars.count {
            let c = Character(chars[i])
            if q {
                if c == "\"" { if i + 1 < chars.count && chars[i + 1] == "\"" { f.append("\""); i += 1 } else { q = false } } else { f.append(c) }
            } else if c == "\"" { q = true }
            else if c == sep { row.append(f); f = "" }
            else if c == "\n" || c == "\r" {
                if c == "\r" && i + 1 < chars.count && chars[i + 1] == "\n" { i += 1 }
                row.append(f); f = ""; rows.append(row); row = []
            } else { f.append(c) }
            i += 1
        }
        if !f.isEmpty || !row.isEmpty { row.append(f); rows.append(row) }
        return rows.filter { $0.contains { !$0.trimmingCharacters(in: .whitespaces).isEmpty } }
    }

    static func csv(_ text: String) throws -> ImportResult {
        let rows = parseCSV(text)
        guard rows.count >= 2 else { throw VaultError("IMPORT", "Fichier CSV vide") }
        let h = rows[0].map { $0.trimmingCharacters(in: .whitespaces).lowercased() }
        func col(_ names: String...) -> Int { for n in names { if let i = h.firstIndex(of: n) { return i } }; return -1 }
        let iT = col("name", "title", "nom", "account", "titre"), iU = col("url", "login_uri", "website", "site", "web site", "urls", "login url"),
            iL = col("username", "login_username", "login", "user name", "email", "identifiant", "username2"), iP = col("password", "login_password", "mot de passe"),
            iN = col("notes", "note", "extra", "comments", "comment"), iO = col("otpauth", "totp", "login_totp", "otp", "one-time password", "otpsecret", "otp secret"),
            iG = col("grouping", "folder", "group", "category", "dossier"), iF = col("fav", "favorite", "favourite")
        guard iP >= 0 else { throw VaultError("IMPORT", "Colonne « password » introuvable") }
        var r = ImportResult(source: "CSV")
        func g(_ row: [String], _ i: Int) -> String { i >= 0 && i < row.count ? row[i].trimmingCharacters(in: .whitespacesAndNewlines) : "" }
        for row in rows.dropFirst() {
            let url = g(row, iU), pw = iP < row.count ? row[iP] : ""
            if pw.isEmpty && g(row, iL).isEmpty { continue }
            var title = g(row, iT)
            if title.isEmpty { title = Sentinel.host(of: url) }
            var it = new("login", title)
            set(&it, "username", g(row, iL)); set(&it, "password", pw); set(&it, "url", url)
            let otp = g(row, iO)
            if !otp.isEmpty {
                if (try? Totp.parse(otp)) != nil { set(&it, "totp", otp) } else { r.warnings.append("\(it["title"]?.string ?? "") : clé 2FA ignorée") }
            }
            it["notes"] = .string(g(row, iN)); tag(&it, g(row, iG)); it["fav"] = .bool(["1", "true"].contains(g(row, iF)))
            r.items.append(it)
        }
        return r
    }

    // MARK: Bitwarden

    static func bitwarden(_ data: Data) throws -> ImportResult {
        guard let root = try? JSON.parse(data), root.object != nil else { throw VaultError("IMPORT", "Fichier Bitwarden illisible") }
        if root["encrypted"]?.bool == true { throw VaultError("IMPORT", "Exporte Bitwarden en JSON non chiffré, puis supprime le fichier après l'import") }
        var folders: [String: String] = [:]
        for f in root["folders"]?.array ?? [] { if let id = f["id"]?.string { folders[id] = f["name"]?.string ?? "" } }
        var r = ImportResult(source: "Bitwarden")
        for o in root["items"]?.array ?? [] {
            let type = o["type"]?.int ?? 1
            let cat = [2: "note", 3: "card", 4: "identity", 5: "sshkey"][type] ?? "login"
            var it = new(cat, o["name"]?.string ?? "")
            it["notes"] = .string(o["notes"]?.string ?? ""); it["fav"] = .bool(o["favorite"]?.bool == true)
            if let fid = o["folderId"]?.string, let fn = folders[fid] { tag(&it, fn) }
            if let l = o["login"], l.object != nil {
                set(&it, "username", l["username"]?.string); set(&it, "password", l["password"]?.string); set(&it, "totp", l["totp"]?.string)
                set(&it, "url", l["uris"]?.array?.first?["uri"]?.string)
                if !(l["fido2Credentials"]?.array ?? []).isEmpty { r.warnings.append("\(it["title"]?.string ?? "") : la passkey Bitwarden ne peut pas être exportée, recrée-la") }
            }
            if let c = o["card"], c.object != nil {
                set(&it, "holder", c["cardholderName"]?.string); set(&it, "number", c["number"]?.string); set(&it, "cvc", c["code"]?.string)
                if let m = c["expMonth"]?.string, let y = c["expYear"]?.string, !m.isEmpty, y.count >= 2 {
                    set(&it, "expiry", (m.count < 2 ? "0" + m : m) + "/" + String(y.suffix(2)))
                }
            }
            if let id = o["identity"], id.object != nil {
                set(&it, "firstName", id["firstName"]?.string); set(&it, "lastName", id["lastName"]?.string)
                set(&it, "email", id["email"]?.string); set(&it, "phone", id["phone"]?.string)
                set(&it, "address", ["address1", "address2", "postalCode", "city", "country"].compactMap { id[$0]?.string }.filter { !$0.isEmpty }.joined(separator: "\n"))
            }
            if let sk = o["sshKey"], sk.object != nil {
                set(&it, "privateKey", sk["privateKey"]?.string); set(&it, "publicKey", sk["publicKey"]?.string); set(&it, "fingerprint", sk["keyFingerprint"]?.string)
            }
            for f in o["fields"]?.array ?? [] {
                custom(&it, label: f["name"]?.string ?? "", value: f["value"]?.string ?? "", type: f["type"]?.int == 1 ? "secret" : "text")
            }
            r.items.append(it)
        }
        return r
    }

    // MARK: 1Password (.1pux)

    static func onePux(_ data: Data) throws -> ImportResult {
        guard let root = try? JSON.parse(data), root.object != nil else { throw VaultError("IMPORT", "Fichier .1pux illisible") }
        let cats = ["002": "card", "003": "note", "004": "identity", "005": "password", "109": "wifi", "101": "bank", "114": "sshkey", "112": "apikey", "006": "document"]
        var r = ImportResult(source: "1Password")
        for acc in root["accounts"]?.array ?? [] {
            for vault in acc["vaults"]?.array ?? [] {
                let vaultName = vault["attrs"]?["name"]?.string
                for o in vault["items"]?.array ?? [] {
                    if o["state"]?.string == "archived" { continue }
                    let ov = o["overview"] ?? .object([:]), d = o["details"] ?? .object([:])
                    let cat = cats[o["categoryUuid"]?.string ?? ""] ?? "login"
                    var it = new(cat, ov["title"]?.string ?? "")
                    tag(&it, vaultName)
                    for t in ov["tags"]?.array ?? [] { tag(&it, t.string) }
                    it["fav"] = .bool((o["favIndex"]?.int ?? 0) > 0)
                    set(&it, "url", ov["url"]?.string)
                    for lf in d["loginFields"]?.array ?? [] {
                        let des = lf["designation"]?.string, v = lf["value"]?.string
                        if des == "username" { set(&it, "username", v) } else if des == "password" { set(&it, "password", v) }
                    }
                    set(&it, "password", d["password"]?.string)
                    it["notes"] = .string(d["notesPlain"]?.string ?? "")
                    for sec in d["sections"]?.array ?? [] {
                        for f in sec["fields"]?.array ?? [] {
                            let title = f["title"]?.string ?? ""
                            guard let val = f["value"]?.object, let entry = val.first else { continue }
                            let kind = entry.key, node = entry.value
                            let text: String
                            switch node {
                            case .string(let s): text = s
                            case .object(let jo): text = jo["fileName"]?.string ?? node.serialized()
                            case .null: text = ""
                            default: text = node.serialized()
                            }
                            if kind == "totp" { if it["fields"]?["totp"] == nil { set(&it, "totp", text) }; continue }
                            if text.isEmpty { continue }
                            if kind == "monthYear" && cat == "card", let my = Int(text) {
                                set(&it, "expiry", String(format: "%02d/%02d", my % 100, my / 100 % 100)); continue
                            }
                            let key: String?
                            switch (cat, title.lowercased()) {
                            case ("card", "cardholder name"), ("card", "titulaire"): key = "holder"
                            case ("card", "number"), ("card", "numéro"): key = "number"
                            case ("card", "verification number"), ("card", "cvv"): key = "cvc"
                            case ("card", "pin"): key = "pin"
                            case ("wifi", "network name"), ("wifi", "nom du réseau"): key = "ssid"
                            case ("wifi", "wireless network password"), ("wifi", "mot de passe du réseau sans fil"): key = "password"
                            case ("sshkey", "private key"), ("sshkey", "clé privée"): key = "privateKey"
                            case ("sshkey", "public key"), ("sshkey", "clé publique"): key = "publicKey"
                            default: key = nil
                            }
                            if let key { set(&it, key, text) }
                            else { custom(&it, label: title, value: text, type: kind == "concealed" ? "secret" : kind == "url" ? "url" : kind == "email" ? "email" : "text") }
                        }
                    }
                    if d["passkey"] != nil { r.warnings.append("\(it["title"]?.string ?? "") : les passkeys 1Password ne sont pas exportables, recrée-la") }
                    r.items.append(it)
                }
            }
        }
        return r
    }
}

extension Vault {
    /// Ajoute les éléments importés au coffre choisi.
    public func importItems(_ r: ImportResult, into vaultId: String) throws -> Int {
        guard canEdit(vaultId) else { throw ShareError("READ_ONLY") }
        var count = 0
        for var it in r.items {
            it["vaultId"] = .string(vaultId)
            it["by"] = .string(profileName.isEmpty ? Vault.deviceName : profileName)
            if isShared(vaultId) { try upsert(Item(json: it)) }
            else { edit { d in d["items"] = .array((d["items"]?.array ?? []) + [it]) } }
            count += 1
        }
        audit("import", detail: "\(count) éléments (\(r.source))")
        try save()
        return count
    }

    /// Export CSV des identifiants et mots de passe (même format que la version Windows). Fichier en clair : à supprimer après usage.
    public func exportCSV() -> String {
        var s = "name,url,username,password,otpauth,notes,folder\r\n"
        for it in items where it.isActive && (it.category == .login || it.category == .password) {
            s += [it.title, it.field("url"), it.field("username"), it.field("password"), it.field("totp"), it.notes, it.tags.joined(separator: " ")]
                .map(Vault.csvQuote).joined(separator: ",") + "\r\n"
        }
        audit("export", detail: "CSV")
        try? save()
        return s
    }
}
