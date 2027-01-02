import CoffreKit
import PhotosUI
import SwiftUI
import UIKit

/// Création ou modification d'un élément : mêmes champs et même ordre que l'éditeur Windows (FieldDefs.cs).
/// Le mot de passe propose « Créer un nouveau mot de passe » (générateur).
struct ItemEditorView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let original: Item
    let isNew: Bool
    @State private var item: Item
    @State private var fieldValues: [String: String] = [:]
    @State private var custom: [CustomField] = []
    @State private var tagsText = ""
    @State private var showGenerator = false
    @State private var confirmTrash = false
    @State private var confirmNoUser = false
    /// L'enregistrement a échoué : la raison, et la saisie reste là.
    @State private var failure: String?
    /// Confirmation avant d'abandonner une saisie (Windows 0.4.1).
    @State private var confirmDiscard = false
    /// Champ dont l'alias e-mail est en cours de création.
    @State private var creatingAlias: String?
    @AppStorage(AppModel.aliasServiceKey) private var aliasService = ""
    @FocusState private var titleFocused: Bool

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

    var body: some View {
        NavigationStack {
            SoftForm {
                Section {
                    HStack(spacing: 14) {
                        ItemIcon(item: item, size: 48)
                        TextField(item.category.label, text: $item.title)
                            .font(.title3.weight(.semibold))
                            .focused($titleFocused)
                    }
                    .padding(.vertical, 4)
                }

                // Création assistée (Windows 0.1.9) : services connus, ou adresse tapée (« exemple.fr »).
                let suggestions = catalogSuggestions
                if !suggestions.isEmpty {
                    Section(L("Suggestions")) {
                        ForEach(suggestions) { e in
                            Button { apply(e) } label: {
                                HStack(spacing: 12) {
                                    ItemIcon(item: preview(e), size: 30)
                                    VStack(alignment: .leading, spacing: 1) {
                                        Text(e.name).foregroundStyle(.primary)
                                        Text(Sentinel.host(of: e.url)).font(.caption).foregroundStyle(Theme.quiet)
                                    }
                                    Spacer()
                                    Image(systemName: "arrow.up.left").font(.caption).foregroundStyle(.tertiary)
                                }
                            }
                        }
                    }
                }

                if !item.category.fields.isEmpty {
                    Section {
                        ForEach(Array(item.category.fields.enumerated()), id: \.offset) { _, f in
                            fieldEditor(f)
                        }
                    }
                }

                Section(L("Champs personnalisés")) {
                    ForEach($custom) { $c in
                        VStack(alignment: .leading, spacing: 6) {
                            TextField(L("libellé"), text: $c.label).font(.footnote).foregroundStyle(Theme.quiet)
                            if c.isSecret { SecureOrPlainField(label: L("valeur"), text: $c.value) }
                            else { TextField(L("valeur"), text: $c.value).textInputAutocapitalization(.never).autocorrectionDisabled() }
                        }
                    }
                    .onDelete { custom.remove(atOffsets: $0) }
                    Menu {
                        Button(L("Texte"), systemImage: "textformat") { custom.append(CustomField(label: "", value: "", type: "text")) }
                        Button(L("Secret (masqué)"), systemImage: "eye.slash") { custom.append(CustomField(label: "", value: "", type: "secret")) }
                        Button(L("Site web"), systemImage: "globe") { custom.append(CustomField(label: L("site web"), value: "", type: "url")) }
                        Button(L("Code 2FA (TOTP)"), systemImage: "clock.badge.checkmark") { custom.append(CustomField(label: L("code 2FA"), value: "", type: "totp")) }
                    } label: {
                        Label(L("Ajouter un champ"), systemImage: "plus")
                    }
                }

                Section(L("Notes")) {
                    TextField(L("Notes"), text: $item.notes, axis: .vertical).lineLimit(4...12)
                }

                Section {
                    TextField(L("tags (séparés par des virgules)"), text: $tagsText)
                        .textInputAutocapitalization(.never)
                    if let v = model.vault, v.vaults.filter({ v.canEdit($0.id) }).count > 1 {
                        Picker(L("Coffre"), selection: $item.vaultId) {
                            ForEach(v.vaults.filter { v.canEdit($0.id) }) { ref in
                                Text(ref.shared ? L("\(ref.name) (partagé)") : ref.name).tag(ref.id)
                            }
                        }
                    }
                }

                if !isNew {
                    Section {
                        Button(L("Mettre à la corbeille"), role: .destructive) { confirmTrash = true }
                            .frame(maxWidth: .infinity)
                    }
                }
            }
            .scrollDismissesKeyboard(.interactively)
            .navigationTitle(isNew ? L("Nouvel élément") : L("Modifier"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button(L("Annuler"), role: .cancel) { if hasChanges { confirmDiscard = true } else { dismiss() } }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button(role: .confirm) {
                        if missingUser { confirmNoUser = true } else { save() }
                    } label: { Text(L("Enregistrer")).foregroundStyle(.white) }
                    .buttonStyle(.glassProminent).tint(Theme.accentFill).foregroundStyle(.white)
                }
            }
            .sheet(isPresented: $showGenerator) {
                NavigationStack {
                    GeneratorPanel(onUse: { pw in fieldValues["password"] = pw; showGenerator = false })
                        .navigationTitle(L("Nouveau mot de passe"))
                        .navigationBarTitleDisplayMode(.inline)
                        .toolbar { ToolbarItem(placement: .cancellationAction) { Button(L("Annuler"), role: .cancel) { showGenerator = false } } }
                }
                .presentationDetents(GeneratorPanel.detents)
                .environmentObject(model)
            }
            .confirmationDialog(L("Mettre cet élément à la corbeille ?"), isPresented: $confirmTrash, titleVisibility: .visible) {
                Button(L("Mettre à la corbeille"), role: .destructive) { model.trash(original); model.editing = nil }
            } message: { Text(L("Il reste 30 jours dans « Supprimés récemment ».")) }
            .confirmationDialog(isNew ? L("Abandonner ce nouvel élément ?") : L("Abandonner tes modifications ?"), isPresented: $confirmDiscard,
                                titleVisibility: .visible) {
                Button(L("Abandonner"), role: .destructive) { dismiss() }
                Button(L("Continuer la saisie"), role: .cancel) {}
            } message: { Text(isNew ? L("Ce que tu as saisi ne sera pas enregistré.") : L("Tes changements ne seront pas enregistrés.")) }
            .confirmationDialog(L("Enregistrer sans identifiant ?"), isPresented: $confirmNoUser, titleVisibility: .visible) {
                Button(L("Enregistrer quand même")) { save() }
                Button(L("Ajouter un identifiant"), role: .cancel) {}
            } message: { Text(L("Ni nom d'utilisateur, ni adresse e-mail, ni « se connecte avec » : le remplissage automatique ne saura pas quel compte proposer.")) }
            .alert(L("Pas enregistré"), isPresented: Binding(get: { failure != nil }, set: { if !$0 { failure = nil } })) {
                Button(L("OK"), role: .cancel) {}
            } message: { Text(failure ?? "") }
            .onChange(of: fieldValues["url"] ?? "") { _, url in
                // Titre d'après l'adresse quand il est encore vide, comme sous Windows.
                if item.title.trimmingCharacters(in: .whitespaces).isEmpty { item.title = ServiceCatalog.title(for: url) }
            }
            .onAppear { if isNew { titleFocused = true } }
        }
        .interactiveDismissDisabled(hasChanges)
    }

    private var missingUser: Bool {
        item.category == .login && !(fieldValues["password"] ?? "").isEmpty
            && ["username", "email", "signin"].allSatisfy { (fieldValues[$0] ?? "").trimmingCharacters(in: .whitespaces).isEmpty }
    }

    /// Suggestions tant que l'élément (identifiant) n'a pas d'adresse.
    private var catalogSuggestions: [CatalogEntry] {
        guard item.category == .login, (fieldValues["url"] ?? "").isEmpty else { return [] }
        let t = item.title.trimmingCharacters(in: .whitespaces)
        guard t.count >= 2 else { return [] }
        var list = ServiceCatalog.search(t, max: 4)
        if let a = ServiceCatalog.fromAddress(t), !list.contains(a) { list.insert(a, at: 0) }
        return Array(list.prefix(4))
    }

    private func preview(_ e: CatalogEntry) -> Item {
        var it = Item.new(category: .login, vaultId: "", by: "")
        it.title = e.name
        it.setField("url", e.url)
        return it
    }

    private func apply(_ e: CatalogEntry) {
        withAnimation {
            item.title = e.name
            fieldValues["url"] = e.url
        }
    }

    private static let signInProviders = ["Google", "Apple", "Microsoft", "Facebook", "GitHub", "X", "LinkedIn", "Amazon", "FranceConnect"]

    @ViewBuilder
    private func fieldEditor(_ f: (key: String, label: String, secret: Bool)) -> some View {
        if f.key == "signin" {
            HStack {
                TextField(f.label, text: binding(f.key)).textInputAutocapitalization(.words).autocorrectionDisabled()
                Menu {
                    ForEach(Self.signInProviders, id: \.self) { p in Button(p) { fieldValues["signin"] = p } }
                    if !(fieldValues["signin"] ?? "").isEmpty {
                        Divider()
                        Button(L("Effacer"), role: .destructive) { fieldValues["signin"] = "" }
                    }
                } label: { Image(systemName: "chevron.up.chevron.down").foregroundStyle(Theme.quiet) }
                .accessibilityLabel(L("Choisir un service de connexion"))
            }
        } else if f.key == "expires" || f.key == "idExpires" || f.key == "birthDate" {
            DateFieldEditor(label: f.key == "birthDate" ? L("date de naissance") : L("expiration"), text: binding(f.key))
        } else if f.key == "password" {
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    SecureOrPlainField(label: f.label, text: binding(f.key))
                    Button { showGenerator = true } label: { Image(systemName: "wand.and.sparkles").frame(width: 40, height: 40).background(Circle().fill(Color.primary.opacity(0.07))) }
                        .buttonStyle(.plain)
                        .accessibilityLabel(L("Créer un nouveau mot de passe"))
                }
                if let pw = fieldValues["password"], !pw.isEmpty { StrengthBadge(password: pw) }
            }
        } else if f.key == "totp" {
            VStack(alignment: .leading, spacing: 8) {
                SecureOrPlainField(label: L("code 2FA (clé ou lien otpauth://)"), text: binding(f.key))
                TotpPreview(raw: fieldValues[f.key] ?? "")
                TotpScan(uri: binding(f.key))
            }
        } else if f.key == "privateKey" {
            SecretLinesField(label: f.label, text: binding(f.key))
        } else if f.secret {
            SecureOrPlainField(label: f.label, text: binding(f.key))
        } else if f.key == "address" || f.key == "publicKey" {
            TextField(f.label, text: binding(f.key), axis: .vertical).lineLimit(2...6)
        } else if (f.key == "email" || f.key == "username") && !aliasService.isEmpty && item.category == .login {
            // Alias e-mail (Windows 0.4.1) : une adresse pour ce site, créée tout de suite chez le service choisi.
            HStack {
                plainField(f)
                if creatingAlias == f.key {
                    ProgressView().accessibilityLabel(L("Création de l'alias"))
                } else {
                    Button { createAlias(into: f.key) } label: { Image(systemName: "envelope.badge.shield.half.filled") }
                        .buttonStyle(.borderless)
                        .accessibilityLabel(L("Créer un alias \(EmailAliases.label(aliasService)) pour ce site"))
                }
            }
        } else {
            plainField(f)
        }
    }

    private func plainField(_ f: (key: String, label: String, secret: Bool)) -> some View {
        TextField(f.label, text: binding(f.key))
            .keyboardType(keyboard(f.key))
            .textContentType(contentType(f.key))
            .textInputAutocapitalization(f.key == "firstName" || f.key == "lastName" || f.key == "holder" ? .words : .never)
            .autocorrectionDisabled()
    }

    private func createAlias(into key: String) {
        let url = (fieldValues["url"] ?? "").trimmingCharacters(in: .whitespaces)
        let site = url.isEmpty ? item.title : url
        creatingAlias = key
        Task {
            if let alias = await model.createEmailAlias(site: site) {
                withAnimation(.snappy) { fieldValues[key] = alias }
            }
            creatingAlias = nil
        }
    }

    private func keyboard(_ key: String) -> UIKeyboardType {
        switch key {
        case "email": return .emailAddress
        case "url": return .URL
        case "phone": return .phonePad
        case "expiry": return .numbersAndPunctuation
        default: return .default
        }
    }

    private func contentType(_ key: String) -> UITextContentType? {
        switch key {
        case "username": return .username
        case "email": return .emailAddress
        case "url": return .URL
        case "firstName": return .givenName
        case "lastName": return .familyName
        case "phone": return .telephoneNumber
        default: return nil
        }
    }

    private var hasChanges: Bool {
        if item.title != original.title || item.notes != original.notes || item.vaultId != original.vaultId { return true }
        if custom != original.custom || tagsText != original.tags.joined(separator: ", ") { return true }
        return original.category.fields.contains { (fieldValues[$0.key] ?? "") != original.field($0.key) }
    }

    private func binding(_ key: String) -> Binding<String> {
        Binding(get: { fieldValues[key] ?? "" }, set: { fieldValues[key] = $0 })
    }

    private func save() {
        var it = item
        for (k, v) in fieldValues { it.setField(k, v.trimmingCharacters(in: k == "password" ? [] : .whitespacesAndNewlines)) }
        it.custom = custom
        it.tags = tagsText.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        failure = model.save(it)
    }
}

