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
            return (L("Voilà ton code"), [codeRow(it), openRow(it)])
        case .password(let id), .item(let id):
            guard let it = item(id) else { break }
            return (L("Le voilà"), mainAction(it) == nil ? [openRow(it)] : [itemRow(it), openRow(it)])
        case .noCode(let id):
            guard let it = item(id) else { break }
            return (L("\(it.title) n'a pas de code"), [openRow(it, detail: L("Active la 2FA sur le site, puis ajoute la clé ici"))])
        case .several(let ids):
            let found = ids.compactMap(item)
            return (voice ? L("J'en ai trouvé \(found.count)") : L("\(found.count) éléments"), found.map { it in
                switch SukiAsk.choose(it, for: text) {
                case .code: return codeRow(it)
                case .change: return changeRow(it, model)
                default: return itemRow(it)
                }
            })
        case .create(let c):
            return one(SukiRow(id: "create", icon: .symbol(Theme.symbol(c)), title: L("Ajouter : \(c.label)"),
                               detail: voice ? L("Je prépare la fiche, tu n'as plus qu'à la remplir") : L("La fiche s'ouvre, prête à remplir"), action: L("Préparer")) { [weak self] in
                self?.inMain { $0.newItem(c) }
            }, voice ? L("Je m'en occupe ?") : L("Nouvel élément"))
        case .expiring:
            let list = model.report.expiring
            return (list.isEmpty ? L("Rien n'expire bientôt") : list.count == 1 ? L("Un élément expire bientôt") : L("\(list.count) éléments expirent bientôt"),
                    list.map { openRow($0, detail: Sentinel.expiryText(of: $0) ?? "") })
        case .generate:
            return (L("Un mot de passe neuf"), [
                SukiRow(id: "new", icon: .symbol("key"), title: password, detail: L("\(password.count) caractères, jamais utilisé"), action: L("Copier"), mono: true) { [weak self] in
                    if let self { copy(password, secret: true, what: L("Mot de passe copié")) }
                },
                SukiRow(id: "other", icon: .symbol("arrow.triangle.2.circlepath"), title: L("Un autre"), detail: L("Selon les réglages du générateur")) { [weak self] in
                    self?.password = Generator.generate(model.generator)
                },
            ])
        case .change(let id?):
            guard let it = item(id) else { break }
            return one(changeRow(it, model), voice ? L("On le fait ensemble ?") : L("Changer un mot de passe"))
        case .change(nil):
            let list = toChange(model)
            return (list.isEmpty ? L("Aucun mot de passe à changer") : voice ? L("On le fait ensemble ?") : L("À changer"), list.map { changeRow($0, model) })
        case .lock:
            return one(SukiRow(id: "lock", icon: .symbol("lock"), title: L("Verrouiller asukey"),
                               detail: voice ? L("Je me rendors jusqu'à ton retour") : L("Le coffre se referme"), action: L("Verrouiller")) { model.lock() },
                       voice ? L("Je peux le faire tout de suite") : L("Verrouiller"))
        case .nothing: break
        }
        let found = model.quickResults(text)
        if !found.isEmpty { return (found.count > 1 ? voice ? L("J'en ai trouvé \(found.count)") : L("\(found.count) éléments") : L("Le voilà"), found.map(itemRow)) }
        return (voice ? L("Je n'ai rien trouvé. Essaie plutôt :") : L("Aucun résultat. Essaie plutôt :"), examples(model))
    }

    /// Avant la première lettre : le changement commencé, les favoris et les derniers ouverts, puis un mot de passe à changer.
    private func atHand(_ model: AppModel) -> (String, [SukiRow]) {
        let active = model.items.filter(\.isActive)
        guard !active.isEmpty else {
            return (L("Ton coffre est vide"), [SukiRow(id: "first", icon: .symbol("plus"), title: L("Ajouter un premier identifiant"), detail: L("La fiche s'ouvre dans asukey"),
                                                    action: L("Ajouter")) { [weak self] in self?.inMain { $0.newItem(.login) } }])
        }
        var seen = Set<String>()
        let recent = model.recentIds.compactMap { id in active.first { $0.id == id } }
        let near = (active.filter(\.fav) + recent + active.sorted { $0.updated > $1.updated }).filter { seen.insert($0.id).inserted }.prefix(4)
        let started = active.first { $0.pendingPassword != nil && model.vault?.canEdit($0.vaultId) == true }
        var rows = near.map(itemRow)
        if let started { rows.insert(changeRow(started, model), at: 0) }
        else if let next = toChange(model).first { rows.append(changeRow(next, model)) }
        return (L("À portée de main"), rows)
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
        SukiRow(id: "open-\(item.id)", icon: detail == nil ? .symbol("arrow.up.forward.app") : .item(item), title: detail == nil ? L("Ouvrir la fiche") : title(item),
                detail: detail ?? title(item), action: detail == nil ? "" : L("Ouvrir la fiche"), item: item) { [weak self] in self?.openItem(item) }
    }

    private func codeRow(_ item: Item) -> SukiRow {
        SukiRow(id: "code-\(item.id)", icon: .item(item), title: title(item), detail: title(item), action: L("Copier"), code: SukiAsk.totp(of: item), item: item) { [weak self] in
            self?.copyCode(item)
        }
    }

    private func changeRow(_ item: Item, _ model: AppModel) -> SukiRow {
        let id = "change-\(item.id)", name = title(item)
        guard model.vault?.canEdit(item.vaultId) == true else {
            return SukiRow(id: id, icon: .item(item), title: name, detail: L("Coffre en lecture seule : son propriétaire peut le changer"), item: item) {}
        }
        let started = item.pendingPassword != nil
        func has(_ list: [Item]) -> Bool { list.contains { $0.id == item.id } }
        let why: String
        if started { why = L("le nouveau attend d'être confirmé") }
        else if has(model.report.breached) { why = L("il a fuité") }
        else if has(model.report.reused) { why = L("il sert aussi sur un autre site") }
        else if has(model.report.weak) { why = L("il est facile à deviner") }
        else { why = L("en quelques clics") }
        return SukiRow(id: id, icon: .item(item), title: started ? L("Finir le changement") : L("Changer le mot de passe"), detail: L("\(name) : \(why)"),
                       action: started ? L("Reprendre") : Suki.present ? L("On y va") : L("Commencer"), item: item) { [weak self] in self?.begin(item) }
    }

    private func examples(_ model: AppModel) -> [SukiRow] {
        let coded = model.items.filter { $0.isActive && !SukiAsk.totp(of: $0).isEmpty }
        let list = [(coded.first(where: \.fav) ?? coded.first).map { L("Code \($0.title)") }, L("Un mot de passe solide"), L("Qu'est-ce qui expire bientôt ?")].compactMap { $0 }
        return list.map { text in SukiRow(id: text, icon: .symbol("text.bubble"), title: text) { [weak self] in self?.query = text } }
    }

    // MARK: Champs

    private func title(_ item: Item) -> String { item.title.isEmpty ? item.category.label : item.title }

    private func detail(_ item: Item) -> String {
        let text = item.subtitle
        return text == L("Sans identifiant") || text.isEmpty ? (item.host.isEmpty ? item.category.label : item.host) : text
    }

    /// Le champ principal de chaque catégorie ; nil si la fiche n'a rien à copier.
    private func mainAction(_ item: Item) -> (label: String, value: String, secret: Bool, what: String)? {
        let user = item.field("username").isEmpty ? item.field("email") : item.field("username")
        let out: (label: String, value: String, secret: Bool, what: String)
        switch item.category {
        case .card: out = (L("Copier le numéro"), item.field("number"), true, L("Numéro copié"))
        case .bank: out = (L("Copier l'IBAN"), item.field("iban"), true, L("IBAN copié"))
        case .apikey: out = (L("Copier la clé"), item.field("credential"), true, L("Clé copiée"))
        case .sshkey: out = (L("Copier la clé publique"), item.field("publicKey"), false, L("Clé publique copiée"))
        case .note: out = (L("Copier la note"), item.notes, true, L("Note copiée"))
        default:
            out = item.field("password").isEmpty ? (L("Copier l'identifiant"), user, false, L("Nom d'utilisateur copié"))
                : (L("Copier le mot de passe"), item.field("password"), true, L("Mot de passe copié"))
        }
        return out.value.isEmpty ? nil : out
    }
}
