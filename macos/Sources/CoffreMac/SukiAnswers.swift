import AppKit
import CoffreKit
import SwiftUI

/// Une proposition de Suki : Entrée ou un clic la fait. Rien ne se copie et rien ne s'ouvre avant.
struct SukiRow: Identifiable {
    enum Icon { case item(Item), symbol(String) }
    let id: String
    let icon: Icon
    let title: String
    var detail = ""
    var action = ""
    /// Clé 2FA : le titre est le code du moment.
    var code: String?
    /// Mot de passe : chasse fixe.
    var mono = false
    /// Élément dont les autres champs se copient aussi (⌥↩, ⌃↩, ⌘O, clic droit).
    var item: Item?
    let run: @MainActor () -> Void
}

extension SukiAnywhere {
    /// La réponse à la phrase en cours : une petite phrase et des propositions.
    var answer: (lead: String, rows: [SukiRow]) {
        guard let model, model.phase == .unlocked else { return ("", []) }
        let text = query.trimmingCharacters(in: .whitespaces)
        if text.isEmpty { return atHand(model) }
        let voice = Suki.present
        func item(_ id: String) -> Item? { model.items.first { $0.id == id } }
        func one(_ row: SukiRow?, _ lead: String) -> (String, [SukiRow]) { (lead, row.map { [$0] } ?? []) }

        // Une ou deux lettres : la recherche ordinaire suffit.
        switch text.count > 2 ? SukiAsk.understand(text, items: model.items) : .nothing {
        case .code(let id):
            guard let it = item(id) else { break }
            return ("Voilà ton code", [codeRow(it), openRow(it)])
        case .password(let id), .item(let id):
            guard let it = item(id) else { break }
            return ("Le voilà", mainAction(it) == nil ? [openRow(it)] : [itemRow(it), openRow(it)])
        case .noCode(let id):
            guard let it = item(id) else { break }
            return ("\(it.title) n'a pas de code", [openRow(it, detail: "Active la 2FA sur le site, puis ajoute la clé ici")])
        case .several(let ids):
            let found = ids.compactMap(item)
            return (voice ? "J'en ai trouvé \(found.count)" : "\(found.count) éléments", found.map { it in
                switch SukiAsk.choose(it, for: text) {
                case .code: return codeRow(it)
                case .change: return changeRow(it, model)
                default: return itemRow(it)
                }
            })
        case .create(let c):
            return one(SukiRow(id: "create", icon: .symbol(Theme.symbol(c)), title: "Ajouter : \(c.label)",
                               detail: voice ? "Je prépare la fiche, tu n'as plus qu'à la remplir" : "La fiche s'ouvre, prête à remplir", action: "Préparer") { [weak self] in
                self?.inMain { $0.newItem(c) }
            }, voice ? "Je m'en occupe ?" : "Nouvel élément")
        case .expiring:
            let list = model.report.expiring
            return (list.isEmpty ? "Rien n'expire bientôt" : list.count == 1 ? "Un élément expire bientôt" : "\(list.count) éléments expirent bientôt",
                    list.map { openRow($0, detail: Sentinel.expiryText(of: $0) ?? "") })
        case .generate:
            return ("Un mot de passe neuf", [
                SukiRow(id: "new", icon: .symbol("key"), title: password, detail: "\(password.count) caractères, jamais utilisé", action: "Copier", mono: true) { [weak self] in
                    if let self { copy(password, secret: true, what: "Mot de passe copié") }
                },
                SukiRow(id: "other", icon: .symbol("arrow.triangle.2.circlepath"), title: "Un autre", detail: "Selon les réglages du générateur") { [weak self] in
                    self?.password = Generator.generate(model.generator)
                },
            ])
        case .change(let id?):
            guard let it = item(id) else { break }
            return one(changeRow(it, model), voice ? "On le fait ensemble ?" : "Changer un mot de passe")
        case .change(nil):
            let list = toChange(model)
            return (list.isEmpty ? "Aucun mot de passe à changer" : voice ? "On le fait ensemble ?" : "À changer", list.map { changeRow($0, model) })
        case .lock:
            return one(SukiRow(id: "lock", icon: .symbol("lock"), title: "Verrouiller asukey",
                               detail: voice ? "Je me rendors jusqu'à ton retour" : "Le coffre se referme", action: "Verrouiller") { model.lock() },
                       voice ? "Je peux le faire tout de suite" : "Verrouiller")
        case .nothing: break
        }
        let found = model.quickResults(text)
        if !found.isEmpty { return (found.count > 1 ? voice ? "J'en ai trouvé \(found.count)" : "\(found.count) éléments" : "Le voilà", found.map(itemRow)) }
        return (voice ? "Je n'ai rien trouvé. Essaie plutôt :" : "Aucun résultat. Essaie plutôt :", examples(model))
    }

