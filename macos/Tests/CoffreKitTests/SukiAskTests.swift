import XCTest
@testable import CoffreKit

/// « Demande à Suki » : les phrases courtes que l'on écrit vraiment.
final class SukiAskTests: XCTestCase {
    private func item(_ title: String, _ category: CoffreKit.Category = .login, _ fields: [String: String] = [:]) -> Item {
        var it = Item.new(category: category, vaultId: "v", by: "")
        it.title = title
        it.json["id"] = .string(title)
        for (key, value) in fields { it.setField(key, value) }
        return it
    }

    private lazy var items = [
        item("Nébula Mail", .login, ["password": "a", "totp": "JBSWY3DPEHPK3PXP", "url": "https://mail.nebula.example"]),
        item("Banque Horizon", .login, ["password": "b"]),
        item("Carte Horizon Visa", .card, ["number": "4111111111111111"]),
        item("Ciné+ Streaming", .login, ["password": "c"]),
    ]

    private func ask(_ q: String) -> SukiAsk { SukiAsk.understand(q, items: items) }

    func testFindsTheRightItem() {
        XCTAssertEqual(ask("code nebula"), .code("Nébula Mail"))
        XCTAssertEqual(ask("Donne-moi le code de Nébula Mail, s'il te plaît"), .code("Nébula Mail"))
        XCTAssertEqual(ask("mes codes"), .code("Nébula Mail"))
        XCTAssertEqual(ask("mot de passe banque horizon"), .password("Banque Horizon"))
        XCTAssertEqual(ask("cine"), .password("Ciné+ Streaming"))
        XCTAssertEqual(ask("code banque"), .noCode("Banque Horizon"))
        XCTAssertEqual(ask("visa"), .item("Carte Horizon Visa"))
        XCTAssertEqual(ask("horizon"), .several(["Banque Horizon", "Carte Horizon Visa"]))
    }

    /// Jamais un autre élément que celui demandé.
    func testNeverGuessesAnotherItem() {
        XCTAssertEqual(ask("mot de passe banque populaire"), .nothing)
        XCTAssertEqual(ask("code netflix"), .nothing)
        XCTAssertEqual(ask("changer le mot de passe de netflix"), .nothing)
        XCTAssertEqual(ask("bonjour"), .nothing)
        XCTAssertEqual(ask(""), .nothing)
    }

    func testActions() {
        XCTAssertEqual(ask("Ajoute une carte"), .create(.card))
        XCTAssertEqual(ask("nouvelle carte d'identité"), .create(.identity))
        XCTAssertEqual(ask("ajoute le Wi-Fi"), .create(.wifi))
        XCTAssertEqual(ask("nouvel identifiant"), .create(.login))
        XCTAssertEqual(ask("Qu’est-ce qui expire bientôt ?"), .expiring)
        XCTAssertEqual(ask("Un mot de passe solide"), .generate)
        XCTAssertEqual(ask("nouveau mot de passe"), .generate)
        XCTAssertEqual(ask("change mes mots de passe faibles"), .change(nil))
        XCTAssertEqual(ask("changer le mot de passe de Ciné+"), .change("Ciné+ Streaming"))
        XCTAssertEqual(ask("verrouille"), .lock)
    }

    func testDeletedItemsStayHidden() {
        items[1].json["deletedAt"] = .number(1)
        XCTAssertEqual(ask("banque horizon"), .nothing)
    }
}
