import AppKit
import CoffreKit
import SwiftUI

/// Création ou modification d'un élément (feuille). Le mot de passe propose « Créer un nouveau mot de passe ».
/// Densité Sequoia (Apparence) et aperçu Parcours pendant la saisie 2FA (wave 2).
struct ItemEditorView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @AppStorage("density") private var density = "comfortable"
    let original: Item
    let isNew: Bool
    @State private var item: Item
    @State private var fieldValues: [String: String] = [:]
    @State private var custom: [CustomField] = []
    @State private var tagsText = ""
    @State private var showGenerator = false
    /// Le pied demande « Abandonner ? » au lieu de fermer (0.4.1, comme Windows).
    @State private var confirmDiscard = false
    /// L'enregistrement a échoué : la saisie reste là, avec la raison.
    @State private var problem: String?
    @State private var room = Theme.sheetHeight(640)

    /// Lecture du QR code 2FA : ce qu'elle a donné, et le code d'une image copiée, à accepter.
    @State private var scanNote: String?
    @State private var offered: String?
    @State private var scanning = false
    @State private var refused = false

    private var compact: Bool { density == "compact" }

    init(original: Item, isNew: Bool) {
        self.original = original
        self.isNew = isNew
        _item = State(initialValue: original)
        var values: [String: String] = [:]
        for f in original.category.fields { values[f.key] = original.field(f.key) }
        _fieldValues = State(initialValue: values)
        _custom = State(initialValue: original.custom)
        _tagsText = State(initialValue: original.tags.joined(separator: ", "))
    }

    /// Brouillon pour l'aperçu Parcours (mots de passe / 2FA / clé d'accès déjà sur l'élément).
    private var draftItem: Item {
        var it = item
        for (k, v) in fieldValues { it.setField(k, v) }
        it.custom = custom
        // Conserve les clés d'accès déjà enregistrées (non éditables ici).
        if original.json["passkeys"] != nil { it.json["passkeys"] = original.json["passkeys"] }
        if original.json["attachments"] != nil { it.json["attachments"] = original.json["attachments"] }
        return it
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: compact ? 10 : 12) {
                ItemIcon(item: draftItem, size: compact ? 32 : 40, download: false)
                TextField(item.category.label, text: $item.title)
                    .textFieldStyle(.plain)
                    .font(compact ? .title3.weight(.semibold) : .title2.weight(.semibold))
            }
            .padding(.horizontal, Theme.sheetPadding).padding(.vertical, compact ? 14 : 20)
            Divider()
            Form {
                if item.category == .login, let sec = SignInSecurity(draftItem) {
                    Section {
                        SignInPath(item: draftItem, security: sec, canEdit: false)
                            .accessibilityLabel(L("Aperçu Parcours : \(sec.title)"))
                    }
                }
                Section {
                    ForEach(Array(item.category.fields.enumerated()), id: \.offset) { _, f in
                        if f.key == "password" {
                            SecureOrPlainField(label: caps(f.label), text: binding(f.key), extra: AnyView(
                                IconButton("key.viewfinder", L("Créer un nouveau mot de passe")) { showGenerator = true }
                                    .popover(isPresented: $showGenerator, arrowEdge: .bottom) {
                                        GeneratorView { pw in fieldValues["password"] = pw; showGenerator = false }.environmentObject(model)
                                    }
                            ))
                            if let pw = fieldValues["password"], !pw.isEmpty { LabeledContent(L("Robustesse")) { StrengthBadge(password: pw) } }
                        } else if f.key == "totp" {
                            SecureOrPlainField(label: caps(f.label), text: binding(f.key), extra: AnyView(
                                IconButton("qrcode.viewfinder", L("Lire le QR code affiché à l'écran")) { Task { await scan() } }.disabled(scanning)
                            ))
                            if let scanNote {
                                HStack(spacing: 8) {
                                    Text(scanNote).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                                    Spacer(minLength: 0)
                                    if let offered { Button(L("Utiliser ce QR code")) { fieldValues["totp"] = offered; self.offered = nil; self.scanNote = Self.read(offered) } }
                                    if refused {
                                        Button(L("Ouvrir les Réglages Système")) {
                                            if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") { NSWorkspace.shared.open(url) }
                                        }
                                    }
                                }
                                .buttonStyle(SoftPillButton())
                            }
                            if let raw = fieldValues["totp"], !raw.isEmpty, (try? Totp.code(raw)) != nil {
                                TimelineView(.periodic(from: .now, by: 1)) { ctx in
                                    if let code = try? Totp.code(raw, at: ctx.date) {
                                        LabeledContent(L("Code actuel")) { HStack(spacing: 8) {
                                            Text(TotpRow.spaced(code.code))
                                                .font(.body.weight(.medium)).monospacedDigit().foregroundStyle(.primary)
                                            Text(L("\(code.secondsLeft) s")).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                                                .frame(minWidth: 26, alignment: .trailing)
                                        } }
                                        .accessibilityLabel(L("Aperçu du code 2FA : \(code.code), \(code.secondsLeft) secondes"))
                                    }
                                }
                            }
                        } else if f.key == "privateKey" {
                            SecretLinesField(label: caps(f.label), text: binding(f.key))
                        } else if f.secret {
                            SecureOrPlainField(label: caps(f.label), text: binding(f.key))
                        } else if f.key == "address" || f.key == "publicKey" {
                            TextField(caps(f.label), text: binding(f.key), prompt: Text(L("Facultatif")), axis: .vertical).lineLimit(2...6)
                        } else {
                            TextField(caps(f.label), text: binding(f.key), prompt: Text(L("Facultatif")))
                        }
                    }
                }
                Section(L("Champs personnalisés")) {
                    ForEach($custom) { $c in
                        HStack {
                            TextField(L("Libellé"), text: $c.label, prompt: Text(L("Libellé"))).labelsHidden().frame(width: compact ? 120 : 160)
                            if c.isSecret { SecureOrPlainField(label: L("Valeur"), text: $c.value, bare: true) }
                            else { TextField(L("Valeur"), text: $c.value, prompt: Text(L("Valeur"))).labelsHidden() }
                            Button { custom.removeAll { $0.id == c.id } } label: { Image(systemName: "minus.circle.fill") }
                                .buttonStyle(.borderless).foregroundStyle(Theme.alert).help(L("Retirer ce champ")).accessibilityLabel(L("Retirer ce champ"))
                        }
                    }
                    Menu(L("Ajouter un champ")) {
                        Button(L("Texte")) { custom.append(CustomField(label: "", value: "", type: "text")) }
                        Button(L("Secret (masqué)")) { custom.append(CustomField(label: "", value: "", type: "secret")) }
                        Button(L("Site web")) { custom.append(CustomField(label: L("site web"), value: "", type: "url")) }
                    }
                    .fixedSize()
                }
                Section(L("Notes")) {
                    TextEditor(text: $item.notes).font(.body).scrollContentBackground(.hidden).frame(minHeight: compact ? 64 : 90)
                }
                Section {
                    TextField(L("Tags"), text: $tagsText, prompt: Text(L("Séparés par des virgules")))
                    if let v = model.vault, v.vaults.filter({ v.canEdit($0.id) }).count > 1 {
                        Picker(L("Coffre"), selection: $item.vaultId) {
                            ForEach(v.vaults.filter { v.canEdit($0.id) }) { ref in Text(ref.shared ? L("\(ref.name) (partagé)") : ref.name).tag(ref.id) }
                        }
                    }
                }
            }
            .formStyle(.grouped)
            .controlSize(compact ? .small : .regular)
            Divider()
            if let problem {
                Label(problem, systemImage: "exclamationmark.circle.fill").font(.callout).foregroundStyle(Theme.alert)
                    .fixedSize(horizontal: false, vertical: true).frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, Theme.sheetPadding).padding(.top, 12)
            }
            Group {
                if confirmDiscard {
                    HStack(spacing: 10) {
                        Image(systemName: "exclamationmark.circle.fill").foregroundStyle(Theme.warn)
                        Text(isNew ? L("Abandonner ce nouvel élément ?") : L("Abandonner tes modifications ?")).font(.body.weight(.semibold))
                        Spacer()
                        Button(L("Continuer la saisie")) { withAnimation(.easeOut(duration: 0.15)) { confirmDiscard = false } }
                            .keyboardShortcut(.cancelAction)
                        Button(L("Abandonner"), role: .destructive) { dismiss() }
                    }
                } else {
                    HStack {
                        if !isNew {
                            Button(L("Mettre à la corbeille"), role: .destructive) { model.trash(original); dismiss() }
                        }
                        Spacer()
                        Button(L("Annuler")) { cancel() }.keyboardShortcut(.cancelAction)
                        Button(L("Enregistrer")) { save() }.keyboardShortcut("s").buttonStyle(PillButton())
                    }
                }
            }
            .buttonStyle(SoftPillButton(height: 32))
            .padding(.horizontal, Theme.sheetPadding).padding(.vertical, compact ? 12 : 16)
            .transition(.opacity)
        }
        .tint(Theme.control)
        .interactiveDismissDisabled(dirty)
        .frame(width: Theme.sheetWide, height: min(room, compact ? 560 : 640))
    }

    private static func read(_ uri: String) -> String {
        let who = OtpScan.owner(uri)
        return who.isEmpty ? L("QR code lu. Enregistre pour le garder.") : L("QR code lu : \(who). Enregistre pour le garder.")
    }

    /// QR code du site : à l'écran d'abord ; une image copiée ne sert que si l'écran n'en a pas, et après accord.
    private func scan() async {
        scanning = true; offered = nil; refused = false; scanNote = nil
        defer { scanning = false }
        let screen = await OtpScan.screen()
        switch screen {
        case .found(let uri): fieldValues["totp"] = uri; scanNote = Self.read(uri); return
        case .several: scanNote = L("Plusieurs QR codes 2FA sont à l'écran. Garde seulement celui de ce compte, puis réessaie."); return
        case .export: scanNote = L("Ce QR code est un export de Google Authenticator. Affiche plutôt celui du site, dans ses réglages de sécurité."); return
        case .none, .refused: break
        }
        switch await OtpScan.pasteboard() {
        case .found(let uri):
            let who = OtpScan.owner(uri)
            offered = uri
            scanNote = L("L'image copiée contient un QR code 2FA") + (who.isEmpty ? "." : " : \(who).")
        case .several: scanNote = L("L'image copiée contient plusieurs QR codes 2FA. Copie seulement celui de ce compte, puis réessaie.")
        case .export: scanNote = L("L'image copiée est un export de Google Authenticator. Copie plutôt le QR code du site.")
        case .none, .refused:
            if screen == .refused {
                refused = true
                scanNote = L("Autorise asukey dans « Enregistrement de l'écran », ou copie l'image du QR code, puis réessaie.")
            } else if #available(macOS 14.0, *) {
                scanNote = L("Aucun QR code 2FA trouvé. Affiche celui du site en entier à l'écran, puis réessaie.")
            } else {
                scanNote = L("Copie l'image du QR code (⌃⇧⌘4), puis réessaie.")
            }
        }
    }

    /// Quelque chose a-t-il été saisi ou changé depuis l'ouverture ?
    private var dirty: Bool {
        item.title != original.title || item.notes != original.notes || item.vaultId != original.vaultId
            || original.category.fields.contains { (fieldValues[$0.key] ?? "") != original.field($0.key) }
            || custom != original.custom || tagsText != original.tags.joined(separator: ", ")
    }

    /// Annuler ou Échap : ferme tout de suite s'il n'y a rien à perdre, sinon demande confirmation dans le pied.
    private func cancel() {
        if dirty { withAnimation(.easeOut(duration: 0.15)) { confirmDiscard = true } } else { dismiss() }
    }

    private func binding(_ key: String) -> Binding<String> {
        Binding(get: { fieldValues[key] ?? "" }, set: { fieldValues[key] = $0 })
    }

    private func caps(_ s: String) -> String { s.prefix(1).uppercased() + s.dropFirst() }

    private func save() {
        var it = item
        for (k, v) in fieldValues { it.setField(k, v.trimmingCharacters(in: k == "password" ? [] : .whitespacesAndNewlines)) }
        it.custom = custom
        it.tags = tagsText.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        do { try model.save(it); dismiss() }
        catch { problem = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
    }
}