/// Champ masqué avec un œil pour afficher la saisie.
struct SecureOrPlainField: View {
    @EnvironmentObject var model: AppModel
    let label: String
    @Binding var text: String
    @State private var visible = false

    var body: some View {
        HStack {
            Group {
                if visible && !model.hidesSecrets {
                    TextField(label, text: $text).font(.system(.body, design: .monospaced))
                } else {
                    SecureField(label, text: $text)
                }
            }
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            if !model.hidesSecrets {
                Button { visible.toggle() } label: { Image(systemName: visible ? "eye.slash" : "eye").foregroundStyle(Theme.quiet) }
                    .buttonStyle(.borderless)
                    .accessibilityLabel(visible ? L("Masquer") : L("Afficher"))
            }
        }
    }
}

/// Secret sur plusieurs lignes (clé SSH privée) : un champ masqué d'iOS n'en garderait qu'une.
private struct SecretLinesField: View {
    @EnvironmentObject var model: AppModel
    let label: String
    @Binding var text: String
    @State private var visible = false

    var body: some View {
        let lines = text.split(separator: "\n", omittingEmptySubsequences: false).count
        HStack(alignment: .top) {
            if (visible || text.isEmpty) && !model.hidesSecrets {
                TextField(label, text: $text, axis: .vertical).lineLimit(1...8).font(.system(.body, design: .monospaced))
                    .textInputAutocapitalization(.never).autocorrectionDisabled()
            } else {
                LabeledContent(Theme.capitalized(label)) { Text("••••••••" + (lines > 1 ? " · " + L("\(lines) lignes") : "")) }
            }
            if !text.isEmpty && !model.hidesSecrets {
                Button { visible.toggle() } label: { Image(systemName: visible ? "eye.slash" : "eye").foregroundStyle(Theme.quiet) }
                    .buttonStyle(.borderless)
                    .accessibilityLabel(visible ? L("Masquer") : L("Afficher"))
            }
        }
        // Première saisie : le texte collé reste visible jusqu'à ce qu'on le masque.
        .onChange(of: text) { old, now in if old.isEmpty && !now.isEmpty { visible = true } }
    }
}

