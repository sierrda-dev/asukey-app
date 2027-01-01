import CryptoKit
import Foundation

/// Format d'échange de la FIDO Alliance, Credential Exchange Format 1.0 (Windows 0.4.0, Import/Cxf.cs) : le format
/// commun des gestionnaires pour se passer mots de passe, clés d'accès, codes 2FA, cartes, Wi-Fi et notes. asukey le
/// lit et l'écrit dans un fichier JSON (non chiffré), identique d'un appareil à l'autre. Les champs propres à asukey
/// sans équivalent sont rangés dans une liste de champs nommée « asukey ».
public enum Cxf {
    public static let fileExtension = "json"
    static let asukeyFields = "asukey"

    // MARK: Export

    private static func f(_ type: String, _ value: String, _ label: String? = nil) -> [String: Any] {
        var o: [String: Any] = ["fieldType": type, "value": value]
        if let label { o["label"] = label }
        return o
    }

    private static func seconds(_ ms: Int64) -> Int64 { max(0, ms / 1000) }

    /// Fichier CXF : un compte, une collection par coffre, leurs éléments actifs.
    public static func export(_ items: [Item], accountName: String, vaults: [(id: String, name: String)]) -> String {
        let list = items.filter { $0.isActive }
        var collections: [[String: Any]] = []
        for v in vaults {
            let links = list.filter { $0.vaultId == v.id }.map { ["item": $0.id] }
            if !links.isEmpty { collections.append(["id": Bytes.base64Url(Bytes.random(16)), "title": v.name, "items": links]) }
        }
        let account: [String: Any] = [
            "id": Bytes.base64Url(Bytes.random(16)), "username": accountName, "email": "",
            "collections": collections, "items": list.map(item),
        ]
        let header: [String: Any] = [
            "version": ["major": 1, "minor": 0],
            "exporterRpId": "asukey.com", "exporterDisplayName": "asukey",
            "timestamp": seconds(Bytes.nowMs()),
            "accounts": [account],
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: header, options: [.prettyPrinted, .withoutEscapingSlashes]) else { return "{}" }
        return String(decoding: data, as: UTF8.self)
    }

    static func wifiType(_ s: String) -> String {
        switch s.trimmingCharacters(in: .whitespaces).uppercased().replacingOccurrences(of: " ", with: "") {
        case "WPA3", "WPA3-PERSONAL": return "wpa3-personal"
        case "WPA2", "WPA2-PERSONAL": return "wpa2-personal"
        case "WPA", "WPA-PERSONAL": return "wpa-personal"
        case "WEP": return "wep"
        case "", "AUCUNE", "NONE", "OUVERT", "OPEN": return "unsecured"
        default: return s.trimmingCharacters(in: .whitespaces)
        }
    }

    static func isDate(_ s: String) -> Bool {
        let t = s.trimmingCharacters(in: .whitespaces)
        guard t.count == 10 else { return false }
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX"); f.timeZone = TimeZone(identifier: "UTC"); f.dateFormat = "yyyy-MM-dd"
        return f.date(from: t) != nil
    }

    static func isSecretKey(_ key: String) -> Bool {
        ["password", "number", "cvc", "pin", "iban", "credential", "secret", "privateKey", "idNumber"].contains(key)
    }

    static func base32(_ data: [UInt8]) -> String {
        let a = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567")
        var out = "", bits = 0, val = 0
        for b in data {
            val = (val << 8) | Int(b); bits += 8
            while bits >= 5 { out.append(a[(val >> (bits - 5)) & 31]); bits -= 5 }
            val &= 0xFFFF
        }
        if bits > 0 { out.append(a[(val << (5 - bits)) & 31]) }
        return out
    }

