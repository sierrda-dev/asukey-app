import AppIntents
import AppKit
import Combine
import CoffreKit
import CoreSpotlight
import UniformTypeIdentifiers

/// asukey vu par macOS : les fiches trouvables dans Spotlight et ce que demandent Spotlight, Raccourcis et Siri (`Intents.swift`).
/// Le coffre reste chiffré : macOS ne reçoit que les titres et les sites (`SpotlightEntry`), et seulement si le réglage est activé.
@MainActor
final class SystemReach {
    static let shared = SystemReach()
    static let key = "spotlightItems"
    static var allowed: Bool { UserDefaults.standard.bool(forKey: key) }

    private(set) weak var model: AppModel?
    private var watching: Set<AnyCancellable> = []
    private var syncing: Task<Void, Never>?
    /// Fiche demandée pendant que le coffre était verrouillé : elle s'ouvre au déverrouillage, si on ne tarde pas.
    private var waiting: (id: String, until: Date)?
    /// Ce que macOS connaît, gardé à côté pour que Siri reconnaisse les noms coffre verrouillé.
    private var known: [SpotlightEntry]

    private static let domain = "fiches"
    private static let file: URL = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent(Bundle.main.bundleIdentifier ?? "asukey").appendingPathComponent("spotlight.json")

    private init() {
        known = (try? JSONDecoder().decode([SpotlightEntry].self, from: Data(contentsOf: Self.file))) ?? []
    }

    func attach(_ model: AppModel) {
        guard self.model == nil else { return }
        self.model = model
        if !Self.allowed && !known.isEmpty { clear() }
        model.$items.dropFirst().sink { [weak self] _ in self?.later() }.store(in: &watching)
        model.$phase.dropFirst().sink { [weak self] phase in
            Task { @MainActor in self?.phaseChanged(phase) }
        }.store(in: &watching)
        model.$waking.dropFirst().sink { [weak self] _ in
            Task { @MainActor in self?.openWaiting() }
        }.store(in: &watching)
    }

    private func phaseChanged(_ phase: AppModel.Phase) {
        // Coffre retiré de ce Mac : ses noms partent de Spotlight aussi.
        if phase == .welcome { waiting = nil; clear() } else { openWaiting() }
    }

    // MARK: Spotlight

    /// Réglage activé ou retiré.
    func settingChanged() { Self.allowed ? later() : clear() }

    private func later() {
        guard Self.allowed else { return }
        syncing?.cancel()
        syncing = Task {
            try? await Task.sleep(nanoseconds: 800_000_000)
            if !Task.isCancelled { await sync() }
        }
    }

    /// Met Spotlight à jour avec le coffre ouvert. Verrouillé, la liste vide ne veut rien dire : on ne touche à rien.
    func sync() async {
        guard Self.allowed, let model, model.vault != nil, CSSearchableIndex.isIndexingAvailable() else { return }
        let now = SpotlightEntry.list(model.items)
        let change = SpotlightEntry.changes(from: known, to: now)
        guard !change.removed.isEmpty || !change.updated.isEmpty else { return }
        let index = CSSearchableIndex.default()
        do {
            if !change.removed.isEmpty { try await index.deleteSearchableItems(withIdentifiers: change.removed) }
            if !change.updated.isEmpty { try await index.indexSearchableItems(change.updated.map(Self.searchable)) }
        } catch { return } // réessayé au prochain changement ou à la prochaine ouverture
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

    func clear() {
        syncing?.cancel()
        remember([])
        CSSearchableIndex.default().deleteAllSearchableItems { _ in }
    }

    private func remember(_ list: [SpotlightEntry]) {
        known = list
        if list.isEmpty { try? FileManager.default.removeItem(at: Self.file) }
        else if let data = try? JSONEncoder().encode(list) {
            try? FileManager.default.createDirectory(at: Self.file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? data.write(to: Self.file, options: .atomic)
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: Self.file.path)
        }
        AsukeyShortcuts.updateAppShortcutParameters()
    }

    // MARK: Noms donnés à Raccourcis et Siri

    var unlocked: Bool { model?.phase == .unlocked }

    /// Les noms que macOS peut garder : aucun si le réglage est coupé.
    var suggested: [SpotlightEntry] { Self.allowed ? known : [] }

    /// Coffre ouvert, une recherche faite par la personne trouve toutes les fiches ; verrouillé, seulement les noms déjà confiés.
    func find(_ text: String) -> [SpotlightEntry] {
        SpotlightEntry.find(text, in: unlocked ? SpotlightEntry.list(model?.items ?? []) : suggested)
    }

    /// Fiche d'un raccourci enregistré. Coffre verrouillé et nom non confié : « Fiche asukey », qui s'ouvrira après le déverrouillage.
    func entry(_ id: String) -> (title: String, detail: String)? {
        if unlocked { return model?.items.first { $0.id == id && $0.isActive }.map { let e = SpotlightEntry($0); return (e.title, e.detail) } }
        return suggested.first { $0.id == id }.map { ($0.title, $0.detail) } ?? (L("Fiche asukey"), L("Coffre verrouillé"))
    }

    // MARK: Demandes

    /// asukey vient peut-être d'être lancé pour répondre : le temps que son modèle soit là.
    func started() async throws -> AppModel {
        for _ in 0..<100 {
            if let model { return model }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
        throw ReachError.notStarted
    }

    /// Ouvre une fiche dans la fenêtre du coffre, après le déverrouillage s'il le faut.
    func open(_ id: String) {
        waiting = (id, Date().addingTimeInterval(300))
        SukiAnywhere.shared.close()
        SukiAnywhere.shared.showMain()
        openWaiting()
    }

    private func openWaiting() {
        guard let asked = waiting, let model, model.ready else { return }
        waiting = nil
        guard asked.until > Date() else { return }
        guard model.items.contains(where: { $0.id == asked.id && $0.isActive }) else { model.show(L("Cette fiche n'est plus dans ton coffre")); return }
        model.search = ""; model.listCategory = nil
        model.go(.all)
        model.selection = asked.id
    }

    /// Résultat choisi dans Spotlight.
    func open(_ activity: NSUserActivity) -> Bool {
        guard activity.activityType == CSSearchableItemActionType,
              let id = activity.userInfo?[CSSearchableItemActivityIdentifier] as? String else { return false }
        open(id)
        return true
    }
}

enum ReachError: Error, CustomLocalizedStringResourceConvertible {
    case notStarted, noVault
    var localizedStringResource: LocalizedStringResource {
        switch self {
        case .notStarted: return .init(stringLiteral: L("asukey n'a pas démarré. Ouvre-le, puis réessaie."))
        case .noVault: return .init(stringLiteral: L("Il n'y a pas encore de coffre sur ce Mac. Ouvre asukey pour en créer un."))
        }
    }
}
