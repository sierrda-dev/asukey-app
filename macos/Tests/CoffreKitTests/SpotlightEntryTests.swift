import XCTest
@testable import CoffreKit

/// Ce qui est confié à Spotlight, Raccourcis et Siri.
final class SpotlightEntryTests: XCTestCase {
    private func item(_ title: String, _ category: CoffreKit.Category = .login, _ fields: [String: String] = [:]) -> Item {
        var it = Item.new(category: category, vaultId: "v", by: "")
        it.title = title
        it.json["id"] = .string(title.isEmpty ? "vide" : title)
        for (key, value) in fields { it.setField(key, value) }
        return it
    }

    func testNothingButTitleAndSiteLeavesTheVault() throws {
        for category in CoffreKit.Category.allCases {
            var it = item("Fiche", category)
            for f in category.fields where f.key != "url" { it.setField(f.key, "PRIVE-\(f.key)") }
            it.setField("url", "https://moi:PRIVE@site.example/compte?jeton=PRIVE")
            it.notes = "PRIVE"
            it.tags = ["PRIVE"]
            it.custom = [CustomField(label: "PRIVE", value: "PRIVE", type: "text")]
            let sent = String(decoding: try JSONEncoder().encode(SpotlightEntry(it)), as: UTF8.self)
            XCTAssertFalse(sent.contains("PRIVE"), "\(category) : \(sent)")
        }
    }

    func testOnlyActiveItems() {
        var archived = item("Archivé"); archived.json["archived"] = .bool(true)
        var trashed = item("Jeté"); trashed.json["deletedAt"] = .number(1)
        XCTAssertEqual(SpotlightEntry.list([item("b"), archived, trashed, item("A")]).map(\.title), ["A", "b"])
        XCTAssertEqual(SpotlightEntry(item("", .card)).title, "Carte bancaire")
    }

    func testFind() {
        let list = SpotlightEntry.list([
            item("Compte Netflix"), item("Netflix", .login, ["url": "https://www.netflix.com"]), item("Ciné+"), item("Vidéo", .login, ["url": "https://netflix.com"]),
        ])
        XCTAssertEqual(SpotlightEntry.find("netflix", in: list).map(\.title), ["Netflix", "Compte Netflix", "Vidéo"])
        XCTAssertEqual(SpotlightEntry.find("cine", in: list).map(\.title), ["Ciné+"])
        XCTAssertEqual(SpotlightEntry.find("  ", in: list), [])
    }

    func testChanges() {
        let old = SpotlightEntry.list([item("a"), item("b"), item("c")])
        var renamed = item("b"); renamed.title = "b2"
        let diff = SpotlightEntry.changes(from: old, to: SpotlightEntry.list([item("a"), renamed, item("d")]))
        XCTAssertEqual(diff.removed, ["c"])
        XCTAssertEqual(diff.updated.map(\.title), ["b2", "d"])
        XCTAssertTrue(SpotlightEntry.changes(from: old, to: old).updated.isEmpty)
    }
}
