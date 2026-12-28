import AppIntents
import CoffreKit

// Actions d'asukey dans Spotlight, Raccourcis et Siri, les mêmes que sur Mac. Aucune ne renvoie ni n'affiche un secret, et aucune ne
// copie un mot de passe du coffre : un raccourci lancé par une autre app pourrait alors le lire. Les textes sont lus à la
// compilation : ils doivent rester des littéraux.

/// Une fiche du coffre, pour iOS : son titre et son site, rien d'autre.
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
        identifiers.compactMap { id in SystemReach.shared.entry(id).map { ItemEntity(id: id, title: $0.title, detail: $0.detail) } }
    }

    @MainActor
    func entities(matching string: String) async throws -> [ItemEntity] { SystemReach.shared.find(string).map(ItemEntity.init) }

    @MainActor
    func suggestedEntities() async throws -> [ItemEntity] { SystemReach.shared.suggested.map(ItemEntity.init) }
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
        try SystemReach.shared.ask(.item(target.id))
        return .result()
    }
}

struct AskSukiIntent: AppIntent {
    static let title: LocalizedStringResource = "Demander à Suki"
    static let description = IntentDescription("Ouvre la pilule de Suki avec ta demande, par exemple « code Netflix ». La réponse s'affiche dans asukey seulement.")
    static let openAppWhenRun = true

    @Parameter(title: "Demande", requestValueDialog: "Que cherches-tu ?")
    var request: String

    static var parameterSummary: some ParameterSummary { Summary("Demander \(\.$request) à Suki") }

    @MainActor
    func perform() async throws -> some IntentResult {
        try SystemReach.shared.ask(.suki(request))
        return .result()
    }
}

struct GeneratePasswordIntent: AppIntent {
    static let title: LocalizedStringResource = "Générer un mot de passe"
    static let description = IntentDescription("Ouvre le générateur d'asukey. Rien n'est copié sans toi.")
    static let openAppWhenRun = true

    static var parameterSummary: some ParameterSummary { Summary("Générer un mot de passe") }

    @MainActor
    func perform() async throws -> some IntentResult {
        try SystemReach.shared.ask(.generator)
        return .result()
    }
}

struct LockIntent: AppIntent {
    static let title: LocalizedStringResource = "Verrouiller asukey"
    static let description = IntentDescription("Referme le coffre.")
    static let openAppWhenRun = false

    static var parameterSummary: some ParameterSummary { Summary("Verrouiller asukey") }

    @MainActor
    func perform() async throws -> some IntentResult & ProvidesDialog {
        AppModel.shared.lock(byHand: true)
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
        ], shortTitle: "Demander à Suki", systemImageName: "magnifyingglass")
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
