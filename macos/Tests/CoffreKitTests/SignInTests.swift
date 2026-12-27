import XCTest
@testable import CoffreKit

/// 0.4.1 sur Mac : sécurité de connexion (« Parcours »), page « changer le mot de passe », recherche sans accents.
final class SignInTests: XCTestCase {
    private func login(_ fields: [String: String], passkeys: Int = 0, custom: [CustomField] = []) -> Item {
        var it = Item.new(category: .login, vaultId: "v", by: "test")
        it.title = "Élève"
        for (k, v) in fields { it.setField(k, v) }
        it.custom = custom
        if passkeys > 0 { it.json["passkeys"] = .array((0..<passkeys).map { _ in .object(["rpId": .string("github.com")]) }) }
        return it
    }

    func testLevels() {
        let simple = SignInSecurity(login(["password": "x", "url": "https://github.com"]))!
        XCTAssertEqual(simple.level, .simple)
        XCTAssertTrue(simple.twoFactorPossible)
        XCTAssertEqual(simple.offer(ignored: []), .twoFactor)
        XCTAssertEqual(simple.offer(ignored: ["twofa"]), .nothing)

        let tfa = SignInSecurity(login(["password": "x", "totp": "JBSWY3DPEHPK3PXP"]))!
        XCTAssertEqual(tfa.level, .reinforced)
        XCTAssertEqual(tfa.offer(ignored: []), .nothing)

        let customTotp = SignInSecurity(login(["password": "x"], custom: [CustomField(label: "otp", value: "JBSWY3DPEHPK3PXP", type: "totp")]))!
        XCTAssertTrue(customTotp.hasTwoFactor)

        XCTAssertEqual(SignInSecurity(login(["url": "github.com"], passkeys: 1))?.level, .maximal)
        // Ni mot de passe ni clé d'accès : pas de bloc.
        XCTAssertNil(SignInSecurity(login(["username": "camille"])))
        // Site inconnu : rien à proposer.
        XCTAssertEqual(SignInSecurity(login(["password": "x", "url": "exemple-inconnu.test"]))?.offer(ignored: []), SignInSecurity.Offer.nothing)
        XCTAssertNil(SignInSecurity(Item.new(category: .note, vaultId: "v", by: "test")))
    }

    func testPasskeyOfferedFirst() {
        let google = SignInSecurity(login(["password": "x", "url": "https://accounts.google.com"]))!
        XCTAssertEqual(google.offer(ignored: [], passkeyFirst: true), .passkey)
        XCTAssertEqual(google.offer(ignored: ["passkey"], passkeyFirst: true), .twoFactor)
        XCTAssertEqual(google.offer(ignored: []), .twoFactor)
        let done = SignInSecurity(login(["password": "x", "url": "https://accounts.google.com"], passkeys: 1))!
        XCTAssertEqual(done.offer(ignored: [], passkeyFirst: true), .nothing)
    }

    /// Tout site que la Sentinelle signale pour la 2FA a aussi son « + » sur la fiche.
    func testTwoFactorMatchesSentinel() {
        let snap = login(["password": "x", "url": "https://accounts.snapchat.com"])
        XCTAssertEqual(Sentinel.analyse([snap]).twoFactor.count, 1)
        XCTAssertEqual(SignInSecurity(snap)?.offer(ignored: [], passkeyFirst: true), .twoFactor)
    }

    func testDuplicate() {
        var item = login(["password": "x"], passkeys: 1)
        item.json["versions"] = .array([.object([:])])
        item.json["attachments"] = .array([.object([:])])
        item.json["pending"] = .object(["v": .string("y")])
        item.json["history"] = .array([.object(["v": .string("z")])])
        let copy = item.duplicate(title: "Copie")
        XCTAssertNotEqual(copy.id, item.id)
        XCTAssertEqual(copy.title, "Copie")
        XCTAssertEqual(copy.field("password"), "x")
        XCTAssertTrue(copy.passkeys.isEmpty)
        XCTAssertNil(copy.json["versions"])
        XCTAssertNil(copy.json["attachments"])
        XCTAssertNil(copy.json["pending"])
        XCTAssertEqual(copy.json["history"]?.array?.count, 0)
    }

    func testTwoFactorSitesParents() {
        XCTAssertTrue(TwoFactorSites.known("accounts.google.com"))
        XCTAssertTrue(TwoFactorSites.known("impots.gouv.fr"))
        XCTAssertFalse(TwoFactorSites.known("gouv.fr"))
        XCTAssertFalse(TwoFactorSites.known(""))
    }

    func testChangePasswordKnown() {
        XCTAssertGreaterThan(ChangePasswordPage.knownCount, 100)
        XCTAssertEqual(ChangePasswordPage.knownFor("https://www.23andme.com/login")?.absoluteString, "https://you.23andme.com/user/edit/password/")
        XCTAssertEqual(ChangePasswordPage.knownFor("23andme.com")?.absoluteString, "https://you.23andme.com/user/edit/password/")
        XCTAssertNil(ChangePasswordPage.knownFor("exemple-inconnu.test"))
        XCTAssertFalse(ChangePasswordPage.canOpen(""))
        XCTAssertFalse(ChangePasswordPage.canOpen("ftp://exemple.fr"))
        XCTAssertTrue(ChangePasswordPage.canOpen("exemple.fr"))
    }

    func testSearchWithoutAccents() {
        let it = login(["username": "camille.martin", "url": "https://github.com"])
        XCTAssertTrue(SearchText.matches(it, "eleve"))
        XCTAssertTrue(SearchText.matches(it, "ÉLÈVE github"))
        XCTAssertTrue(SearchText.matches(it, "  "))
        XCTAssertFalse(SearchText.matches(it, "eleve gitlab"))
    }

    func testSearchQueryFilters() {
        let q = SearchText.parse("banque tag:perso cat:identifiant coffre:Famille")
        XCTAssertEqual(q.text, "banque")
        XCTAssertEqual(q.tag, "perso")
        XCTAssertEqual(q.category, .login)
        XCTAssertEqual(q.vault, "Famille")
        XCTAssertTrue(q.hasFilters)

        let catOnly = SearchText.parse("catégorie:note")
        XCTAssertEqual(catOnly.category, .note)
        XCTAssertTrue(catOnly.text.isEmpty)
        XCTAssertEqual(SearchText.parse("cat:carte").category, .card)

        let empty = SearchText.parse("  ")
        XCTAssertTrue(empty.isEmpty)
        XCTAssertFalse(empty.hasFilters)
    }
}
