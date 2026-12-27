import XCTest
@testable import CoffreKit

/// Changer un mot de passe pas à pas : l'ancien reste dans la fiche jusqu'à la confirmation (comme V042Tests sous Windows).
final class PasswordChangeTests: XCTestCase {
    private let next = "Q7#vLm2!pR9$wXz4@kT8"
    private let shared = "Meme-mot-de-passe-77!"

    private func makeVault() async throws -> (Vault, URL, URL) {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let url = dir.appendingPathComponent("Coffre.vault")
        return (try await Vault.create(url: url, password: "motdepasse-test"), url, dir)
    }

    private func login(_ vault: Vault, _ title: String, _ password: String) throws -> String {
        var it = Item.new(category: .login, vaultId: vault.defaultVaultId, by: "Test")
        it.title = title
        it.setField("url", "https://\(title).example")
        it.setField("password", password)
        try vault.upsert(it)
        return it.id
    }

    func testPendingPasswordWaitsForConfirmation() async throws {
        let (vault, url, dir) = try await makeVault()
        defer { try? FileManager.default.removeItem(at: dir) }
        let id = try login(vault, "mail", shared)
        try vault.setPendingPassword(id, next)
        XCTAssertEqual(vault.item(id)?.field("password"), shared)

        let again = try await Vault.open(url: url, password: "motdepasse-test")
        XCTAssertEqual(again.item(id)?.pendingPassword, next)
        try again.confirmPendingPassword(id)
        let it = try XCTUnwrap(again.item(id))
        XCTAssertEqual(it.field("password"), next)
        XCTAssertNil(it.pendingPassword)
        XCTAssertEqual(it.json["history"]?.array?.last?["v"]?.string, shared)
        XCTAssertFalse((it.json["versions"]?.array ?? []).contains { $0["item"]?["pending"] != nil })
    }

    func testPendingPasswordIsDroppedWhenChangedElsewhere() async throws {
        let (vault, _, dir) = try await makeVault()
        defer { try? FileManager.default.removeItem(at: dir) }
        let id = try login(vault, "mail", shared)
        try vault.setPendingPassword(id, next)
        try vault.setPendingPassword(id, nil)
        XCTAssertNil(vault.item(id)?.pendingPassword)
        try vault.setPendingPassword(id, next)
        var it = try XCTUnwrap(vault.item(id))
        it.notes = "note"
        try vault.upsert(it)
        XCTAssertEqual(vault.item(id)?.pendingPassword, next)
        it = try XCTUnwrap(vault.item(id))
        it.setField("password", "Change-ailleurs-42!xyz")
        try vault.upsert(it)
        XCTAssertNil(vault.item(id)?.pendingPassword)
    }

    func testFlowOrderResumeAndTwins() async throws {
        let (vault, _, dir) = try await makeVault()
        defer { try? FileManager.default.removeItem(at: dir) }
        let weak = try login(vault, "forum", "azerty")
        let a = try login(vault, "mail", shared)
        let b = try login(vault, "banque", shared)
        var n = 0
        let generate: () -> String = { n += 1; return "Nouveau-\(n)-Kp9#vLm2!pR9" }

        var flow = PasswordChangeFlow(report: Sentinel.analyse(vault.items)) { _ in true }
        flow.settle(report: Sentinel.analyse(vault.items), items: vault.items, generate: generate)
        XCTAssertEqual(flow.steps.map(\.kind), ["reused", "reused", "weak"])
        let first = try XCTUnwrap(flow.step?.id)
        let twin = first == a ? b : a
        XCTAssertEqual(flow.stage(try XCTUnwrap(vault.item(first)), hasSite: true), .copy)

        try vault.setPendingPassword(first, flow.proposed)
        XCTAssertEqual(flow.stage(try XCTUnwrap(vault.item(first)), hasSite: true), .site)
        XCTAssertEqual(flow.stage(try XCTUnwrap(vault.item(first)), hasSite: false), .confirm)
        flow.siteOpened = true
        XCTAssertEqual(flow.stage(try XCTUnwrap(vault.item(first)), hasSite: true), .confirm)

        // Repris plus tard : le même mot de passe, à l'étape de confirmation.
        let kept = flow.proposed
        var resumed = PasswordChangeFlow(report: Sentinel.analyse(vault.items)) { _ in true }
        resumed.settle(report: Sentinel.analyse(vault.items), items: vault.items, generate: generate)
        XCTAssertEqual(resumed.step?.id, first)
        XCTAssertEqual(resumed.proposed, kept)
        XCTAssertEqual(resumed.stage(try XCTUnwrap(vault.item(first)), hasSite: true), .confirm)

        // Confirmé : le jumeau n'est plus réutilisé, on passe au mot de passe faible.
        try vault.confirmPendingPassword(first)
        resumed.confirmed()
        resumed.settle(report: Sentinel.analyse(vault.items), items: vault.items, generate: generate)
        XCTAssertEqual(resumed.step?.id, weak)
        XCTAssertEqual(resumed.changed, 1)
        XCTAssertEqual(PasswordChangeFlow.inOrder(Sentinel.analyse(vault.items)), "Comptes en ordre : 2 sur 3.")

        // Un élément sans alerte, demandé par la personne, est proposé quand même.
        var asked = PasswordChangeFlow(report: Sentinel.analyse(vault.items), startingWith: vault.item(twin)) { _ in true }
        asked.settle(report: Sentinel.analyse(vault.items), items: vault.items, generate: generate)
        XCTAssertEqual(asked.step, PasswordChangeFlow.Step(id: twin, kind: ""))

        // Confirmé ailleurs (pilule de Suki, autre appareil) : le parcours avance sans le reproposer.
        try vault.setPendingPassword(twin, asked.proposed)
        asked.settle(report: Sentinel.analyse(vault.items), items: vault.items, generate: generate)
        XCTAssertEqual(asked.step?.id, twin)
        try vault.confirmPendingPassword(twin)
        asked.settle(report: Sentinel.analyse(vault.items), items: vault.items, generate: generate)
        XCTAssertEqual(asked.changed, 1)
        XCTAssertEqual(asked.step?.id, weak)
    }
}