/// Lit le code QR du site : avec l'appareil photo, dans une photo ou une capture d'écran, ou dans une image copiée.
private struct TotpScan: View {
    @Binding var uri: String
    @State private var camera = false
    @State private var photos = false
    @State private var picked: PhotosPickerItem?
    @State private var note: String?
    @State private var refused = false
    @Environment(\.openURL) private var openURL

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Menu {
                if CodeScanner.supported { Button(L("Viser avec l'appareil photo"), systemImage: "camera", action: aim) }
                Button(L("Dans une photo ou une capture"), systemImage: "photo") { photos = true }
                if UIPasteboard.general.hasImages { Button(L("Dans l'image copiée"), systemImage: "doc.on.clipboard") { Task { await paste() } } }
            } label: { Label(L("Lire le code QR du site"), systemImage: "qrcode.viewfinder") }
                .menuStyle(.button).buttonStyle(SoftPillButton())
            if let note { Text(note).font(.footnote).foregroundStyle(Theme.quiet).fixedSize(horizontal: false, vertical: true) }
            if refused {
                Button(L("Ouvrir les Réglages d'iOS")) { if let url = URL(string: UIApplication.openSettingsURLString) { openURL(url) } }.buttonStyle(.borderless).font(.footnote)
            }
        }
        .fullScreenCover(isPresented: $camera) {
            CodeScanner(read: { texts in
                let result = OtpScan.pick(texts)
                took(result)
                if case .found = result { return true }
                return false
            }, hint: note)
        }
        .photosPicker(isPresented: $photos, selection: $picked, matching: .images)
        .onChange(of: picked) { _, photo in
            guard let photo else { return }
            picked = nil
            Task {
                guard let data = try? await photo.loadTransferable(type: Data.self) else { note = L("Cette image n'a pas pu être lue."); return }
                let result = await OtpScan.read(data)
                took(result)
                if result == .none { note = L("Aucun code QR 2FA dans cette image. Choisis-en une où il est entier.") }
            }
        }
    }

    private func aim() {
        note = nil; refused = false
        Task {
            if await CodeScanner.allowed() { camera = true }
            else { refused = true; note = L("Autorise l'appareil photo pour asukey, ou choisis une capture d'écran du code QR.") }
        }
    }

    private func paste() async {
        refused = false
        guard let data = UIPasteboard.general.image?.pngData() else { note = L("L'image copiée n'a pas pu être lue."); return }
        let result = await OtpScan.read(data)
        took(result)
        if result == .none { note = L("Aucun code QR 2FA dans l'image copiée.") }
    }

    private func took(_ result: OtpScan.Result) {
        switch result {
        case .none: break
        case .found(let code):
            uri = code
            let who = OtpScan.owner(code)
            note = who.isEmpty ? L("Code QR lu. Enregistre pour le garder.") : L("Code QR lu : \(who). Enregistre pour le garder.")
            UINotificationFeedbackGenerator().notificationOccurred(.success)
        case .several: note = L("Plusieurs codes QR 2FA à la fois. Montre seulement celui de ce compte.")
        case .export: note = L("Ce code QR est un export de Google Authenticator. Prends plutôt celui du site, dans ses réglages de sécurité.")
        }
    }
}