    /// Avant la première lettre : le changement commencé, les favoris et les derniers ouverts, puis un mot de passe à changer.
    private func atHand(_ model: AppModel) -> (String, [SukiRow]) {
        let active = model.items.filter(\.isActive)
        guard !active.isEmpty else {
            return ("Ton coffre est vide", [SukiRow(id: "first", icon: .symbol("plus"), title: "Ajouter un premier identifiant", detail: "La fiche s'ouvre dans asukey",
                                                    action: "Ajouter") { [weak self] in self?.inMain { $0.newItem(.login) } }])
        }
        var seen = Set<String>()
        let recent = model.recentIds.compactMap { id in active.first { $0.id == id } }
        let near = (active.filter(\.fav) + recent + active.sorted { $0.updated > $1.updated }).filter { seen.insert($0.id).inserted }.prefix(4)
        let started = active.first { $0.pendingPassword != nil && model.vault?.canEdit($0.vaultId) == true }
        var rows = near.map(itemRow)
        if let started { rows.insert(changeRow(started, model), at: 0) }
        else if let next = toChange(model).first { rows.append(changeRow(next, model)) }
        return ("À portée de main", rows)
    }

    private func toChange(_ model: AppModel) -> [Item] {
        PasswordChangeFlow(report: model.report) { model.vault?.canEdit($0.vaultId) ?? false }.steps.compactMap { s in
            model.items.first { $0.id == s.id && $0.isActive }
        }
    }

    // MARK: Lignes

    private func itemRow(_ item: Item) -> SukiRow {
        guard let main = mainAction(item) else { return openRow(item) }
        return SukiRow(id: item.id, icon: .item(item), title: title(item), detail: detail(item), action: main.label, item: item) { [weak self] in
            self?.copy(main.value, secret: main.secret, what: main.what)
        }
    }

    private func openRow(_ item: Item, detail: String? = nil) -> SukiRow {
        SukiRow(id: "open-\(item.id)", icon: detail == nil ? .symbol("arrow.up.forward.app") : .item(item), title: detail == nil ? "Ouvrir la fiche" : title(item),
                detail: detail ?? title(item), action: detail == nil ? "" : "Ouvrir la fiche", item: item) { [weak self] in self?.openItem(item) }
    }

    private func codeRow(_ item: Item) -> SukiRow {
        SukiRow(id: "code-\(item.id)", icon: .item(item), title: title(item), detail: title(item), action: "Copier", code: SukiAsk.totp(of: item), item: item) { [weak self] in
            self?.copyCode(item)
        }
    }

    private func changeRow(_ item: Item, _ model: AppModel) -> SukiRow {
        let id = "change-\(item.id)", name = title(item)
        guard model.vault?.canEdit(item.vaultId) == true else {
            return SukiRow(id: id, icon: .item(item), title: name, detail: "Coffre en lecture seule : son propriétaire peut le changer", item: item) {}
        }
        let started = item.pendingPassword != nil
        func has(_ list: [Item]) -> Bool { list.contains { $0.id == item.id } }
        let why: String
        if started { why = "le nouveau attend d'être confirmé" }
        else if has(model.report.breached) { why = "il a fuité" }
        else if has(model.report.reused) { why = "il sert aussi sur un autre site" }
        else if has(model.report.weak) { why = "il est facile à deviner" }
        else { why = "en quelques clics" }
        return SukiRow(id: id, icon: .item(item), title: started ? "Finir le changement" : "Changer le mot de passe", detail: "\(name) : \(why)",
                       action: started ? "Reprendre" : Suki.present ? "On y va" : "Commencer", item: item) { [weak self] in self?.begin(item) }
    }

    private func examples(_ model: AppModel) -> [SukiRow] {
        let coded = model.items.filter { $0.isActive && !SukiAsk.totp(of: $0).isEmpty }
        let list = [(coded.first(where: \.fav) ?? coded.first).map { "Code \($0.title)" }, "Un mot de passe solide", "Qu'est-ce qui expire bientôt ?"].compactMap { $0 }
        return list.map { text in SukiRow(id: text, icon: .symbol("text.bubble"), title: text) { [weak self] in self?.query = text } }
    }

    // MARK: Champs

    private func title(_ item: Item) -> String { item.title.isEmpty ? item.category.label : item.title }

    private func detail(_ item: Item) -> String {
        let text = item.subtitle
        return text == "Sans identifiant" || text.isEmpty ? (item.host.isEmpty ? item.category.label : item.host) : text
    }

    /// Le champ principal de chaque catégorie ; nil si la fiche n'a rien à copier.
    private func mainAction(_ item: Item) -> (label: String, value: String, secret: Bool, what: String)? {
        let user = item.field("username").isEmpty ? item.field("email") : item.field("username")
        let out: (label: String, value: String, secret: Bool, what: String)
        switch item.category {
        case .card: out = ("Copier le numéro", item.field("number"), true, "Numéro copié")
        case .bank: out = ("Copier l'IBAN", item.field("iban"), true, "IBAN copié")
        case .apikey: out = ("Copier la clé", item.field("credential"), true, "Clé copiée")
        case .sshkey: out = ("Copier la clé publique", item.field("publicKey"), false, "Clé publique copiée")
        case .note: out = ("Copier la note", item.notes, true, "Note copiée")
        default:
            out = item.field("password").isEmpty ? ("Copier l'identifiant", user, false, "Nom d'utilisateur copié")
                : ("Copier le mot de passe", item.field("password"), true, "Mot de passe copié")
        }
        return out.value.isEmpty ? nil : out
    }
}
