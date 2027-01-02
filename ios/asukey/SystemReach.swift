import AppIntents
import Combine
import CoffreKit
import CoreSpotlight
import SwiftUI
import UniformTypeIdentifiers

/// asukey vu par iOS : les fiches trouvables dans Spotlight et ce que demandent Spotlight, Raccourcis et Siri (`Intents.swift`).
/// Le coffre reste chiffré : iOS ne reçoit que les titres et les sites (`SpotlightEntry`), et seulement si le réglage est activé.
@MainActor
final class SystemReach {
    enum Request { case item(String), suki(String), generator }

    static let shared = SystemReach()
    static let key = "spotlightItems"
    static var allowed: Bool { UserDefaults.standard.bool(forKey: key) }

    private let model = AppModel.shared
    private var watching: Set<AnyCancellable> = []
    private var syncing: Task<Void, Never>?
    /// Demandé pendant que le coffre était verrouillé : fait au déverrouillage, si on ne tarde pas.
    private var waiting: (request: Request, until: Date)?
    /// Ce qu'iOS connaît, gardé à côté pour que Siri reconnaisse les noms coffre verrouillé.
    private var known: [SpotlightEntry]

    private static let domain = "fiches"
    private static let file: URL = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("asukey/spotlight.json")

    private init() {
        known = (try? JSONDecoder().decode([SpotlightEntry].self, from: Data(contentsOf: Self.file))) ?? []
        if !Self.allowed && !known.isEmpty { clear() }
        model.$items.dropFirst().sink { [weak self] _ in self?.later() }.store(in: &watching)
        model.$phase.dropFirst().sink { [weak self] phase in
            Task { @MainActor in self?.phaseChanged(phase) }
        }.store(in: &watching)
        model.$waking.dropFirst().sink { [weak self] _ in
            Task { @MainActor in self?.answer() }
        }.store(in: &watching)
    }

    private func phaseChanged(_ phase: AppModel.Phase) {
        // Coffre retiré de cet appareil : ses noms partent de Spotlight aussi.
        if phase == .welcome { waiting = nil; clear() } else { answer() }
    }

    // MARK: Spotlight

    /// Réglage activé ou retiré.
    func settingChanged() { if Self.allowed { later() } else { clear() } }

    private func later() {
        guard Self.allowed else { return }
        syncing?.cancel()
        syncing = Task {
            try? await Task.sleep(nanoseconds: 800_000_000)
            if !Task.isCancelled { await sync() }
        }
    }

    /// Met Spotlight à jour avec le coffre ouvert. Verrouillé, la liste vide ne veut rien dire : on ne touche à rien.
    private func sync() async {
        guard Self.allowed, model.vault != nil, CSSearchableIndex.isIndexingAvailable() else { return }
        let now = SpotlightEntry.list(model.items)
        let change = SpotlightEntry.changes(from: known, to: now)
        guard !change.removed.isEmpty || !change.updated.isEmpty else { return }
        let index = CSSearchableIndex.default()
        do {
            if !change.removed.isEmpty { try await index.deleteSearchableItems(withIdentifiers: change.removed) }
            if !change.updated.isEmpty { try await index.indexSearchableItems(change.updated.map(Self.searchable)) }
        } catch { return }   // réessayé au prochain changement ou à la prochaine ouverture
        // Réglage retiré, ou coffre retiré, pendant l'envoi : rien ne doit rester.
        guard Self.allowed, model.phase != .welcome else { clear(); return }
        remember(now)
    }

    private static func searchable(_ entry: SpotlightEntry) -> CSSearchableItem {
        let about = CSSearchableItemAttributeSet(contentType: .content)
        about.title = entry.title
        about.displayName = entry.title
        about.contentDescription = L("\(entry.detail) · Ouvrir dans asukey")
        about.keywords = entry.keywords
        let item = CSSearchableItem(uniqueIdentifier: entry.id, domainIdentifier: domain, attributeSet: about)
        item.expirationDate = .distantFuture
        return item
    }

    private func clear() {
        syncing?.cancel()
        remember([])
        CSSearchableIndex.default().deleteAllSearchableItems { _ in }
    }

    private func remember(_ list: [SpotlightEntry]) {
        known = list
        var file = Self.file
        if list.isEmpty { try? FileManager.default.removeItem(at: file) }
        else if let data = try? JSONEncoder().encode(list) {
            try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
            // Lisible par Siri une fois l'appareil déverrouillé depuis son démarrage ; jamais dans une sauvegarde.
            try? data.write(to: file, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
            var values = URLResourceValues()
            values.isExcludedFromBackup = true
            try? file.setResourceValues(values)
        }
        AsukeyShortcuts.updateAppShortcutParameters()
    }

    // MARK: Noms donnés à Raccourcis et Siri

    private var unlocked: Bool { model.phase == .unlocked }

    /// Les noms qu'iOS peut garder : aucun si le réglage est coupé.
    var suggested: [SpotlightEntry] { Self.allowed ? known : [] }

    /// Coffre ouvert, une recherche faite par la personne trouve toutes les fiches ; verrouillé, seulement les noms déjà confiés.
    func find(_ text: String) -> [SpotlightEntry] { SpotlightEntry.find(text, in: unlocked ? SpotlightEntry.list(model.items) : suggested) }

    /// Fiche d'un raccourci enregistré. Coffre verrouillé et nom non confié : « Fiche asukey », qui s'ouvrira après le déverrouillage.
    func entry(_ id: String) -> (title: String, detail: String)? {
        if unlocked { return model.items.first { $0.id == id && $0.isActive }.map { let e = SpotlightEntry($0); return (e.title, e.detail) } }
        return suggested.first { $0.id == id }.map { ($0.title, $0.detail) } ?? (L("Fiche asukey"), L("Coffre verrouillé"))
    }

    // MARK: Demandes

    /// Répond dans l'app, après le déverrouillage s'il le faut.
    func ask(_ request: Request) throws {
        guard model.phase != .welcome else { throw ReachError.noVault }
        waiting = (request, Date().addingTimeInterval(300))
        answer()
    }

    private func answer() {
        guard let asked = waiting, model.phase == .unlocked, !model.guiding, model.waking == nil else { return }
        waiting = nil
        guard asked.until > Date() else { return }
        model.closeSheets()
        switch asked.request {
        case .generator: model.showGenerator = true
        case .item(let id):
            guard model.items.contains(where: { $0.id == id && $0.isActive }) else { model.show(L("Cette fiche n'est plus dans ton coffre")); return }
            model.tab = .items
            model.open(item: id, in: .items, alone: true)
        case .suki(let text):
            model.paths[.home] = []
            model.tab = .home
            Task {
                // Changer d'onglet referme la pilule : elle s'ouvre une fois l'accueil en place.
                try? await Task.sleep(nanoseconds: 350_000_000)
                guard model.phase == .unlocked, model.tab == .home else { return }
                model.sukiQuery = text
                withAnimation(Motion.pop) { model.sukiPage = .ask }
            }
        }
    }

    /// Résultat choisi dans Spotlight.
    func open(_ activity: NSUserActivity) {
        guard activity.activityType == CSSearchableItemActionType,
              let id = activity.userInfo?[CSSearchableItemActivityIdentifier] as? String else { return }
        try? ask(.item(id))
    }
}

enum ReachError: Error, CustomLocalizedStringResourceConvertible {
    case noVault
    var localizedStringResource: LocalizedStringResource { LocalizedStringResource(stringLiteral: L("Il n'y a pas encore de coffre sur cet appareil. Ouvre asukey pour en créer un.")) }
}