/// Code en direct sous la clé 2FA : il doit être celui que le site attend.
private struct TotpPreview: View {
    @EnvironmentObject var model: AppModel
    let raw: String

    var body: some View {
        if !raw.trimmingCharacters(in: .whitespaces).isEmpty {
            TimelineView(.periodic(from: Date(timeIntervalSince1970: 0), by: 1)) { context in
                if let now = try? Totp.code(raw, at: context.date) {
                    HStack(spacing: 8) {
                        Text(model.hidesSecrets ? "••• •••" : Theme.spaced(now.code)).font(.system(.body, design: .monospaced).weight(.semibold))
                        Text(L("encore \(now.secondsLeft) s")).font(.footnote).monospacedDigit().foregroundStyle(Theme.quiet)
                    }
                    .accessibilityElement(children: .combine)
                } else {
                    Text(L("Cette clé n'est pas lisible : recopie-la depuis le site.")).font(.footnote).foregroundStyle(Theme.warn)
                }
            }
        }
    }
}

// MARK: Générateur

/// Générateur : aperçu coloré (chiffres en bleu, symboles en rouge), robustesse, type, longueur, chiffres,
/// symboles ; les choix sont mémorisés (comme le générateur de la version Windows).
struct GeneratorPanel: View {
    /// Assez haut pour montrer tous les réglages sans faire défiler.
    static let detents: Set<PresentationDetent> = [.fraction(0.78), .large]