    private static func item(_ it: Item) -> [String: Any] {
        var creds: [[String: Any]] = []
        var extra: [[String: Any]] = []   // champs asukey sans équivalent
        func addExtra(_ key: String, secret: Bool = false) {
            let v = it.field(key)
            if !v.isEmpty { extra.append(f(secret ? "concealed-string" : "string", v, key)) }
        }

        switch it.category {
        case .login, .password:
            var basic: [String: Any] = ["type": "basic-auth"]
            let user = it.field("username").isEmpty ? it.field("email") : it.field("username")
            if !user.isEmpty { basic["username"] = f("string", user) }
            if !it.field("password").isEmpty { basic["password"] = f("concealed-string", it.field("password")) }
            if basic.count > 1 { creds.append(basic) }
            if !it.field("username").isEmpty { addExtra("email") }
            addExtra("signin")
        case .card:
            var c: [String: Any] = ["type": "credit-card"]
            if !it.field("number").isEmpty { c["number"] = f("concealed-string", it.field("number")) }
            if !it.field("holder").isEmpty { c["fullName"] = f("string", it.field("holder")) }
            if !it.field("cvc").isEmpty { c["verificationNumber"] = f("concealed-string", it.field("cvc")) }
            if !it.field("pin").isEmpty { c["pin"] = f("concealed-string", it.field("pin")) }
            if let ym = yearMonth(it.field("expiry")) { c["expiryDate"] = f("year-month", ym) } else { addExtra("expiry") }
            creds.append(c)
        case .wifi:
            var w: [String: Any] = ["type": "wifi"]
            if !it.field("ssid").isEmpty { w["ssid"] = f("string", it.field("ssid")) }
            if !it.field("password").isEmpty { w["passphrase"] = f("concealed-string", it.field("password")) }
            if !it.field("security").isEmpty { w["networkSecurityType"] = f("wifi-network-security-type", wifiType(it.field("security"))) }
            creds.append(w)
        case .identity:
            if !it.field("address").isEmpty || !it.field("phone").isEmpty {
                var a: [String: Any] = ["type": "address"]
                if !it.field("address").isEmpty { a["streetAddress"] = f("string", it.field("address")) }
                if !it.field("phone").isEmpty { a["tel"] = f("string", it.field("phone")) }
                creds.append(a)
            }
            var doc: [String: Any] = ["type": "identity-document"]
            let full = [it.field("firstName"), it.field("lastName")].filter { !$0.isEmpty }.joined(separator: " ")
            if !full.isEmpty { doc["fullName"] = f("string", full) }
            if isDate(it.field("birthDate")) { doc["birthDate"] = f("date", it.field("birthDate")) } else { addExtra("birthDate") }
            if !it.field("idNumber").isEmpty { doc["documentNumber"] = f("string", it.field("idNumber")) }
            if isDate(it.field("idExpires")) { doc["expiryDate"] = f("date", it.field("idExpires")) } else { addExtra("idExpires") }
            if doc.count > 1 { creds.append(doc) }
            addExtra("firstName"); addExtra("lastName"); addExtra("email")
        case .apikey:
            var k: [String: Any] = ["type": "api-key"]
            if !it.field("credential").isEmpty { k["key"] = f("concealed-string", it.field("credential")) }
            if !it.field("url").isEmpty { k["url"] = f("string", it.field("url")) }
            if isDate(it.field("expires")) { k["expiryDate"] = f("date", it.field("expires")) } else { addExtra("expires") }
            creds.append(k)
            addExtra("service"); addExtra("secret", secret: true)
        default:
            let fields = it.json["fields"]?.object ?? [:]
            for key in fields.keys.sorted() where key != "url" {
                if let v = fields[key]?.string, !v.isEmpty { extra.append(f(isSecretKey(key) ? "concealed-string" : "string", v, key)) }
            }
        }

        let otp = it.field("totp")
        if !otp.isEmpty {
            if let c = try? Totp.parse(otp) {
                var t: [String: Any] = ["type": "totp", "secret": base32(c.secret), "period": c.period, "digits": c.digits,
                                        "algorithm": c.algorithm.lowercased()]
                if !c.issuer.isEmpty { t["issuer"] = c.issuer }
                if !c.account.isEmpty { t["username"] = c.account }
                creds.append(t)
            } else {
                extra.append(f("concealed-string", otp, "totp"))
            }
        }
        for p in it.json["passkeys"]?.array ?? [] {
            guard let key = Bytes.unBase64(p["privateKey"]?.string), !key.isEmpty else { continue }
            let user = p["userName"]?.string ?? ""
            let display = p["userDisplayName"]?.string ?? ""
            creds.append([
                "type": "passkey", "credentialId": p["id"]?.string ?? "", "rpId": p["rpId"]?.string ?? "", "username": user,
                "userDisplayName": display.isEmpty ? user : display, "userHandle": p["userId"]?.string ?? "",
                "key": Bytes.base64Url(key),
            ])
        }
        if !it.notes.isEmpty { creds.append(["type": "note", "content": f("string", it.notes)]) }
        if !extra.isEmpty { creds.append(["type": "custom-fields", "label": asukeyFields, "fields": extra]) }
        // Les adresses supplémentaires partent dans « scope.urls », pas une deuxième fois ici.
        let custom = it.custom.filter { !$0.value.isEmpty && $0.type != "url" }
        if !custom.isEmpty {
            creds.append(["type": "custom-fields", "fields": custom.map { cf -> [String: Any] in
                let type: String
                switch cf.type {
                case "secret", "totp": type = "concealed-string"
                case "email": type = "email"
                case "date" where isDate(cf.value): type = "date"
                default: type = "string"
                }
                return f(type, cf.value, cf.label)
            }])
        }

        var o: [String: Any] = [
            "id": it.id, "creationAt": seconds(it.created), "modifiedAt": seconds(it.updated),
            "title": it.title, "favorite": it.fav, "credentials": creds,
        ]
        var urls: [String] = []
        if !it.field("url").isEmpty && it.category != .apikey { urls.append(it.field("url")) }
        urls += it.custom.filter { $0.type == "url" && !$0.value.isEmpty }.map(\.value)
        if !urls.isEmpty { o["scope"] = ["urls": urls, "androidApps": [Any]()] }
        let tags = it.tags.filter { !$0.isEmpty && $0 != "importé" }
        if !tags.isEmpty { o["tags"] = tags }
        return o
    }

