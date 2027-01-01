import Foundation

// Changer un mot de passe pas à pas (même parcours que Windows 0.4.4 et Android, commun au Mac et à l'iPhone) : copier le
// nouveau, le changer sur le site, confirmer. L'ancien reste dans la fiche jusqu'à la confirmation ; le nouveau attend à
// côté (« pending ») dès qu'il est copié, donc on peut s'arrêter et reprendre, même sur un autre appareil.

extension Item {
    /// Nouveau mot de passe en attente de confirmation : l'ancien sert encore au remplissage.
    public var pendingPassword: String? {
        guard let v = json["pending"]?["v"]?.string, !v.isEmpty else { return nil }
        return v
    }
}

extension Sentinel {
    /// Autres éléments actifs qui ont le même mot de passe.
    public static func samePassword(_ items: [Item], as item: Item) -> [Item] {
        let pw = item.field("password")
        return pw.isEmpty ? [] : items.filter { $0.isActive && $0.id != item.id && $0.field("password") == pw }
    }
}

/// Avancement du parcours, sans interface : quels éléments, lequel en cours, à quelle étape.
public struct PasswordChangeFlow {
    public struct Step: Equatable, Sendable {
        public let id: String
        /// breached, reused, weak, old ; vide quand la personne a choisi l'élément sans alerte.
        public let kind: String
    }
    public enum Stage: Int, Sendable { case copy = 1, site, confirm }

    public private(set) var steps: [Step]
    public private(set) var index = 0
    /// Mots de passe changés pendant ce passage.
    public private(set) var changed = 0
    /// Nouveau mot de passe proposé pour l'élément en cours.
    public private(set) var proposed = ""
    /// Site ouvert pendant ce passage : l'étape en cours devient la confirmation.
    public var siteOpened = false
    /// Élément demandé par la personne : proposé même s'il n'est plus en alerte.
    private var forced: String?

    /// File : les changements commencés, puis compromis, réutilisés (ceux qui partagent un mot de passe se suivent), faibles.
    public init(report r: SentinelReport, startingWith first: Item? = nil, canEdit: (Item) -> Bool) {
        var seen = Set<String>()
        var list: [(step: Step, started: Bool)] = []
        func add(_ items: [Item], _ kind: String) {
            for it in items where !it.field("password").isEmpty && canEdit(it) && seen.insert(it.id).inserted {
                list.append((Step(id: it.id, kind: kind), it.pendingPassword != nil))
            }
        }
        add(r.breached, "breached")
        var groups: [String] = []
        for it in r.reused where !groups.contains(it.field("password")) { groups.append(it.field("password")) }
        for pw in groups { add(r.reused.filter { $0.field("password") == pw }, "reused") }
        add(r.weak, "weak")
        var queue = list.filter { $0.started }.map(\.step) + list.filter { !$0.started }.map(\.step)
        if let first {
            let known = queue.first { $0.id == first.id }
            queue.removeAll { $0.id == first.id }
            queue.insert(known ?? Step(id: first.id, kind: r.old.contains { $0.id == first.id } ? "old" : ""), at: 0)
            forced = first.id
        }
        steps = queue
    }

    public var step: Step? { index < steps.count ? steps[index] : nil }
    public var left: Int { max(0, steps.count - index) }

    /// Saute les éléments réglés entre-temps (ex. un jumeau réutilisé) et prépare un mot de passe pour le suivant.
    public mutating func settle(report r: SentinelReport, items: [Item], generate: () -> String) {
        while let s = step {
            if !proposed.isEmpty, let it = items.first(where: { $0.id == s.id }), it.pendingPassword == nil, it.field("password") == proposed {
                confirmed() // confirmé ailleurs : dans la pilule de Suki, ou sur un autre appareil
                continue
            }
            if let it = items.first(where: { $0.id == s.id }), it.deletedAt == nil,
               s.id == forced || it.pendingPassword != nil || (r.breached + r.reused + r.weak).contains(where: { $0.id == s.id }) {
                guard proposed.isEmpty else { return }
                siteOpened = it.pendingPassword != nil // repris : on ne sait pas si le site a été changé, on demande de confirmer
                proposed = it.pendingPassword ?? generate()
                return
            }
            next()
        }
    }

    public func stage(_ item: Item, hasSite: Bool) -> Stage {
        if item.pendingPassword != proposed { return .copy }
        return hasSite && !siteOpened ? .site : .confirm
    }

    public mutating func propose(_ password: String) { proposed = password }

    public mutating func next() {
        index += 1
        forced = nil
        proposed = ""
        siteOpened = false
    }

    public mutating func confirmed() {
        changed += 1
        next()
    }

    /// « Je ne l'ai pas changé » : on reste sur l'élément, avec un nouveau mot de passe.
    public mutating func abandoned() {
        forced = step?.id
        proposed = ""
        siteOpened = false
    }

    // MARK: Textes (mêmes phrases que Windows et Android)

    public static func why(_ item: Item, kind: String, items: [Item]) -> String {
        switch kind {
        case "breached": return L("Ce mot de passe est apparu dans une fuite de données. Change-le avant les autres.")
        case "reused":
            let same = Sentinel.samePassword(items, as: item)
            guard let first = same.first else { return L("Ce mot de passe a servi sur plusieurs sites. Donne à celui-ci le sien.") }
            if same.count == 1 { return L("\(first.title) utilise le même mot de passe. Si l'un des deux fuit, l'autre tombe aussi.") }
            let others = same.count - 1
            return N(others, "\(first.title) et \(others) autre utilisent le même mot de passe. Si l'un fuit, tous tombent.",
                     "\(first.title) et \(others) autres utilisent le même mot de passe. Si l'un fuit, tous tombent.")
        case "weak": return L("Ce mot de passe est facile à deviner.")
        case "old": return L("Ce mot de passe n'a pas changé depuis plus d'un an.")
        default: return L("Donne un nouveau mot de passe à ce compte.")
        }
    }

    /// Ce que dit une étape : titre, explication et bouton.
    public static func words(_ stage: Stage, hasSite: Bool) -> (title: String, detail: String, action: String) {
        switch stage {
        case .copy:
            return (L("Copie le nouveau mot de passe"), L("asukey le garde de côté dans la fiche. Tu le colleras ensuite \(hasSite ? L("sur le site") : L("là où il sert"))."), L("Copier"))
        case .site:
            return (L("Change-le sur le site"), L("asukey ouvre la page de changement. Le site te demandera sans doute l'ancien."), L("Ouvrir le site"))
        case .confirm:
            return hasSite
                ? (L("C'est changé sur le site ?"), L("Confirme seulement quand le site a accepté le nouveau mot de passe."), L("Oui, c'est changé"))
                : (L("Change-le là où il sert, puis confirme"), L("Dans l'application ou sur l'appareil concerné : cette fiche n'a pas d'adresse de site."), L("C'est changé"))
        }
    }

    public static func changedText(_ n: Int) -> String {
        n == 0 ? L("Aucun mot de passe n'a été changé.") : n == 1 ? L("1 mot de passe changé.") : L("\(n) mots de passe changés.")
    }

    /// « Comptes en ordre : 24 sur 28. »
    public static func inOrder(_ r: SentinelReport) -> String {
        let toChange = Set((r.breached + r.reused + r.weak).map(\.id)).count
        return L("Comptes en ordre : \(r.total - toChange) sur \(r.total).")
    }
}
