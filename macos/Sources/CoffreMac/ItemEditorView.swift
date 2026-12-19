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
                ItemIcon(item: draftItem, size: compact ? 32 : 40)
                TextField(item.category.label, text: $item.title)
                    .textFieldStyle(.plain)
                    .font(compact ? .title3.weight(.semibold) : .title2.weight(.semibold))
            }
            .padding(compact ? 14 : 20)
            Divider()
            Form {
                if item.category == .login, let sec = SignInSecurity(draftItem) {
                    Section {
                        SignInPath(item: draftItem, security: sec, canEdit: false)
                            .listRowInsets(EdgeInsets(top: compact ? 6 : 10, leading: 0, bottom: compact ? 6 : 10, trailing: 0))
                            .accessibilityLabel("Aperçu Parcours : \(sec.title)")
                    } header: {
                        Text("Parcours")
                    } footer: {
                        Text("Aperçu pendant la saisie : le niveau monte dès qu'un mot de passe ou un code 2FA est renseigné.")
                            .font(.caption)
                    }
                }
                Section {
                    ForEach(Array(item.category.fields.enumerated()), id: \.offset) { _, f in
                        if f.key == "password" {
                            HStack {
                                SecureOrPlainField(label: f.label, text: binding(f.key))
                                Button { showGenerator = true } label: { Image(systemName: "key.viewfinder") }
                                    .help("Créer un nouveau mot de passe")
                                    .popover(isPresented: $showGenerator, arrowEdge: .bottom) {
                                        GeneratorView { pw in fieldValues["password"] = pw; showGenerator = false }
                                    }
                            }
                            if let pw = fieldValues["password"], !pw.isEmpty { StrengthBadge(password: pw) }
                        } else if f.key == "totp" {
                            SecureOrPlainField(label: f.label, text: binding(f.key))
                            if let raw = fieldValues["totp"], !raw.isEmpty, let code = try? Totp.code(raw) {
                                HStack(spacing: 8) {
                                    Text("Aperçu").font(.caption).foregroundStyle(.secondary)
                                    Text(code.code.count == 6 ? String(code.code.prefix(3)) + " " + String(code.code.suffix(3)) : code.code)
                                        .font(.system(.body, design: .monospaced).weight(.medium))
                                    Text("· \(code.secondsLeft) s").font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                                }
                                .accessibilityLabel("Aperçu du code 2FA : \(code.code), \(code.secondsLeft) secondes")
                            }
                        } else if f.secret {
                            SecureOrPlainField(label: f.label, text: binding(f.key))
                        } else if f.key == "address" || f.key == "publicKey" {
                            TextField(f.label, text: binding(f.key), axis: .vertical).lineLimit(2...6)
                        } else {
                            TextField(f.label, text: binding(f.key))
                        }
                    }
                }
                Section("Champs personnalisés") {
                    ForEach($custom) { $c in
                        HStack {
                            TextField("libellé", text: $c.label).frame(width: compact ? 120 : 160)
                            if c.isSecret { SecureOrPlainField(label: "valeur", text: $c.value) }
                            else { TextField("valeur", text: $c.value) }
                            Button { custom.removeAll { $0.id == c.id } } label: { Image(systemName: "minus.circle.fill") }
                                .buttonStyle(.borderless).foregroundStyle(.red).help("Retirer ce champ")
                        }
                    }
                    Menu("Ajouter un champ") {
                        Button("Texte") { custom.append(CustomField(label: "", value: "", type: "text")) }
                        Button("Secret (masqué)") { custom.append(CustomField(label: "", value: "", type: "secret")) }
                        Button("Site web") { custom.append(CustomField(label: "site web", value: "", type: "url")) }
                    }
                    .fixedSize()
                }
                Section("Notes") {
                    TextEditor(text: $item.notes).font(.body).frame(minHeight: compact ? 64 : 90)
                }
                Section {
                    TextField("tags (séparés par des virgules)", text: $tagsText)
                    if let v = model.vault, v.vaults.filter({ v.canEdit($0.id) }).count > 1 {
                        Picker("Coffre", selection: $item.vaultId) {
                            ForEach(v.vaults.filter { v.canEdit($0.id) }) { ref in Text(ref.shared ? "\(ref.name) (partagé)" : ref.name).tag(ref.id) }
                        }
                    }
                }
            }
            .formStyle(.grouped)
            .controlSize(compact ? .small : .regular)
            Divider()
            Group {
                if confirmDiscard {
                    HStack(spacing: 10) {
                        Image(systemName: "exclamationmark.circle.fill").foregroundStyle(.orange)
                        Text(isNew ? "Abandonner ce nouvel élément ?" : "Abandonner tes modifications ?").font(.body.weight(.semibold))
                        Spacer()
                        Button("Continuer la saisie") { withAnimation(.easeOut(duration: 0.15)) { confirmDiscard = false } }
                            .keyboardShortcut(.cancelAction)
                        Button("Abandonner", role: .destructive) { dismiss() }
                            .buttonStyle(.borderedProminent).tint(.red)
                    }
                } else {
                    HStack {
                        if !isNew {
                            Button("Mettre à la corbeille", role: .destructive) { model.trash(original); dismiss() }
                        }
                        Spacer()
                        Button("Annuler") { cancel() }.keyboardShortcut(.cancelAction)
                        Button("Enregistrer") { save() }.keyboardShortcut("s").buttonStyle(.borderedProminent)
                    }
                }
            }
            .padding(compact ? 12 : 16)
            .transition(.opacity)
        }
        .interactiveDismissDisabled(dirty)
        .frame(width: compact ? 520 : 560, height: compact ? 560 : 640)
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

    private func save() {
        var it = item
        for (k, v) in fieldValues { it.setField(k, v.trimmingCharacters(in: k == "password" ? [] : .whitespacesAndNewlines)) }
        it.custom = custom
        it.tags = tagsText.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        model.save(it)
        dismiss()
    }
}

