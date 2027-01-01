import Foundation

/// Fusion de deux états du même coffre (portage de VaultSession.Merge, VaultSync.cs) : la version Mac et la
/// version Windows appliquent exactement les mêmes règles, pour qu'un fichier synchronisé reste cohérent.
enum Merge {
    /// Fusionne `remote` dans `local`. Renvoie vrai si `local` a changé.
    static func merge(local: inout JSON, remote: JSON, remoteNewer: Bool) -> Bool {
        // Le Mode voyage n'est jamais fusionné.
        if isSet(local["travel"]) || isSet(remote["travel"]) { return false }
        let before = local.canonical()

        // Pierres tombales : union, date la plus récente, oubliées après 180 jours.
        var tombs: [String: Int64] = [:]
        for (k, v) in local["tombs"]?.object ?? [:] { tombs[k] = v.int64 ?? 0 }
        for (k, v) in remote["tombs"]?.object ?? [:] { tombs[k] = max(tombs[k] ?? 0, v.int64 ?? 0) }
        let limit = Bytes.nowMs() - 180 * 86_400_000
        tombs = tombs.filter { $0.value >= limit }

        // Éléments : le plus récent gagne, l'autre version est gardée en cas de conflit ; une pierre tombale plus récente que l'élément le supprime.
        var map: [String: JSON] = [:]
        var order: [String] = []
        for it in local["items"]?.array ?? [] {
            guard let id = it["id"]?.string else { continue }
            if map[id] == nil { order.append(id) }
            map[id] = it
        }
        for it in remote["items"]?.array ?? [] {
            guard let id = it["id"]?.string else { continue }
            if let cur = map[id] {
                map[id] = ItemConflicts.merge(cur, it)
            } else {
                map[id] = it; order.append(id)
            }
        }
        let items: [JSON] = order.compactMap { id in
            guard let it = map[id] else { return nil }
            if let t = tombs[id], t >= (it["updated"]?.int64 ?? 0) { return nil }
            return it
        }
        local["items"] = .array(items)

        // Coffres : ceux de l'appareil le plus récemment modifié l'emportent.
        var vaults: [String: JSON] = [:]
        var vorder: [String] = []
        for v in local["vaults"]?.array ?? [] {
            guard let id = v["id"]?.string else { continue }
            if vaults[id] == nil { vorder.append(id) }
            vaults[id] = v
        }
        for v in remote["vaults"]?.array ?? [] {
            guard let id = v["id"]?.string else { continue }
            if vaults[id] == nil { vaults[id] = v; vorder.append(id) } else if remoteNewer { vaults[id] = v }
        }
        var vlist = vorder.compactMap { vaults[$0] }.filter { tombs[$0["id"]?.string ?? ""] == nil }
        if vlist.isEmpty, let rv = remote["vaults"]?.array, !rv.isEmpty { vlist = rv }
        if !vlist.isEmpty { local["vaults"] = .array(vlist) }

        if remoteNewer {
            if let rp = remote["profile"], isSet(rp) {
                let lu = local["profile"]?["updated"]?.int64 ?? Int64.min
                if !isSet(local["profile"]) || (rp["updated"]?.int64 ?? 0) >= lu { local["profile"] = rp }
            }
            if let favs = remote["sharedFavs"] { local["sharedFavs"] = favs }
        }
        if !isSet(local["identity"]), let id = remote["identity"], isSet(id) { local["identity"] = id }

        // Journal : réunion sans doublons, trié par date, 2 000 entrées au plus.
        var seen = Set<String>()
        var audit: [JSON] = []
        for a in (local["audit"]?.array ?? []) + (remote["audit"]?.array ?? []) {
            let key = "\(a["t"]?.int64 ?? 0)|\(a["a"]?.string ?? "")|\(a["id"]?.string ?? "")|\(a["dev"]?.string ?? "")"
            if seen.insert(key).inserted { audit.append(a) }
        }
        audit.sort { ($0["t"]?.int64 ?? 0) < ($1["t"]?.int64 ?? 0) }
        local["audit"] = .array(Array(audit.suffix(2000)))

        // Envois sécurisés : réunion par identifiant.
        if let rs = remote["sends"]?.array {
            var ids = Set<String>()
            var sends: [JSON] = []
            for s in (local["sends"]?.array ?? []) + rs where ids.insert(s["id"]?.string ?? "").inserted { sends.append(s) }
            sends.sort { ($0["created"]?.int64 ?? 0) < ($1["created"]?.int64 ?? 0) }
            local["sends"] = .array(sends)
        }

        // Brouillons : le plus récent de chaque, sauf s'il est dépassé par l'élément enregistré.
        if let rd = remote["drafts"]?.array {
            var best: [String: JSON] = [:]
            var dorder: [String] = []
            for d in (local["drafts"]?.array ?? []) + rd {
                let id = d["id"]?.string ?? ""
                if let cur = best[id] {
                    if (d["updated"]?.int64 ?? 0) > (cur["updated"]?.int64 ?? 0) { best[id] = d }
                } else { best[id] = d; dorder.append(id) }
            }
            let drafts = dorder.compactMap { best[$0] }.filter { d in
                !items.contains { $0["id"]?.string == d["id"]?.string && ($0["updated"]?.int64 ?? 0) >= (d["updated"]?.int64 ?? 0) }
            }
            local["drafts"] = .array(Array(drafts.suffix(20)))
        }

        local["tombs"] = tombs.isEmpty ? nil : JSON.object(tombs.mapValues { JSON.number(Double($0)) })
        local["updated"] = .number(Double(max(local["updated"]?.int64 ?? 0, remote["updated"]?.int64 ?? 0)))
        return local.canonical() != before
    }

    private static func isSet(_ v: JSON?) -> Bool {
        guard let v else { return false }
        return v != .null
    }
}