    /// « 03/27 » ou « 3/2027 » → « 2027-03 ».
    static func yearMonth(_ s: String) -> String? {
        let parts = s.split(separator: "/").map { $0.trimmingCharacters(in: .whitespaces) }
        guard parts.count == 2, let m = Int(parts[0]), (1...12).contains(m), parts[0].count <= 2,
              parts[1].allSatisfy(\.isNumber), parts[1].count == 2 || parts[1].count == 4 else { return nil }
        let y = parts[1].count == 2 ? "20" + parts[1] : parts[1]
        return "\(y)-\(m < 10 ? "0" : "")\(m)"
    }

    // MARK: Import

    private static func str(_ n: Any?) -> String { n as? String ?? "" }
    /// Valeur d'un champ modifiable (« { fieldType, value } »), ou d'une chaîne simple.
    private static func val(_ n: Any?) -> String { (n as? [String: Any]).map { str($0["value"]) } ?? str(n) }
    private static func num(_ n: Any?) -> Double? {
        guard let x = n as? NSNumber, CFGetTypeID(x) != CFBooleanGetTypeID() else { return nil }
        return x.doubleValue
    }
    private static func long(_ n: Any?) -> Int64 { num(n).flatMap { $0 > 0 && $0 < 1e11 ? Int64($0) : nil } ?? 0 }
    private static func int(_ n: Any?, _ fallback: Int) -> Int { num(n).flatMap { $0 > 0 && $0 < 100_000 ? Int($0) : nil } ?? fallback }

    public static func read(_ data: Data) throws -> ImportResult {
        guard let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { throw VaultError("IMPORT", L("Fichier CXF illisible")) }
        guard let accounts = root["accounts"] as? [Any] else { throw VaultError("IMPORT", L("Ce fichier n'est pas au format CXF")) }
        if let ver = root["version"] as? [String: Any], int(ver["major"], 1) > 1 {
            throw VaultError("IMPORT", L("Fichier CXF d'une version plus récente : mets asukey à jour."))
        }
        var r = ImportResult()
        let from = str(root["exporterDisplayName"])
        r.source = from.isEmpty ? "CXF" : "CXF (\(from))"
        for case let acc as [String: Any] in accounts {
            var folders: [String: String] = [:]
            func collections(_ list: Any?, _ path: String) {
                for case let c as [String: Any] in (list as? [Any]) ?? [] {
                    let name = str(c["title"])
                    let full = path.isEmpty ? name : path + " › " + name
                    for case let link as [String: Any] in (c["items"] as? [Any]) ?? [] {
                        let id = str(link["item"])
                        if !id.isEmpty && folders[id] == nil { folders[id] = full }
                    }
                    collections(c["subCollections"], full)
                }
            }
            collections(acc["collections"], "")
            for case let o as [String: Any] in (acc["items"] as? [Any]) ?? [] {
                guard var it = readItem(o, &r) else { continue }
                if let folder = folders[str(o["id"])], !folder.isEmpty {
                    var tags = it["tags"]?.array ?? []
                    if !tags.contains(.string(folder)) { tags.append(.string(folder)); it["tags"] = .array(tags) }
                }
                r.items.append(it)
            }
        }
        return r
    }