    @EnvironmentObject var model: AppModel
    /// Fourni quand le générateur sert à remplir un champ (« Utiliser »).
    var onUse: ((String) -> Void)?
    @State private var options = GeneratorOptions()
    @State private var value = ""
    @State private var loaded = false

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                VStack(alignment: .leading, spacing: 12) {
                    (model.hidesSecrets ? Text(String(repeating: "•", count: min(value.count, 24))) : coloredPassword(value))
                        .font(.system(size: 22, weight: .medium, design: .monospaced))
                        .textSelection(.enabled)
                        .frame(maxWidth: .infinity, minHeight: 64, alignment: .leading)
                        .contentTransition(.opacity)
                    StrengthBadge(password: value)
                }
                .padding(20)
                .card()

                HStack(spacing: 10) {
                    Button(L("Autre"), systemImage: "arrow.clockwise") { withAnimation(.snappy) { regenerate() } }.buttonStyle(AnswerButton())
                    if let onUse {
                        Button(L("Utiliser"), systemImage: "checkmark") { model.generator = options; onUse(value) }.buttonStyle(AnswerButton(main: true))
                    } else {
                        Button(L("Copier"), systemImage: "doc.on.doc") { model.generator = options; model.copy(value, secret: true, what: L("Mot de passe copié")) }
                            .buttonStyle(AnswerButton(main: true))
                    }
                }

