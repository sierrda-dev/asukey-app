import XCTest
@testable import CoffreKit

/// Coffres partagés : fichier écrit par la version Windows (ShareCrypto.cs), relu et réécrit sur Mac.
final class SharingTests: XCTestCase {
    private func load() throws -> (owner: ShareIdentity, member: ShareIdentity, file: String) {
        let url = Bundle.module.url(forResource: "share.json", withExtension: nil, subdirectory: "Fixtures")!
        let j = try JSON.parse(Data(contentsOf: url))
        return (ShareIdentity(j["owner"])!, ShareIdentity(j["member"])!, j["file"]!.string!)
    }

    func testDecodeWindowsFile() throws {
        let (owner, member, file) = try load()
        for me in [owner, member] {
            let st = try ShareCrypto.decode(file, me: me)
            XCTAssertEqual(st.payload["items"]?.array?.first?["title"]?.string, "Netflix é")
            XCTAssertEqual(st.payload["items"]?.array?.first?["fields"]?["password"]?.string, "pw\n\"1")
            XCTAssertEqual(st.writerName, "Erc")
        }
        XCTAssertEqual(try ShareCrypto.decode(file, me: member).role, "editor")
        XCTAssertEqual(ShareCrypto.vaultId(ofFile: file), "vS")
    }

    func testRejectsTamperingAndStrangers() throws {
        let (owner, _, file) = try load()
        // Contenu modifié : la signature ne correspond plus.
        var j = try JSON.parse(file)
        j["content"]?["writtenAt"] = .number(1)
        XCTAssertThrowsError(try ShareCrypto.decode(j.serialized(), me: owner)) { XCTAssertEqual(($0 as? ShareError)?.code, "INVALID") }
        // Révision plus ancienne que celle déjà vue.
        XCTAssertThrowsError(try ShareCrypto.decode(file, me: owner, pin: .init(rev: 99))) { XCTAssertEqual(($0 as? ShareError)?.code, "ROLLBACK") }
        // Propriétaire inattendu.
        XCTAssertThrowsError(try ShareCrypto.decode(file, me: owner, pin: .init(ownerSpub: "AAAA"))) { XCTAssertEqual(($0 as? ShareError)?.code, "INVALID") }
        XCTAssertThrowsError(try ShareCrypto.decode("{}", me: owner)) { XCTAssertEqual(($0 as? ShareError)?.code, "FORMAT") }
    }

    func testMemberWritesOwnerReads() throws {
        let (owner, member, file) = try load()
        var st = try ShareCrypto.decode(file, me: member)
        var items = st.payload["items"]!.array!
        items[0]["title"] = .string("Modifié sur Mac")
        items[0]["updated"] = .number(Double(Bytes.nowMs()))
        st.payload["items"] = .array(items)
        let written = try ShareCrypto.encode(st, me: member)
        let back = try ShareCrypto.decode(written, me: owner)
        XCTAssertEqual(back.payload["items"]?.array?.first?["title"]?.string, "Modifié sur Mac")
        XCTAssertEqual(back.writerId, member.id)
        // La clé enveloppée pour un membre se déballe aussi après réécriture.
        let wrapped = try ShareCrypto.wrapKey(st.key, xpub: member.xpub, ctx: "a|b|c")
        XCTAssertEqual(try ShareCrypto.unwrapKey(wrapped, xpriv: member.xpriv, ctx: "a|b|c"), st.key)
    }

    func testMergeNewestWinsAndTombs() {
        let a: JSON = .object(["items": .array([.object(["id": .string("x"), "updated": .number(10), "title": .string("A")])]), "tombs": .object([:])])
        let b: JSON = .object(["items": .array([.object(["id": .string("x"), "updated": .number(20), "title": .string("B")]),
                                                .object(["id": .string("y"), "updated": .number(5)])]),
                               "tombs": .object(["y": .number(Double(Bytes.nowMs()))])])
        let m = ShareCrypto.merge(a, b)
        XCTAssertEqual(m["items"]?.array?.count, 1)
        XCTAssertEqual(m["items"]?.array?.first?["title"]?.string, "B")
    }
}
