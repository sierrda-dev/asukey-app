import Foundation

/// Conflits de synchronisation (portage de ItemConflicts.cs, 1.0.2) : deux appareils ont modifié la même fiche sans se voir.
/// La plus récente reste la fiche, l'autre est gardée dans « conflicts » jusqu'au choix de l'utilisateur. Toutes les apps
/// appliquent exactement les mêmes règles, pour arriver au même résultat.
///
/// Une version est « connue » de la fiche, donc sans conflit, si la fiche en descend : sa date est dans « versions » ou
/// « conflicts », ou son contenu est celui de la fiche ou d'une de ses versions (archiver ou ignorer une alerte change la
/// date sans créer de version).
enum ItemConflicts {
    static let maxVersions = 20, maxConflicts = 10

    /// Ce qui n'est pas du contenu saisi : dates, état de rangement, historiques.
    private static let notContent: Set<String> =
        ["id", "vaultId", "created", "updated", "by", "versions", "conflicts", "history", "pwChanged", "fav", "archived", "deletedAt", "ignore", "pending"]

    static func time(_ j: JSON?) -> Int64 { j?.int64 ?? 0 }

    private static func list(_ item: JSON, _ key: String) -> [JSON] {
        (item[key]?.array ?? []).filter { $0["item"]?.object != nil }
    }

    /// Contenu comparable : valeurs vides retirées (une app écrit « notes: "" », une autre rien).
    static func content(_ item: JSON) -> String {
        var o: [String: JSON] = [:]
        for (k, v) in item.object ?? [:] where !notContent.contains(k) { if let p = prune(v) { o[k] = p } }
        return JSON.object(o).canonical()
    }

    private static func prune(_ j: JSON) -> JSON? {
        switch j {
        case .null: return nil
        case .object(let o):
            let r = o.compactMapValues { prune($0) }
            return r.isEmpty ? nil : .object(r)
        case .array(let a):
            let l = a.compactMap { prune($0) }
            return l.isEmpty ? nil : .array(l)
        case .string(let s): return s.isEmpty ? nil : j
        case .bool(let b): return b ? j : nil
        case .number: return j
        }
    }

    private static func pendingValue(_ item: JSON) -> String? {
        guard let s = item["pending"]?["v"]?.string, !s.isEmpty else { return nil }
        return s
    }

    private static func hasPassword(_ item: JSON, _ password: String) -> Bool {
        pendingValue(item) == password || item["fields"]?["password"]?.string == password
            || (item["history"]?.array ?? []).contains { $0["v"]?.string == password }
    }

    private static func known(_ winner: JSON, _ t: Int64, _ item: JSON) -> Bool {
        let versions = list(winner, "versions")
        if (versions + list(winner, "conflicts")).contains(where: { time($0["t"]) == t }) { return true }
        // Historique plein : une version plus ancienne que tout ce qu'il contient en est sortie.
        if versions.count >= maxVersions, let first = versions.map({ time($0["t"]) }).min(), first > t { return true }
        let mine = content(item)
        if content(winner) == mine { return true }
        // Nouveau mot de passe choisi ici, peut-être déjà posé sur le site : l'autre appareil ne l'a pas.
        if let next = pendingValue(item), !hasPassword(winner, next) { return false }
        return versions.contains { content($0["item"] ?? .null) == mine }
    }

    static func entry(_ item: JSON) -> JSON {
        var snap = item
        snap["versions"] = nil
        snap["conflicts"] = nil
        var e: [String: JSON] = ["t": .number(Double(time(item["updated"]))), "item": snap]
        if let by = item["by"], by != .null { e["by"] = by }
        return .object(e)
    }

    /// Réunion par date, de la plus ancienne à la plus récente ; à date égale, la première liste l'emporte.
    static func union(_ a: [JSON], _ b: [JSON], _ max: Int) -> [JSON] {
        var seen = Set<Int64>()
        let all = (a + b).filter { seen.insert(time($0["t"])).inserted }
        return Array(all.sorted { time($0["t"]) < time($1["t"]) }.suffix(max))
    }