/// Champ masqué avec un œil pour afficher la saisie.
struct SecureOrPlainField: View {
    let label: String
    @Binding var text: String
    @State private var visible = false

    var body: some View {
        HStack {
            if visible { TextField(label, text: $text).font(.system(.body, design: .monospaced)) }
            else { SecureField(label, text: $text) }
            Button { visible.toggle() } label: { Image(systemName: visible ? "eye.slash" : "eye") }
                .buttonStyle(.borderless).help(visible ? "Masquer" : "Afficher")
        }
    }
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
                Button("Annuler") { dismiss() }
                Spacer()
                Button { regenerate() } label: { Image(systemName: "arrow.clockwise") }.buttonStyle(.borderless).help("Générer un autre")
                Spacer()
                Button("Utiliser") { model.generator = options; use(value) }.buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction)
            }
            VStack(alignment: .leading, spacing: 0) {
                colored(value).font(.system(size: 16, design: .monospaced)).textSelection(.enabled)
                    .padding(12).frame(maxWidth: .infinity, alignment: .leading)
                let s = Strength.evaluate(value)
                GeometryReader { g in
                    Rectangle().fill(Theme.strength(s.score))
                        .frame(width: g.size.width * CGFloat(s.score + 1) / 5)
                }
                .frame(height: 3)
            }
            .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color(nsColor: .textBackgroundColor)))
            .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(Color.secondary.opacity(0.25)))
            Text("\(Strength.evaluate(value).label) · \(Strength.evaluate(value).bits) bits").font(.caption).foregroundStyle(.secondary)

            Picker("Type", selection: $options.mode) {
                Text("Mot de passe aléatoire").tag("random")
                Text("Mémorisable").tag("memorable")
                Text("Code PIN").tag("pin")
            }
            switch options.mode {
            case "memorable":
                Stepper("Mots : \(options.words)", value: $options.words, in: 3...10)
                Toggle("Majuscules", isOn: $options.capitalize)
                Toggle("Ajouter un nombre", isOn: $options.addNumber)
            case "pin":
                Stepper("Chiffres : \(options.pinLength)", value: $options.pinLength, in: 4...12)
            default:
                HStack {
                    Text("Caractères")
                    Slider(value: Binding(get: { Double(options.length) }, set: { options.length = Int($0) }), in: 8...64, step: 1)
                    Text("\(options.length)").monospacedDigit().frame(width: 28, alignment: .trailing)
                }
                Toggle("Chiffres", isOn: $options.digits)
                Toggle("Symboles", isOn: $options.symbols)
            }
        }
        .toggleStyle(.switch)
        .padding(16)
        .frame(width: 360)
        .onAppear { options = model.generator; regenerate() }
        .onChange(of: options) { _ in regenerate() }
    }

    private func regenerate() { value = Generator.generate(options) }

    private func colored(_ s: String) -> Text {
        s.reduce(Text("")) { acc, ch in
            let t = Text(String(ch))
            if ch.isASCII && ch.isNumber { return acc + t.foregroundColor(.accentColor) }
            if !ch.isLetter && !ch.isNumber { return acc + t.foregroundColor(.red) }
            return acc + t
        }
    }
}
