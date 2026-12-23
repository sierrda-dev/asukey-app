import XCTest
@testable import CoffreKit

/// Logos des sites : mêmes règles que sous Windows (sites interrogés, adresses publiques, choix de l'icône).
final class SiteIconsTests: XCTestCase {
    func testPublicHosts() {
        for h in ["github.com", "www.laposte.fr", "xn--caf-dma.fr", "a-b.co.uk", "1password.com"] { XCTAssertTrue(SiteIcons.isPublicHost(h), h) }
        for h in ["", "localhost", "192.168.1.1", "::1", "nas.local", "box.lan", "mail.nebula.example", "a..fr", "-a.fr", "a b.fr", "a.fr/x"] {
            XCTAssertFalse(SiteIcons.isPublicHost(h), h)
        }
    }

    func testPublicAddresses() {
        XCTAssertTrue(SiteIcons.isPublicAddress([140, 82, 121, 4]))
        XCTAssertTrue(SiteIcons.isPublicAddress([172, 32, 0, 1]))
        for b: [UInt8] in [[127, 0, 0, 1], [10, 1, 2, 3], [192, 168, 1, 1], [172, 16, 0, 1], [100, 64, 0, 1], [169, 254, 1, 1], [224, 0, 0, 1], [0, 0, 0, 0], []] {
            XCTAssertFalse(SiteIcons.isPublicAddress(b), "\(b)")
        }
        let zeros = [UInt8](repeating: 0, count: 10)
        XCTAssertTrue(SiteIcons.isPublicAddress([0x26, 0x06] + [UInt8](repeating: 1, count: 14)))
        XCTAssertTrue(SiteIcons.isPublicAddress(zeros + [0xFF, 0xFF, 140, 82, 121, 4]))
        XCTAssertFalse(SiteIcons.isPublicAddress(zeros + [0xFF, 0xFF, 192, 168, 1, 1]))
        XCTAssertFalse(SiteIcons.isPublicAddress(zeros + [0, 0, 0, 0, 0, 1]))
        XCTAssertFalse(SiteIcons.isPublicAddress([0xFD] + [UInt8](repeating: 1, count: 15)))
        XCTAssertFalse(SiteIcons.isPublicAddress([0xFE, 0x80] + [UInt8](repeating: 1, count: 14)))
        XCTAssertFalse(SiteIcons.resolvesToPublicAddress("localhost"))
    }

    func testParseIcons() {
        let html = """
        <link rel="stylesheet" href="/a.css"><link rel="icon" href="/petit.png" sizes="16x16 32x32">
        <link rel='apple-touch-icon' href='touch.png?a=1&amp;b=2'><LINK REL=icon HREF=//cdn.site.fr/grand.png SIZES=192x192>
        <link rel="icon" type="image/svg+xml" href="/logo.svg"><link rel="mask-icon" href="/m.png">
        <link rel="icon" href="http://site.fr/clair.png"><link rel="icon" href="data:image/png;base64,AAAA">
        """
        XCTAssertEqual(SiteIcons.parseIcons(html, page: URL(string: "https://site.fr/fr/")!).map(\.absoluteString),
                       ["https://cdn.site.fr/grand.png", "https://site.fr/fr/touch.png?a=1&b=2", "https://site.fr/petit.png"])
    }

    func testCacheNameHidesTheSite() {
        let name = SiteIcons.cacheName("github.com")
        XCTAssertEqual(name.count, 32)
        XCTAssertFalse(name.contains("github"))
        XCTAssertNotEqual(name, SiteIcons.cacheName("gitlab.com"))
    }
}