    /// Fusionne deux états du même élément : le plus récent, avec l'autre version dans « conflicts » s'il ne la connaît pas.
    static func merge(_ a: JSON, _ b: JSON) -> JSON {
        let ta = time(a["updated"]), tb = time(b["updated"])
        if ta == tb && a["conflicts"] == nil && b["conflicts"] == nil { return a }
        let (winner, loser) = tb > ta ? (b, a) : (a, b)
        var missing = list(loser, "conflicts").filter { !known(winner, time($0["t"]), $0["item"] ?? .null) }
        if ta != tb && !known(winner, time(loser["updated"]), loser) { missing.append(entry(loser)) }
        if missing.isEmpty { return winner }
        var result = winner
        let conflicts = union(list(winner, "conflicts"), missing, maxConflicts)
        result["conflicts"] = .array(conflicts)
        // Les versions de l'autre branche suivent : un troisième appareil resté sur l'une d'elles n'est pas un conflit de plus.
        let kept = Set(conflicts.map { time($0["t"]) } + [time(winner["updated"])])
        let older = { (l: [JSON]) in l.filter { !kept.contains(time($0["t"])) } }
        result["versions"] = .array(union(older(list(winner, "versions")), older(list(loser, "versions")), maxVersions))
        return result
    }

    /// Fiche ouverte dans l'éditeur pendant qu'un autre appareil la modifiait : `current` n'a pas été vue par l'utilisateur, il
    /// ne faut pas la ranger en silence dans l'historique.
    static func editedMeanwhile(current: JSON, edited: JSON) -> Bool {
        let base = time(edited["updated"])
        guard time(current["updated"]) > base,
              let seen = list(current, "versions").filter({ time($0["t"]) >= base }).min(by: { time($0["t"]) < time($1["t"]) }) else { return false }
        let now = content(current)
        return now != content(edited) && now != content(seen["item"] ?? .null)
    }
}

/// Autre version d'une fiche, modifiée ailleurs en même temps.
public struct ItemConflict: Identifiable, Equatable, Sendable {
    /// Date de cette version, qui la désigne.
    public let id: Int64
    public let by: String?
    public let item: Item
}

/// Ce qui change entre deux versions, pour les montrer côte à côte.
public struct ItemDifference: Identifiable, Equatable, Sendable {
    public let id: String
    public let label: String
    public let mine: String
    public let other: String
    public let secret: Bool
}

public extension Item {
    var conflicts: [ItemConflict] {
        (json["conflicts"]?.array ?? []).compactMap { e in
            guard let snap = e["item"], snap.object != nil else { return nil }
            return ItemConflict(id: e["t"]?.int64 ?? 0, by: e["by"]?.string, item: Item(json: snap))
        }
    }

    func differences(with other: Item) -> [ItemDifference] {
        var out: [ItemDifference] = []
        func add(_ id: String, _ label: String, _ a: String, _ b: String, secret: Bool = false) {
            if a != b { out.append(ItemDifference(id: id, label: label, mine: a, other: b, secret: secret)) }
        }
        add("title", L("Titre").lowercased(), title, other.title)
        add("category", L("catégorie"), category.label, other.category.label)
        for f in category.fields { add("field." + f.key, f.label, field(f.key), other.field(f.key), secret: f.secret) }
        let listed = Set(category.fields.map(\.key))
        let extra = Set((json["fields"]?.object ?? [:]).keys).union((other.json["fields"]?.object ?? [:]).keys).subtracting(listed)
        for k in extra.sorted() { add("field." + k, k, field(k), other.field(k), secret: true) }
        var seen = Set<String>()
        for c in custom + other.custom where seen.insert(c.id).inserted {
            let a = custom.first { $0.id == c.id }, b = other.custom.first { $0.id == c.id }
            add("custom." + c.id, c.label.isEmpty ? L("champ") : c.label, a?.value ?? "", b?.value ?? "", secret: a?.isSecret == true || b?.isSecret == true || c.type == "totp")
        }
        add("pending", L("nouveau mot de passe proposé"), pendingPassword ?? "", other.pendingPassword ?? "", secret: true)
        add("notes", L("notes"), notes, other.notes)
        add("tags", L("tags"), tags.joined(separator: ", "), other.tags.joined(separator: ", "))
        add("passkeys", L("clés d'accès"), passkeys.map(\.rpId).joined(separator: ", "), other.passkeys.map(\.rpId).joined(separator: ", "))
        add("attachments", L("pièces jointes"), attachments.map(\.name).joined(separator: ", "), other.attachments.map(\.name).joined(separator: ", "))
        return out
    }
}
