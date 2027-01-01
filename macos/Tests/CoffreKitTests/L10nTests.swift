import XCTest
@testable import CoffreKit

/// Français, anglais et espagnol (1.0.2).
final class L10nTests: XCTestCase {
    override func tearDown() { Lang.current = "fr" }

    func testTablesAreReadable() {
        XCTAssertGreaterThan(Lang.en.count, 1500)
        XCTAssertEqual(Set(Lang.en.keys), Set(Lang.es.keys))
    }

    /// Un nom entre les mots garde sa place, même s'il ressemble à « {1} ».
    func testValuesAreFilled() {
        let name = "{1}", vault = "Famille"
        XCTAssertEqual(L("Élément déplacé dans \(vault)"), "Élément déplacé dans Famille")
        Lang.current = "en"
        XCTAssertEqual(L("Élément déplacé dans \(vault)"), "Item moved to Famille")
        XCTAssertEqual(L("\(3) éléments déplacés dans \(name)"), "3 items moved to {1}")
        Lang.current = "es"
        XCTAssertEqual(L("Retirer \(vault) de la sélection"), "Quitar Famille de la selección")
    }

    func testPlural() {
        func items(_ n: Int) -> String { N(n, "\(n) élément", "\(n) éléments") }
        XCTAssertEqual([0, 1, 2].map(items), ["0 élément", "1 élément", "2 éléments"])
        Lang.current = "en"
        XCTAssertEqual([0, 1, 2].map(items), ["0 items", "1 item", "2 items"])
    }

    func testSystemLanguages() {
        XCTAssertEqual(["fr-CH", "es-MX", "en-GB", "de-DE"].map(Lang.forSystem), ["fr", "es", "en", "en"])
    }

    /// Un coffre écrit dans une langue se relit dans l'autre : seuls les textes affichés changent.
    func testStoredKeysDoNotChange() {
        let keys = Category.allCases.map { $0.fields.map(\.key) }
        Lang.current = "es"
        XCTAssertEqual(Category.allCases.map { $0.fields.map(\.key) }, keys)
        XCTAssertEqual(Category.login.label, "Credencial")
        XCTAssertEqual(Item.new(category: .login, vaultId: "v", by: "a").category, .login)
    }

    /// La page d'un envoi est dans la langue de l'expéditeur et s'ouvre partout.
    func testSecureSendFollowsTheLanguage() throws {
        Lang.current = "es"
        let page = try SecureSend.create(title: "Wi-Fi", fields: [.init(label: "clave", value: "abc", secret: true)], note: "", validity: 3600, sender: "Léa")
        XCTAssertTrue(page.html.contains("<html lang=\"es\">"))
        XCTAssertFalse(page.html.contains("Déchiffrer"))
        XCTAssertFalse(page.html.contains("%%"))
        Lang.current = "fr"
        XCTAssertEqual(try SecureSend.open(html: page.html, code: page.code)["title"]?.string, "Wi-Fi")
    }

    func testAskingInEnglishAndSpanish() {
        XCTAssertEqual(SukiAsk.understand("lock", items: [], language: "en"), .lock)
        XCTAssertEqual(SukiAsk.understand("bloquear", items: [], language: "es"), .lock)
        XCTAssertEqual(SukiAsk.understand("nueva tarjeta", items: [], language: "es"), .create(.card))
        XCTAssertEqual(SukiAsk.understand("new password", items: [], language: "en"), .generate)
        XCTAssertEqual(SukiAsk.understand("lock", items: [], language: "fr"), .nothing)
    }
}
