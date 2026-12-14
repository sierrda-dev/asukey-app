import XCTest
@testable import CoffreKit

/// 0.1.5.2 : gestion du partage, clé de récupération, imports — formats vérifiés contre la version Windows.
final class ManagementTests: XCTestCase {
    private func json(_ name: String) throws -> JSON {
        try JSON.parse(Data(contentsOf: Bundle.module.url(forResource: name, withExtension: nil, subdirectory: "Fixtures")!))
    }

    func testShareCodeFromWindows() throws {
        let x = try json("windows-extra.json")
        let member = ShareIdentity(try json("share.json")["member"])!
        let p = try ShareCrypto.parseShareCode("Mon code : " + x["bobCode"]!.string! + "  ")
        XCTAssertEqual(p.id, member.id)
        XCTAssertEqual(p.fingerprint, x["bobFingerprint"]!.string!)
        // Mon propre code se relit à l'identique.
        XCTAssertEqual(try ShareCrypto.parseShareCode(ShareCrypto.shareCode(member)).id, member.id)
        XCTAssertThrowsError(try ShareCrypto.parseShareCode("COFFRE1-abc"))
    }

    func testRecoveryFromWindows() throws {
        let x = try json("windows-extra.json")
        let dek = try Vault.unwrapRecovery(x["recovery"]!, code: x["recoveryCode"]!.string!.lowercased())
        XCTAssertEqual(Bytes.base64(dek), x["dek"]!.string!)
        XCTAssertThrowsError(try Vault.unwrapRecovery(x["recovery"]!, code: "AAAAA-AAAAA-AAAAA-AAAAA-AAAAA"))
    }

    func testCreateInviteRemove() throws {
        let owner = ShareIdentity(ShareCrypto.newIdentity(name: "Mac"))!
        let member = ShareIdentity(try json("share.json")["member"])!
        var st = try ShareCrypto.newSharedVault(owner, vaultId: "v1", payload: .object(["items": .array([.object(["id": .string("a"), "title": .string("x"), "updated": .number(1)])])]))
        let p = try ShareCrypto.parseShareCode(ShareCrypto.shareCode(member))
        try ShareCrypto.changeMembers(&st, me: owner) { $0 + [.object(["id": .string(p.id), "name": .string(p.name), "xpub": .string(p.xpub), "spub": .string(p.spub), "role": .string("viewer")])] }
        let file = try ShareCrypto.encode(st, me: owner)
        let seen = try ShareCrypto.decode(file, me: member)
        XCTAssertEqual(seen.role, "viewer")
        XCTAssertEqual(seen.rev, 2)
        XCTAssertEqual(seen.payload["items"]?.array?.count, 1)
        XCTAssertThrowsError(try ShareCrypto.encode(seen, me: member)) // lecteur : lecture seule
        // Retrait : nouvelle clé, le membre n'y a plus accès.
        let oldKey = st.key
        try ShareCrypto.changeMembers(&st, me: owner) { $0.filter { $0["id"]?.string != p.id } }
        XCTAssertNotEqual(st.key, oldKey)
        XCTAssertThrowsError(try ShareCrypto.decode(try ShareCrypto.encode(st, me: owner), me: member)) { XCTAssertEqual(($0 as? ShareError)?.code, "REVOKED") }
        // Seul le propriétaire gère les membres.
        XCTAssertThrowsError(try ShareCrypto.changeMembers(&st, me: member) { $0 })
    }

    func testCSVImport() throws {
        let r = try Importers.csv("name,url,username,password,note\n\"Site, avec virgule\",https://exemple.fr,moi,\"p\"\"w\",\"ligne 1\nligne 2\"\n,https://autre.fr,toi,x,\n")
        XCTAssertEqual(r.items.count, 2)
        XCTAssertEqual(r.items[0]["title"]?.string, "Site, avec virgule")
        XCTAssertEqual(r.items[0]["fields"]?["password"]?.string, "p\"w")
        XCTAssertEqual(r.items[0]["notes"]?.string, "ligne 1\nligne 2")
        XCTAssertEqual(r.items[1]["title"]?.string, "autre.fr")
        XCTAssertEqual(Importers.parseCSV("a;b;c\n1;2;3").first, ["a", "b", "c"])
    }
}
