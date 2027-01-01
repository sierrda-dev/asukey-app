import CoffreKit
import AppKit

/// Kit d'urgence : PDF A4 d'une page à imprimer (même contenu que la version Windows), avec la clé de récupération,
/// une case pour écrire le mot de passe maître et, si le coffre en utilise une, la clé secrète.
enum EmergencyKitPDF {
    private static let blue = NSColor(srgbRed: 0.10, green: 0.43, blue: 0.96, alpha: 1)

    static func make(owner: String, vaultPath: String, recoveryCode: String, secretKey: String?) throws -> Data {
        let data = NSMutableData()
        var box = CGRect(x: 0, y: 0, width: 595, height: 842)
        guard let consumer = CGDataConsumer(data: data as CFMutableData), let ctx = CGContext(consumer: consumer, mediaBox: &box, nil) else {
            throw NSError(domain: "asukey", code: 1, userInfo: [NSLocalizedDescriptionKey: L("Impossible de créer le PDF")])
        }
        ctx.beginPDFPage(nil)
        // Repère de haut en bas, comme une page.
        ctx.translateBy(x: 0, y: 842)
        ctx.scaleBy(x: 1, y: -1)
        let previous = NSGraphicsContext.current
        NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: true)
        defer { NSGraphicsContext.current = previous }

        func fill(_ r: CGRect, _ c: NSColor) { c.setFill(); NSBezierPath(rect: r).fill() }
        func stroke(_ r: CGRect, _ c: NSColor) { c.setStroke(); let p = NSBezierPath(roundedRect: r, xRadius: 6, yRadius: 6); p.lineWidth = 0.8; p.stroke() }
        @discardableResult
        func text(_ s: String, _ x: CGFloat, _ y: CGFloat, width: CGFloat = 499, font: NSFont, color: NSColor = .black) -> CGFloat {
            let p = NSMutableParagraphStyle(); p.lineBreakMode = .byWordWrapping
            let a = NSAttributedString(string: s, attributes: [.font: font, .foregroundColor: color, .paragraphStyle: p])
            let h = ceil(a.boundingRect(with: CGSize(width: width, height: 1000), options: [.usesLineFragmentOrigin, .usesFontLeading]).height)
            a.draw(with: CGRect(x: x, y: y, width: width, height: h), options: [.usesLineFragmentOrigin, .usesFontLeading])
            return h
        }

        let regular = NSFont(name: "Helvetica", size: 11) ?? .systemFont(ofSize: 11)
        let bold = NSFont(name: "Helvetica-Bold", size: 12) ?? .boldSystemFont(ofSize: 12)
        let mono = NSFont(name: "Courier", size: 10) ?? .monospacedSystemFont(ofSize: 10, weight: .regular)
        let monoBold = NSFont(name: "Courier-Bold", size: 20) ?? .monospacedSystemFont(ofSize: 20, weight: .bold)

        // Bandeau
        fill(CGRect(x: 0, y: 0, width: 595, height: 80), blue)
        text(L("Kit d'urgence asukey"), 48, 18, font: NSFont(name: "Helvetica-Bold", size: 24) ?? .boldSystemFont(ofSize: 24), color: .white)
        let df = DateFormatter(); df.locale = Lang.locale; df.dateFormat = L("d MMMM yyyy")
        text(owner.isEmpty ? L("Créé le \(df.string(from: Date()))") : L("Créé le \(df.string(from: Date())) pour \(owner)"), 48, 52, font: regular, color: .white)

        var y: CGFloat = 104
        y += text(L("Ce document te permet de retrouver l'accès à ton coffre si tu oublies ton mot de passe maître ou si ton ordinateur est perdu. Imprime-le, puis range-le en lieu sûr : coffre-fort, chez un proche de confiance ou un notaire. Ne le prends pas en photo et ne l'enregistre pas en clair sur un ordinateur."), 48, y, font: regular) + 18

        func section(_ title: String, height: CGFloat, _ body: (CGFloat) -> Void) {
            stroke(CGRect(x: 48, y: y, width: 499, height: height), NSColor(white: 0.75, alpha: 1))
            text(title, 62, y + 10, width: 470, font: bold)
            body(y + 30)
            y += height + 12
        }
        section(L("1. Emplacement du fichier du coffre"), height: 64) { t in text(vaultPath, 62, t, width: 470, font: mono) }
        section(L("2. Mot de passe maître (à écrire à la main)"), height: 70) { t in
            NSColor(white: 0.6, alpha: 1).setStroke()
            let p = NSBezierPath(); p.move(to: CGPoint(x: 62, y: t + 26)); p.line(to: CGPoint(x: 533, y: t + 26)); p.lineWidth = 0.6; p.stroke()
        }
        section(L("3. Clé de récupération"), height: 70) { t in text(recoveryCode, 62, t + 4, width: 470, font: monoBold, color: blue) }
        if let secretKey {
            section(L("4. Clé secrète (avec le mot de passe, sur un nouvel appareil)"), height: 60) { t in
                text(secretKey, 62, t + 2, width: 470, font: NSFont(name: "Courier-Bold", size: 14) ?? monoBold, color: blue)
            }
        }

        y += 4
        y += text(L("Comment l'utiliser"), 48, y, font: bold) + 6
        var steps = [
            L("Installe asukey et choisis le fichier du coffre (sauvegarde ou copie synchronisée)."),
            L("Là où asukey demande le mot de passe maître, choisis « Mot de passe oublié ? », puis saisis la clé de récupération."),
            L("Choisis un nouveau mot de passe maître. La clé de récupération reste valable ensuite."),
        ]
        if secretKey != nil { steps.append(L("Sur un nouvel ordinateur, asukey demande aussi la clé secrète : saisis-la une fois, elle est ensuite mémorisée sur cet appareil.")) }
        for (i, s) in steps.enumerated() { y += text("\(i + 1).  \(s)", 48, y, font: regular) + 4 }

        y += 10
        fill(CGRect(x: 48, y: y, width: 499, height: 56), NSColor(srgbRed: 1.0, green: 0.95, blue: 0.85, alpha: 1))
        text(L("Attention : toute personne qui possède cette clé et une copie du fichier du coffre peut l'ouvrir. Si ce document est perdu ou compromis, crée un nouveau kit dans asukey (Réglages › Sécurité) : l'ancienne clé cessera de fonctionner."),
             56, y + 8, width: 483, font: NSFont(name: "Helvetica", size: 10) ?? .systemFont(ofSize: 10), color: NSColor(srgbRed: 0.45, green: 0.30, blue: 0, alpha: 1))
        text(L("asukey — chiffrement AES-256-GCM, Argon2id. Ce document ne contient aucun mot de passe enregistré."), 48, 806,
             font: NSFont(name: "Helvetica", size: 9) ?? .systemFont(ofSize: 9), color: NSColor(white: 0.45, alpha: 1))

        ctx.endPDFPage()
        ctx.closePDF()
        return data as Data
    }
}
