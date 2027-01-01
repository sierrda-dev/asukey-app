import AppIntents
import CoffreKit

// Actions d'asukey dans Spotlight, Raccourcis et Siri. Aucune ne renvoie ni n'affiche un secret, et aucune ne copie un mot de passe
// du coffre : un raccourci lancé par une autre app pourrait alors le lire. Les textes sont lus à la compilation par
// `scripts/app-intents.sh` : ils doivent rester des littéraux.

/// Une fiche du coffre, pour macOS : son titre et son site, rien d'autre.
struct ItemEntity: AppEntity {
    static let typeDisplayRepresentation = TypeDisplayRepresentation(name: "Fiche")
    static let defaultQuery = ItemQuery()

    let id: String
    let title: String
    let detail: String

    var displayRepresentation: DisplayRepresentation { DisplayRepresentation(title: "\(title)", subtitle: "\(detail)") }
}

struct ItemQuery: EntityStringQuery {
    @MainActor
    func entities(for identifiers: [String]) async throws -> [ItemEntity] {
        _ = try await SystemReach.shared.started()
        return identifiers.compactMap { id in SystemReach.shared.entry(id).map { ItemEntity(id: id, title: $0.title, detail: $0.detail) } }
    }

    @MainActor
    func entities(matching string: String) async throws -> [ItemEntity] {
        _ = try await SystemReach.shared.started()
        return SystemReach.shared.find(string).map(ItemEntity.init)
    }

    @MainActor
    func suggestedEntities() async throws -> [ItemEntity] {
        _ = try await SystemReach.shared.started()
        return SystemReach.shared.suggested.map(ItemEntity.init)
    }
}

private extension ItemEntity {
    init(_ entry: SpotlightEntry) { self.init(id: entry.id, title: entry.title, detail: entry.detail) }
}

struct OpenItemIntent: OpenIntent {
    static let title: LocalizedStringResource = "Ouvrir une fiche"
    static let description = IntentDescription("Ouvre une fiche dans asukey. Si le coffre est verrouillé, elle s'ouvre après le déverrouillage.")
    static let openAppWhenRun = true

    @Parameter(title: "Fiche", requestValueDialog: "Quelle fiche ?")
    var target: ItemEntity

    static var parameterSummary: some ParameterSummary { Summary("Ouvrir \(\.$target)") }

    @MainActor
    func perform() async throws -> some IntentResult {
        guard try await SystemReach.shared.started().phase != .welcome else { throw ReachError.noVault }
        SystemReach.shared.open(target.id)
        return .result()
    }
}

struct AskSukiIntent: AppIntent {
    static let title: LocalizedStringResource = "Demander à asukey"
    static let description = IntentDescription("Ouvre la recherche d'asukey avec ta demande, par exemple « code Netflix ». La réponse s'affiche dans asukey seulement.")
    static let openAppWhenRun = false

    @Parameter(title: "Demande", requestValueDialog: "Que cherches-tu ?")
    var request: String

    static var parameterSummary: some ParameterSummary { Summary("Demander \(\.$request) à asukey") }

    @MainActor
    func perform() async throws -> some IntentResult {
        guard try await SystemReach.shared.started().phase != .welcome else { throw ReachError.noVault }
        SukiAnywhere.shared.call(asking: request)
        return .result()
    }
}

struct GeneratePasswordIntent: AppIntent {
    static let title: LocalizedStringResource = "Générer un mot de passe"
    static let description = IntentDescription("Copie un mot de passe neuf, selon les réglages du générateur. Il ne s'affiche pas et s'efface du presse-papiers après le délai choisi.")
    static let openAppWhenRun = false

    static var parameterSummary: some ParameterSummary { Summary("Copier un mot de passe neuf") }

    @MainActor
    func perform() async throws -> some IntentResult & ProvidesDialog {
        let model = try await SystemReach.shared.started()
        let password = Generator.generate(model.generator)
        model.copy(password, secret: true, what: L("Mot de passe copié"), announced: true)
        if model.clipboardSeconds > 0 {
            return .result(dialog: "Mot de passe de \(password.count) caractères copié, effacé dans \(model.clipboardSeconds) s.")
        }
        return .result(dialog: "Mot de passe de \(password.count) caractères copié.")
    }
}

struct LockIntent: AppIntent {
    static let title: LocalizedStringResource = "Verrouiller asukey"
    static let description = IntentDescription("Referme le coffre.")
    static let openAppWhenRun = false

    static var parameterSummary: some ParameterSummary { Summary("Verrouiller asukey") }

    @MainActor
    func perform() async throws -> some IntentResult & ProvidesDialog {
        try await SystemReach.shared.started().lock()
        return .result(dialog: "Ton coffre est verrouillé.")
    }
}

/// Proposées d'office dans Spotlight, Raccourcis et Siri, sans rien préparer.
struct AsukeyShortcuts: AppShortcutsProvider {
    static var appShortcuts: [AppShortcut] {
        AppShortcut(intent: OpenItemIntent(), phrases: [
            "Ouvre \(\.$target) dans \(.applicationName)",
            "Ouvre ma fiche \(\.$target) dans \(.applicationName)",
            "Ouvre une fiche dans \(.applicationName)",
        ], shortTitle: "Ouvrir une fiche", systemImageName: "key")
        AppShortcut(intent: AskSukiIntent(), phrases: [
            "Demande à \(.applicationName)",
            "Cherche dans \(.applicationName)",
        ], shortTitle: "Demander à asukey", systemImageName: "magnifyingglass")
        AppShortcut(intent: GeneratePasswordIntent(), phrases: [
            "Génère un mot de passe avec \(.applicationName)",
            "Nouveau mot de passe avec \(.applicationName)",
        ], shortTitle: "Générer un mot de passe", systemImageName: "wand.and.stars")
        AppShortcut(intent: LockIntent(), phrases: [
            "Verrouille \(.applicationName)",
            "Verrouille mon coffre \(.applicationName)",
        ], shortTitle: "Verrouiller", systemImageName: "lock")
    }
}