/// Champ masqué avec un œil pour afficher la saisie.
struct SecureOrPlainField: View {
    let label: String
    @Binding var text: String
    /// Sans libellé à gauche (champ personnalisé).
    var bare = false
    /// Bouton posé avant l'œil, qui reste aligné sur celui des autres champs.
    var extra: AnyView?
    @State private var visible = false

    var body: some View {
        let prompt = Text(bare ? label : L("Facultatif"))
        HStack(spacing: 4) {
            Group {
                if visible { TextField(label, text: $text, prompt: prompt).font(.system(.body, design: .monospaced)) }
                else { SecureField(label, text: $text, prompt: prompt) }
            }
            .modifier(HiddenLabel(on: bare))
            HStack(spacing: 0) {
                if let extra { extra }
                IconButton(visible ? "eye.slash" : "eye", visible ? L("Masquer") : L("Afficher")) { visible.toggle() }
            }
            .frame(height: 18)
        }
    }
}

/// Secret sur plusieurs lignes (clé SSH privée) : un champ masqué du système n'en garderait qu'une.
private struct SecretLinesField: View {
    let label: String
    @Binding var text: String
    @State private var visible = false

    var body: some View {
        let lines = text.split(separator: "\n", omittingEmptySubsequences: false).count
        HStack(alignment: .top, spacing: 4) {
            if visible || text.isEmpty {
                TextField(label, text: $text, prompt: Text(L("Facultatif")), axis: .vertical).lineLimit(1...8).font(.system(.body, design: .monospaced))
            } else {
                LabeledContent(label) { Text("••••••••" + (lines > 1 ? L(" · \(lines) lignes") : "")) }
            }
            if !text.isEmpty { IconButton(visible ? "eye.slash" : "eye", visible ? L("Masquer") : L("Afficher")) { visible.toggle() }.frame(height: 18) }
        }
        // Première saisie : le texte collé reste visible jusqu'à ce qu'on le masque.
        .onChange(of: text) { [text] now in if text.isEmpty && !now.isEmpty { visible = true } }
    }
}

