import CoffreKit
import UIKit

/// Kit d'urgence : PDF A4 d'une page à imprimer (même contenu que les versions Windows et Mac), avec la clé de
/// récupération, une case pour écrire le mot de passe maître et, si le coffre en utilise une, la clé secrète.
enum EmergencyKit {
    private static let blue = UIColor(red: 0.10, green: 0.43, blue: 0.96, alpha: 1)

    static func pdf(owner: String, vaultName: String, recoveryCode: String, secretKey: String?) -> Data {
        let page = CGRect(x: 0, y: 0, width: 595, height: 842)
        return UIGraphicsPDFRenderer(bounds: page).pdfData { ctx in
            ctx.beginPage()
            let cg = ctx.cgContext

            func fill(_ r: CGRect, _ c: UIColor) { c.setFill(); UIRectFill(r) }
            func stroke(_ r: CGRect, _ c: UIColor) {
                c.setStroke()
                let p = UIBezierPath(roundedRect: r, cornerRadius: 6); p.lineWidth = 0.8; p.stroke()
            }
            @discardableResult
            func text(_ s: String, _ x: CGFloat, _ y: CGFloat, width: CGFloat = 499, font: UIFont, color: UIColor = .black) -> CGFloat {
                let p = NSMutableParagraphStyle(); p.lineBreakMode = .byWordWrapping
                let a = NSAttributedString(string: s, attributes: [.font: font, .foregroundColor: color, .paragraphStyle: p])
                let h = ceil(a.boundingRect(with: CGSize(width: width, height: 1000), options: [.usesLineFragmentOrigin, .usesFontLeading], context: nil).height)
                a.draw(with: CGRect(x: x, y: y, width: width, height: h), options: [.usesLineFragmentOrigin, .usesFontLeading], context: nil)
                return h
            }

            let regular = UIFont(name: "Helvetica", size: 11) ?? .systemFont(ofSize: 11)
            let bold = UIFont(name: "Helvetica-Bold", size: 12) ?? .boldSystemFont(ofSize: 12)
            let mono = UIFont(name: "Courier", size: 10) ?? .monospacedSystemFont(ofSize: 10, weight: .regular)
            let monoBold = UIFont(name: "Courier-Bold", size: 20) ?? .monospacedSystemFont(ofSize: 20, weight: .bold)

            fill(CGRect(x: 0, y: 0, width: 595, height: 80), blue)
            text(L("Kit d'urgence asukey"), 48, 18, font: UIFont(name: "Helvetica-Bold", size: 24) ?? .boldSystemFont(ofSize: 24), color: .white)
            let df = DateFormatter(); df.locale = Lang.locale; df.dateFormat = L("d MMMM yyyy")
            text(owner.isEmpty ? L("Créé le \(df.string(from: Date()))") : L("Créé le \(df.string(from: Date())) pour \(owner)"), 48, 52, font: regular, color: .white)

            var y: CGFloat = 104
            y += text(L("Ce document te permet de retrouver l'accès à ton coffre si tu oublies ton mot de passe maître ou si ton appareil est perdu. Imprime-le, puis range-le en lieu sûr : coffre-fort, chez un proche de confiance ou un notaire. Ne le prends pas en photo et ne l'enregistre pas en clair."), 48, y, font: regular) + 18

            func section(_ title: String, height: CGFloat, _ body: (CGFloat) -> Void) {
                stroke(CGRect(x: 48, y: y, width: 499, height: height), UIColor(white: 0.75, alpha: 1))
                text(title, 62, y + 10, width: 470, font: bold)
                body(y + 30)
                y += height + 12
            }
            section(L("1. Fichier du coffre"), height: 64) { t in text(vaultName, 62, t, width: 470, font: mono) }
            section(L("2. Mot de passe maître (à écrire à la main)"), height: 70) { t in
                UIColor(white: 0.6, alpha: 1).setStroke()
                cg.setLineWidth(0.6)
                cg.move(to: CGPoint(x: 62, y: t + 26)); cg.addLine(to: CGPoint(x: 533, y: t + 26)); cg.strokePath()
            }
            section(L("3. Clé de récupération"), height: 70) { t in text(recoveryCode, 62, t + 4, width: 470, font: monoBold, color: blue) }
            if let secretKey {
                section(L("4. Clé secrète (avec le mot de passe, sur un nouvel appareil)"), height: 60) { t in
                    text(secretKey, 62, t + 2, width: 470, font: UIFont(name: "Courier-Bold", size: 14) ?? monoBold, color: blue)
                }
            }

            y += 4
            y += text(L("Comment l'utiliser"), 48, y, font: bold) + 6
            var steps = [
                L("Installe asukey sur un ordinateur (Mac ou Windows) et choisis le fichier du coffre (sauvegarde ou copie synchronisée)."),
                L("Là où asukey demande le mot de passe maître, choisis « Mot de passe oublié ? », puis saisis la clé de récupération."),
                L("Choisis un nouveau mot de passe maître. La clé de récupération reste valable ensuite."),
            ]
            if secretKey != nil { steps.append(L("Sur un nouvel appareil, asukey demande aussi la clé secrète : saisis-la une fois, elle est ensuite mémorisée.")) }
            for (i, s) in steps.enumerated() { y += text("\(i + 1).  \(s)", 48, y, font: regular) + 4 }

            y += 10
            fill(CGRect(x: 48, y: y, width: 499, height: 56), UIColor(red: 1.0, green: 0.95, blue: 0.85, alpha: 1))
            text(L("Attention : toute personne qui possède cette clé et une copie du fichier du coffre peut l'ouvrir. Si ce document est perdu ou compromis, crée un nouveau kit dans asukey (Réglages › Données) : l'ancienne clé cessera de fonctionner."),
                 56, y + 8, width: 483, font: UIFont(name: "Helvetica", size: 10) ?? .systemFont(ofSize: 10), color: UIColor(red: 0.45, green: 0.30, blue: 0, alpha: 1))
            text(L("asukey — chiffrement AES-256-GCM, Argon2id. Ce document ne contient aucun mot de passe enregistré."), 48, 806,
                 font: UIFont(name: "Helvetica", size: 9) ?? .systemFont(ofSize: 9), color: UIColor(white: 0.45, alpha: 1))
        }
    }
}