                VStack(spacing: 16) {
                    Picker(L("Type"), selection: $options.mode) {
                        Text(L("Aléatoire")).tag("random")
                        Text(L("Mémorisable")).tag("memorable")
                        Text(L("Code PIN")).tag("pin")
                    }
                    .pickerStyle(.segmented)
                    switch options.mode {
                    case "memorable":
                        Stepper(L("Mots : \(options.words)"), value: $options.words, in: 3...10)
                        Toggle(L("Majuscules"), isOn: $options.capitalize)
                        Toggle(L("Ajouter un nombre"), isOn: $options.addNumber)
                    case "pin":
                        Stepper(L("Chiffres : \(options.pinLength)"), value: $options.pinLength, in: 4...12)
                    default:
                        VStack(alignment: .leading, spacing: 6) {
                            HStack { Text(L("Caractères")); Spacer(); Text("\(options.length)").monospacedDigit().foregroundStyle(Theme.quiet) }
                            Slider(value: Binding(get: { Double(options.length) }, set: { options.length = Int($0) }), in: 8...64, step: 1).tint(Theme.control)
                        }
                        Toggle(L("Chiffres"), isOn: $options.digits)
                        Toggle(L("Symboles"), isOn: $options.symbols)
                    }
                }
                .padding(20)
                .card()
            }
            .padding(18)
            .padding(.bottom, 8)
        }
        .background(Theme.page)
        .onAppear {
            guard !loaded else { return }
            loaded = true
            options = model.generator
            regenerate()
        }
        .onChange(of: options) { _, _ in regenerate() }
    }

    /// Sans animation à l'ouverture : la feuille entière s'animerait avec, et ses textes mettraient du temps à paraître en sombre.
    private func regenerate() { value = Generator.generate(options) }
}

/// Date au format AAAA-MM-JJ (comme sous Windows), choisie dans le calendrier d'iOS ; vide tant qu'on n'en ajoute pas.
struct DateFieldEditor: View {
    let label: String
    @Binding var text: String

    private static let format: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd"
        return f
    }()

    var body: some View {
        if let date = Sentinel.parseDate(text) {
            HStack {
                DatePicker(Theme.capitalized(label), selection: Binding(get: { date }, set: { text = Self.format.string(from: $0) }), displayedComponents: .date)
                Button { text = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(.tertiary) }
                    .buttonStyle(.borderless)
                    .accessibilityLabel(L("Effacer la date"))
            }
        } else if !text.isEmpty {
            // Date saisie ailleurs dans un autre format : gardée telle quelle, modifiable.
            TextField(label, text: $text)
        } else {
            Button { text = Self.format.string(from: Date()) } label: {
                Label(L("Ajouter : \(label)"), systemImage: "calendar.badge.plus")
            }
        }
    }
}
