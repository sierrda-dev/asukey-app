import XCTest
@testable import CoffreKit

/// Accueil et ordre de la liste (1.0.1) : mêmes règles que Windows (HomeLayoutTests, ItemSortTests).
final class HomeLayoutTests: XCTestCase {
    private func item(_ id: String, _ title: String, fav: Bool = false, created: Double = 1, updated: Double = 1, archived: Bool = false) -> Item {
        Item(json: .object(["id": .string(id), "vaultId": .string("v"), "category": .string("login"), "title": .string(title), "fav": .bool(fav),
                            "archived": .bool(archived), "created": .number(created), "updated": .number(updated), "fields": .object([:]), "custom": .array([])]))
    }

    func testViewedKeepsOrderAndLimits() {
        var home = HomeLayout()
        for id in ["a", "b", "a"] { home.viewed(id) }
        XCTAssertEqual(home.recentItems, ["a", "b"])
        XCTAssertEqual(home.usage, ["a": 2, "b": 1])
        let all = [item("a", "A"), item("b", "B")]
        XCTAssertEqual(home.items(.recent, all, most: 6).map(\.id), ["a", "b"])
        XCTAssertEqual(home.items(.frequent, all, most: 6).map(\.id), ["a"], "ouvert au moins deux fois")
        for n in 0..<400 { home.viewed("x\(n)") }
        XCTAssertEqual(home.recentItems.count, 200)
        XCTAssertLessThanOrEqual(home.usage.count, 300)
        XCTAssertEqual(home.usage["a"], 2, "le plus utilisé reste")
        home.forgetViewed()
        XCTAssertTrue(home.recentItems.isEmpty && home.usage.isEmpty)
    }

    func testFavoritesKeepManualOrder() {
        var home = HomeLayout()
        let all = [item("1", "Zoé", fav: true), item("2", "Alpha", fav: true), item("3", "Midi", fav: true), item("4", "Autre"), item("5", "Rangé", fav: true, archived: true)]
        XCTAssertEqual(home.items(.favorites, all, most: 6).map(\.id), ["2", "3", "1"])
        home.arrangeFavorites(all, ["1", "2", "3"])
        XCTAssertEqual(home.items(.favorites, all, most: 6).map(\.id), ["1", "2", "3"])
        XCTAssertEqual(home.items(.favorites, all, most: 2).count, 2)
    }

    func testArrangeLeavesHiddenKeysInPlace() {
        var list = ["a", "caché", "b", "c"]
        HomeLayout.arrange(&list, ["c", "a", "b"])
        XCTAssertEqual(list, ["c", "caché", "a", "b"])
        XCTAssertFalse(HomeLayout.move(&list, "c", by: -1))
        XCTAssertTrue(HomeLayout.move(&list, "c", by: 1))
        XCTAssertEqual(list, ["caché", "c", "a", "b"])
    }

    func testPins() {
        var home = HomeLayout(), it = item("1", "Site")
        it.setField("password", "secret")
        let extra = CustomField(label: "", value: "123", type: "text")
        it.custom = [extra]
        for key in ["password", extra.id, "username"] { HomeLayout.flip(&home.pins, HomeLayout.pin("1", key)) }
        let pins = home.pinned([it])
        XCTAssertEqual(pins.map(\.field), ["password", extra.id], "un champ vide n'est pas affiché")
        XCTAssertEqual(pins.map(\.secret), [true, false])
        XCTAssertEqual(pins[1].label, "champ")
        HomeLayout.flip(&home.pins, pins[0].id)
        XCTAssertFalse(home.isPinned(pins[0].id))
    }

    func testReadsDamagedSettings() throws {
        let text = #"{"order":["created","inconnue","pinned","created"],"pins":["a|b","abc","a|b"],"usage":3}"#
        let home = try JSONDecoder().decode(HomeLayout.self, from: Data(text.utf8))
        XCTAssertEqual(home.order, [.created, .pinned, .favorites, .recent, .frequent])
        XCTAssertEqual(home.hidden, [.created])
        XCTAssertEqual(home.pins, ["a|b"])
        XCTAssertTrue(home.usage.isEmpty)
        XCTAssertEqual(try JSONDecoder().decode(HomeLayout.self, from: JSONEncoder().encode(home)), home)
    }

    func testSortsBothWays() {
        var home = HomeLayout()
        for id in ["2", "3", "3"] { home.viewed(id) }
        let all = [item("1", "Citron", created: 3, updated: 1), item("2", "abricot", created: 1, updated: 5), item("3", "Banane", created: 2, updated: 5), item("4", "Ananas", created: 0, updated: 0)]
        func ids(_ sort: ItemSort, _ reverse: Bool = false) -> [String] { sort.apply(all, reverse: reverse, seen: home).map(\.id) }
        XCTAssertEqual(ids(.title), ["2", "4", "3", "1"])
        XCTAssertEqual(ids(.title, true), ["1", "3", "4", "2"])
        XCTAssertEqual(ids(.created), ["1", "3", "2", "4"])
        XCTAssertEqual(ids(.updated), ["2", "3", "1", "4"])
        XCTAssertEqual(ids(.updated, true), ["4", "1", "2", "3"], "à date égale, toujours par titre")
        XCTAssertEqual(ids(.frequent), ["3", "2", "4", "1"])
        XCTAssertEqual(ids(.frequent, true), ["2", "3", "4", "1"], "jamais ouverts à la fin, dans les deux sens")
        XCTAssertEqual(ids(.recent), ["3", "2", "4", "1"])
        XCTAssertEqual(ItemSort.recent.opened(home), ["2", "3"])
    }
}
