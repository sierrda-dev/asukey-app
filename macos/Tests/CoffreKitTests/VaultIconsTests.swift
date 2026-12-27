import AppKit
import XCTest
@testable import CoffreKit

/// Icônes des coffres : clés stables et partagées avec Windows, toutes dessinables.
final class VaultIconsTests: XCTestCase {
    func testKeysAreUniqueAndKeepTheOnesFromWindows() {
        XCTAssertEqual(Set(Vault.vaultIcons).count, Vault.vaultIcons.count)
        XCTAssertEqual(Vault.vaultIcons.count, 60)
        let windows = ["lock", "briefcase", "home", "people", "heart", "card", "code", "game", "plane", "school", "star", "shield"]
        XCTAssertTrue(Set(windows).isSubset(of: Set(Vault.vaultIcons)))
    }

    func testEverySymbolExists() {
        for icon in Vault.vaultIconGroups.flatMap(\.icons) {
            XCTAssertNotNil(NSImage(systemSymbolName: icon.symbol, accessibilityDescription: nil), icon.symbol)
        }
        XCTAssertEqual(Vault.vaultSymbol("inconnue"), "lock.fill")
    }
}