private struct HiddenLabel: ViewModifier {
    let on: Bool
    @ViewBuilder
    func body(content: Content) -> some View { if on { content.labelsHidden() } else { content } }
}

/// Générateur : Annuler · ↻ · Utiliser, aperçu coloré (chiffres en bleu, symboles en rouge), robustesse, type,
/// longueur, chiffres, symboles. Les choix sont mémorisés.
struct GeneratorView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let use: (String) -> Void
    @State private var options = GeneratorOptions()
    @State private var value = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Button(L("Annuler")) { dismiss() }
                Spacer()
                Button(L("Utiliser")) { model.generator = options; use(value) }.buttonStyle(PillButton()).keyboardShortcut(.defaultAction)
            }
            .overlay { IconButton("arrow.clockwise", L("Générer un autre")) { regenerate() } }
            VStack(alignment: .leading, spacing: 0) {
                FieldRow.colored(value).font(.system(size: 16, design: .monospaced)).textSelection(.enabled)
                    .padding(12).frame(maxWidth: .infinity, alignment: .leading)
                let s = Strength.evaluate(value)
                GeometryReader { g in
                    Rectangle().fill(Theme.strength(s.score))
                        .frame(width: g.size.width * CGFloat(s.score + 1) / 5)
                }
                .frame(height: 3)
            }
            .background(Color(nsColor: .textBackgroundColor))
            .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(Color.secondary.opacity(0.25)))
            Text(L("\(Strength.evaluate(value).label) · \(Strength.evaluate(value).bits) bits")).font(.caption).foregroundStyle(.secondary)

            Picker(L("Type"), selection: $options.mode) {
                Text(L("Mot de passe aléatoire")).tag("random")
                Text(L("Mémorisable")).tag("memorable")
                Text(L("Code PIN")).tag("pin")
            }
            switch options.mode {
            case "memorable":
                Stepper(value: $options.words, in: 3...10) { Text(L("Mots : \(options.words)")).frame(maxWidth: .infinity, alignment: .leading) }
                Toggle(isOn: $options.capitalize) { Text(L("Majuscules")).frame(maxWidth: .infinity, alignment: .leading) }
                Toggle(isOn: $options.addNumber) { Text(L("Ajouter un nombre")).frame(maxWidth: .infinity, alignment: .leading) }
            case "pin":
                Stepper(value: $options.pinLength, in: 4...12) { Text(L("Chiffres : \(options.pinLength)")).frame(maxWidth: .infinity, alignment: .leading) }
            default:
                HStack {
                    Text(L("Caractères"))
                    Slider(value: Binding(get: { Double(options.length) }, set: { options.length = Int($0) }), in: 8...64, step: 1)
                    Text("\(options.length)").monospacedDigit().frame(width: 28, alignment: .trailing)
                }
                Toggle(isOn: $options.digits) { Text(L("Chiffres")).frame(maxWidth: .infinity, alignment: .leading) }
                Toggle(isOn: $options.symbols) { Text(L("Symboles")).frame(maxWidth: .infinity, alignment: .leading) }
            }
        }
        .toggleStyle(.switch)
        .buttonStyle(SoftPillButton(height: 32))
        .tint(Theme.control)
        .padding(16)
        .frame(width: 360)
        .onAppear { options = model.generator; regenerate() }
        .onChange(of: options) { _ in regenerate() }
    }

    private func regenerate() { value = Generator.generate(options) }
}