    private static func readItem(_ o: [String: Any], _ r: inout ImportResult) -> JSON? {
        let creds = ((o["credentials"] as? [Any]) ?? []).compactMap { $0 as? [String: Any] }
        let types = creds.map { str($0["type"]) }
        let category: Category =
            types.contains("basic-auth") || types.contains("passkey") ? .login :
            types.contains("credit-card") ? .card :
            types.contains("wifi") ? .wifi :
            types.contains("api-key") ? .apikey :
            types.contains("ssh-key") ? .sshkey :
            types.contains("address") || types.contains("identity-document") ? .identity :
            types.contains("totp") ? .login : .note
        let now = Bytes.nowMs()
        let rawTitle = str(o["title"]).trimmingCharacters(in: .whitespacesAndNewlines)
        var title = rawTitle.isEmpty ? L("Sans titre") : rawTitle
        let created = long(o["creationAt"])
        var fields: [String: JSON] = [:]
        var custom: [JSON] = []
        var notes = ""
        var passkeys: [JSON] = []
        var tags: [JSON] = [.string("importé")]
        for case let t as String in (o["tags"] as? [Any]) ?? [] where !t.isEmpty && !tags.contains(.string(t)) { tags.append(.string(t)) }
        func set(_ key: String, _ v: String) { if !v.isEmpty && fields[key] == nil { fields[key] = .string(v) } }
        func addCustom(_ label: String, _ value: String, _ type: String = "text") {
            custom.append(.object(["id": .string(Bytes.newId()), "label": .string(label), "value": .string(value), "type": .string(type)]))
        }

        let urls = (((o["scope"] as? [String: Any])?["urls"] as? [Any]) ?? []).map(str).filter { !$0.isEmpty }
        let mainURL = category == .login || category == .apikey
        if mainURL, let first = urls.first { set("url", first) }
        for u in urls.dropFirst(mainURL ? 1 : 0) { addCustom(L("Site web"), u, "url") }

        for c in creds {
            switch str(c["type"]) {
            case "basic-auth":
                let user = val(c["username"])
                if user.contains("@") && !user.contains(" ") { set("email", user) } else { set("username", user) }
                set("password", val(c["password"]))
            case "passkey":
                if let pk = passkey(c) {
                    passkeys.append(pk)
                    set("url", "https://" + (pk["rpId"]?.string ?? ""))
                } else {
                    r.warnings.append(L("\(title) : passkey d'un type non pris en charge, ignorée"))
                }
            case "totp":
                let secret = str(c["secret"]).replacingOccurrences(of: " ", with: "")
                guard !secret.isEmpty else { break }
                let alg = str(c["algorithm"]).uppercased()
                let issuer = str(c["issuer"]), account = str(c["username"])
                func esc(_ s: String) -> String { s.addingPercentEncoding(withAllowedCharacters: .alphanumerics) ?? s }
                let label = esc(issuer.isEmpty ? title : issuer) + (account.isEmpty ? "" : ":" + esc(account))
                let uri = "otpauth://totp/\(label)?secret=\(secret)&period=\(int(c["period"], 30))&digits=\(int(c["digits"], 6))&algorithm=\(alg.isEmpty ? "SHA1" : alg)"
                    + (issuer.isEmpty ? "" : "&issuer=" + esc(issuer))
                if (try? Totp.parse(uri)) != nil { set("totp", uri) } else { r.warnings.append(L("\(title) : clé 2FA ignorée")) }
            case "note":
                let text = val(c["content"])
                if !text.isEmpty { notes = notes.isEmpty ? text : notes + "\n\n" + text }
            case "credit-card":
                set("number", val(c["number"])); set("holder", val(c["fullName"])); set("cvc", val(c["verificationNumber"])); set("pin", val(c["pin"]))
                let exp = val(c["expiryDate"])
                if exp.count >= 7, exp[exp.index(exp.startIndex, offsetBy: 4)] == "-" {
                    let y = exp.prefix(4), m = exp.dropFirst(5).prefix(2)
                    if y.allSatisfy(\.isNumber) && m.allSatisfy(\.isNumber) { set("expiry", "\(m)/\(y.suffix(2))") }
                }
            case "wifi":
                set("ssid", val(c["ssid"])); set("password", val(c["passphrase"]))
                let sec = val(c["networkSecurityType"])
                let map = ["wpa3-personal": "WPA3", "wpa2-personal": "WPA2", "wpa-personal": "WPA", "wep": "WEP", "unsecured": "Aucune"]
                set("security", map[sec] ?? sec)
            case "api-key":
                set("credential", val(c["key"])); set(category == .apikey ? "url" : "apiUrl", val(c["url"])); set("expires", val(c["expiryDate"]))
                let u = val(c["username"])
                if !u.isEmpty { addCustom(L("Nom d'utilisateur"), u) }
            case "ssh-key":
                let der = str(c["privateKey"])
                if !der.isEmpty {
                    if let bytes = unBase64Url(der) {
                        let b64 = Data(bytes).base64EncodedString(options: [.lineLength64Characters, .endLineWithLineFeed])
                        set("privateKey", "-----BEGIN PRIVATE KEY-----\n\(b64)\n-----END PRIVATE KEY-----")
                    } else {
                        r.warnings.append(L("\(title) : clé SSH illisible"))
                    }
                }
                set("keyType", str(c["keyType"]))
                let comment = str(c["keyComment"])
                if !comment.isEmpty { addCustom(L("Commentaire"), comment) }
            case "address":
                let city = [val(c["postalCode"]), val(c["city"])].filter { !$0.isEmpty }.joined(separator: " ")
                set("address", [val(c["streetAddress"]), city, val(c["country"])].filter { !$0.isEmpty }.joined(separator: "\n"))
                set("phone", val(c["tel"]))
            case "identity-document":
                let full = val(c["fullName"])
                if !full.isEmpty && fields["firstName"] == nil && fields["lastName"] == nil {
                    if let sp = full.firstIndex(of: " ") {
                        set("firstName", String(full[..<sp])); set("lastName", String(full[full.index(after: sp)...]))
                    } else { set("lastName", full) }
                }
                set("birthDate", val(c["birthDate"]))
                let dn = val(c["documentNumber"])
                set("idNumber", dn.isEmpty ? val(c["identificationNumber"]) : dn)
                set("idExpires", val(c["expiryDate"]))
            case "custom-fields":
                let mine = str(c["label"]) == asukeyFields
                for case let fld as [String: Any] in (c["fields"] as? [Any]) ?? [] {
                    let value = str(fld["value"]), name = str(fld["label"])
                    if value.isEmpty { continue }
                    if mine && !name.isEmpty { fields[name] = .string(value); continue }   // champ d'asukey, remis à sa place
                    let type: String
                    switch str(fld["fieldType"]) {
                    case "concealed-string": type = "secret"
                    case "email": type = "email"
                    case "date": type = "date"
                    default: type = "text"
                    }
                    addCustom(name.isEmpty ? L("Champ") : name, value, type)
                }
            default:
                break
            }
        }
        if fields.isEmpty && custom.isEmpty && notes.isEmpty && passkeys.isEmpty { return nil }
        if title == L("Sans titre"), let u = fields["url"]?.string, !Sentinel.host(of: u).isEmpty { title = Sentinel.host(of: u) }
        var item: [String: JSON] = [
            "id": .string(Bytes.newId()), "category": .string(category.rawValue), "title": .string(title),
            "created": .number(Double(created > 0 ? created * 1000 : now)), "updated": .number(Double(now)), "pwChanged": .number(Double(now)),
            "tags": .array(tags), "fields": .object(fields), "custom": .array(custom), "notes": .string(notes), "history": .array([]),
            "fav": .bool((o["favorite"] as? Bool) ?? false),
        ]
        if !passkeys.isEmpty { item["passkeys"] = .array(passkeys) }
        return .object(item)
    }

