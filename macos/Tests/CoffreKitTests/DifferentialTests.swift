import XCTest
@testable import CoffreKit

/// 0.1.6.1 : BLAKE2b et Argon2id du Mac comparés à hash-wasm sur des entrées aléatoires (mêmes vecteurs que les
/// tests Windows, produits par tools/vectors/gen-differential.js). Lancer : swift test (dans le dossier macos).
final class DifferentialTests: XCTestCase {
    private func vectors() throws -> [String: Any] {
        let url = try XCTUnwrap(Bundle.module.url(forResource: "differential.json", withExtension: nil, subdirectory: "Fixtures"))
        return try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    private func bytes(_ hex: String) -> [UInt8] {
        var out: [UInt8] = []
        out.reserveCapacity(hex.count / 2)
        var index = hex.startIndex
        while index < hex.endIndex {
            let next = hex.index(index, offsetBy: 2)
            out.append(UInt8(hex[index..<next], radix: 16)!)
            index = next
        }
        return out
    }

    func testBlake2bMatchesReference() throws {
        let cases = try XCTUnwrap(vectors()["blake2b"] as? [[String: Any]])
        XCTAssertGreaterThan(cases.count, 100)
        for c in cases {
            let msg = bytes(c["msg"] as! String)
            let len = c["len"] as! Int
            XCTAssertEqual(Bytes.hex(Blake2b.hash(len, msg)), c["out"] as! String, "BLAKE2b \(msg.count) octets → \(len)")
        }
    }

    func testArgon2idMatchesReference() throws {
        let cases = try XCTUnwrap(vectors()["argon2id"] as? [[String: Any]])
        XCTAssertGreaterThan(cases.count, 10)
        for c in cases {
            let m = c["m"] as! Int, it = c["it"] as! Int, p = c["p"] as! Int, len = c["len"] as! Int
            let tag = Argon2.hashId(password: bytes(c["pw"] as! String), salt: bytes(c["salt"] as! String), memoryKiB: m, iterations: it, parallelism: p, tagLength: len)
            XCTAssertEqual(Bytes.hex(tag), c["tag"] as! String, "Argon2id m=\(m) t=\(it) p=\(p) len=\(len)")
        }
    }
}