    /// Clé d'accès ECDSA P-256 (seule prise en charge par asukey) à partir d'une clé PKCS#8 en base64url.
    static func passkey(_ c: [String: Any]) -> JSON? {
        let credId = str(c["credentialId"]), rp = str(c["rpId"]).trimmingCharacters(in: .whitespaces)
        guard !credId.isEmpty, !rp.isEmpty, let der = unBase64Url(str(c["key"])), let id = unBase64Url(credId),
              (try? P256.Signing.PrivateKey(derRepresentation: der)) != nil else { return nil }
        let user = str(c["username"]), display = str(c["userDisplayName"])
        return .object([
            "id": .string(Bytes.base64Url(id)), "rpId": .string(rp.lowercased()), "rpName": .string(rp), "userId": .string(str(c["userHandle"])),
            "userName": .string(user), "userDisplayName": .string(display.isEmpty ? user : display),
            "privateKey": .string(Bytes.base64(der)), "alg": .number(-7), "created": .number(Double(Bytes.nowMs())),
        ])
    }

    /// base64 ou base64url, avec ou sans « = ».
    static func unBase64Url(_ s: String) -> [UInt8]? {
        var t = s.filter { !$0.isWhitespace }.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        guard !t.isEmpty else { return nil }
        while t.count % 4 != 0 { t += "=" }
        return Data(base64Encoded: t).map { [UInt8]($0) }
    }
}

extension Vault {
    /// Export CXF de tous les coffres ouverts (fichier en clair : à supprimer après usage), comme Windows 0.4.0.
    public func exportCXF() -> String {
        let text = Cxf.export(items, accountName: profileName.isEmpty ? "asukey" : profileName,
                              vaults: vaults.map { (id: $0.id, name: $0.name) })
        audit("export", detail: "CXF")
        try? save()
        return text
    }
}
