import CoffreKit
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// Fichier à partager (export, journal, kit d'urgence, sauvegarde) dans la feuille de partage d'iOS.
struct SharedFile: Identifiable {
    let id = UUID()
    let url: URL
    /// Fichier temporaire en clair : effacé à la fermeture de la feuille.
    var temporary = true
}

struct ActivitySheet: UIViewControllerRepresentable {
    var items: [Any]
    /// Vrai quand le partage a abouti (envoyé, enregistré, imprimé), faux s'il a été annulé.
    var done: (Bool) -> Void = { _ in }

    init(file: SharedFile, done: @escaping (Bool) -> Void = { _ in }) { items = [file.url]; self.done = done }
    init(text: String) { items = [text] }

    func makeUIViewController(context: Context) -> UIActivityViewController {
        let vc = UIActivityViewController(activityItems: items, applicationActivities: nil)
        vc.completionWithItemsHandler = { _, completed, _, _ in done(completed) }
        return vc
    }
    func updateUIViewController(_ vc: UIActivityViewController, context: Context) {}
}

extension View {
    /// Feuille de partage d'un fichier ; un fichier temporaire est effacé à la fermeture.
    func shareSheet(_ file: Binding<SharedFile?>) -> some View {
        sheet(item: file, onDismiss: {}) { f in
            ActivitySheet(file: f)
                .presentationDetents([.medium, .large])
                .onDisappear { if f.temporary { AppModel.eraseTemporary(f.url) } }
        }
    }
}

// MARK: Réglages › Données (Windows : Réglages › Données)

struct DataSettings: View {
    @EnvironmentObject var model: AppModel
    /// Un seul sélecteur de fichiers par vue (plusieurs .fileImporter sur la même vue ne fonctionnent pas tous).
    enum Picking { case importFile, travelFolder, travelArchive }
    @State private var picking: Picking = .importFile
    @State private var showPicker = false
    @State private var importTarget = ""
    @State private var importReport: String?
    @State private var confirmCSV = false
    @State private var confirmCXF = false
    @State private var confirmKit = false
    @State private var share: SharedFile?
    @State private var confirmTravel = false
    @State private var owner: OwnerRequest?

    var body: some View {
        SoftForm {
            Section {
                if model.editableVaults.count > 1 {
                    Picker(L("Importer dans"), selection: $importTarget) {
                        ForEach(model.editableVaults) { Text($0.name).tag($0.id) }
                    }
                }
                Button(L("Importer un fichier…"), systemImage: "square.and.arrow.down") { pick(.importFile) }
                    .disabled(model.offline)
            } header: { Text(L("Importer")) } footer: {
                Text(L("CXF (format d'échange, JSON), 1Password (.1pux), Bitwarden (JSON non chiffré) ou CSV : Mots de passe d'Apple, Chrome, Firefox, Edge, LastPass, Dashlane, NordPass… Les éléments importés reçoivent le tag « importé »."))
            }

            Section {
                Button(L("Exporter en CXF…"), systemImage: "arrow.left.arrow.right.square") { confirmCXF = true }
                Button(L("Exporter en CSV…"), systemImage: "tablecells") { confirmCSV = true }
            } header: { Text(L("Exporter")) } footer: {
                Text(L("CXF, le format d'échange des gestionnaires (FIDO Alliance) : identifiants, clés d'accès, codes 2FA, cartes, Wi-Fi et notes, relu par asukey sur Windows, Mac et Android. CSV : identifiants seulement. Fichiers non chiffrés, à supprimer dès qu'ils ont servi ; les pièces jointes ne sont pas exportées."))
            }

            Section {
                Toggle(L("Sauvegarde automatique"), isOn: $model.autoBackup)
                NavigationLink(L("Sauvegardes de cet appareil")) { BackupsView().navigationTitle(L("Sauvegardes")) }
            } header: { Text(L("Sauvegardes")) } footer: {
                Text(L("Une fois par jour au déverrouillage, une copie chiffrée du coffre est gardée sur cet appareil (Fichiers › asukey › Sauvegardes), 30 au plus."))
            }

            Section {
                NavigationLink(L("Journal d'activité")) { AuditLogView() }
            } footer: { Text(L("Créations, modifications, partages, imports et sauvegardes, sur tous tes appareils.")) }

            Section {
                if let v = model.vault, v.isTravelMode {
                    Label(L("Mode voyage activé"), systemImage: "airplane").foregroundStyle(Theme.warn)
                    Button(L("Réintégrer l'archive de voyage…")) { pick(.travelArchive) }
                } else {
                    Button(L("Activer le Mode voyage…"), systemImage: "airplane") { confirmTravel = true }
                        .disabled(model.offline)
                }
            } header: { Text(L("Mode voyage")) } footer: {
                Text(L("Avant de passer une frontière : les coffres non marqués « sûrs pour le voyage » quittent tes appareils, dans une archive chiffrée que tu ranges ailleurs (pCloud, iCloud Drive…). Au retour, réintègre-la."))
            }

            Section {
                Button(L("Créer un kit d'urgence…"), systemImage: "doc.text.fill") { confirmKit = true }
                    .disabled(model.offline)
            } header: { Text(L("Kit d'urgence")) } footer: {
                Text(L("Un PDF à imprimer avec une clé de récupération : avec lui et une copie du coffre, tu retrouves ton accès si tu oublies le mot de passe maître (« Mot de passe oublié ? » sur l'écran verrouillé)."))
            }
        }
        .onAppear { if importTarget.isEmpty { importTarget = model.vault?.defaultVaultId ?? "" } }
        .fileImporter(isPresented: $showPicker, allowedContentTypes: pickerTypes) { result in
            guard case .success(let url) = result else { return }
            switch picking {
            case .importFile: importReport = model.importFile(url, into: importTarget.isEmpty ? (model.vault?.defaultVaultId ?? "") : importTarget)
            case .travelFolder: model.startTravel(folder: url)
            case .travelArchive: model.endTravel(url)
            }
        }
        .alert(L("Import terminé"), isPresented: Binding(get: { importReport != nil }, set: { if !$0 { importReport = nil } })) {
            Button(L("OK"), role: .cancel) {}
        } message: { Text(importReport ?? "") }
        .confirmationDialog(L("Exporter en clair ?"), isPresented: $confirmCSV, titleVisibility: .visible) {
            Button(L("Exporter")) { owner = OwnerRequest(reason: L("Exporter ton coffre en clair")) { if let u = model.exportCSV() { share = SharedFile(url: u) } } }
        } message: { Text(L("Le fichier CSV contiendra tes identifiants et mots de passe sans chiffrement.")) }
        .confirmationDialog(L("Exporter en clair ?"), isPresented: $confirmCXF, titleVisibility: .visible) {
            Button(L("Exporter")) { owner = OwnerRequest(reason: L("Exporter ton coffre en clair")) { if let u = model.exportCXF() { share = SharedFile(url: u) } } }
        } message: { Text(L("Le fichier CXF contiendra tes mots de passe, clés d'accès et codes 2FA sans chiffrement.")) }
        .confirmationDialog(L("Créer un kit d'urgence ?"), isPresented: $confirmKit, titleVisibility: .visible) {
            Button(L("Créer le kit")) { owner = OwnerRequest(reason: L("Créer un kit d'urgence")) { if let u = model.makeEmergencyKit() { share = SharedFile(url: u) } } }
        } message: {
            Text(L("asukey crée une clé de récupération et l'inscrit dans un PDF à imprimer. Range-le en lieu sûr.") + (model.vault?.hasRecovery == true ? " " + L("L'ancien kit cessera de fonctionner.") : ""))
        }
        .confirmationDialog(L("Activer le Mode voyage ?"), isPresented: $confirmTravel, titleVisibility: .visible) {
            Button(L("Choisir où ranger l'archive…")) { owner = OwnerRequest(reason: L("Activer le Mode voyage")) { pick(.travelFolder) } }
        } message: { Text(travelText) }
        .ownerCheck($owner)
        .shareSheet($share)
    }

    private func pick(_ p: Picking) {
        picking = p
        // Après une boîte de confirmation, laisser le temps à iOS de la refermer.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { showPicker = true }
    }

    private var pickerTypes: [UTType] {
        switch picking {
        case .importFile: return [.commaSeparatedText, .json, UTType(filenameExtension: "1pux") ?? .data, .data]
        case .travelFolder: return [.folder]
        case .travelArchive: return [UTType(filenameExtension: "coffre-voyage") ?? .data, .data]
        }
    }

    private var travelText: String {
        guard let v = model.vault else { return "" }
        let p = v.travelPreview()
        if p.leaving.isEmpty { return L("Tous les coffres sont marqués sûrs pour le voyage : rien ne serait retiré. Change ce réglage dans chaque coffre.") }
        if p.keeping.isEmpty { return L("Marque d'abord au moins un coffre « sûr pour le voyage » (Réglages › Coffres et partage).") }
        return L("\(N(p.leaving.count, "\(p.leaving.count) coffre", "\(p.leaving.count) coffres")) et \(N(p.items, "\(p.items) élément", "\(p.items) éléments")) vont quitter tes appareils : \(p.leaving.map(\.name).joined(separator: ", ")). Range l'archive hors de cet appareil, par exemple dans pCloud.")
    }
}

// MARK: Sauvegardes

struct BackupsView: View {
    @EnvironmentObject var model: AppModel
    @State private var restoring: BackupInfo?
    @State private var share: SharedFile?
    @State private var working = false

    var body: some View {
        List {
            Section {
                Button {
                    working = true
                    Task { await model.backupNow(); working = false }
                } label: {
                    HStack { Label(L("Sauvegarder maintenant"), systemImage: "externaldrive.badge.plus"); Spacer(); if working { ProgressView() } }
                }
                .disabled(working)
            }
            let list = model.backups
            if list.isEmpty {
                Section { Text(L("Aucune sauvegarde pour l'instant.")).foregroundStyle(Theme.quiet) }
            } else {
                Section(N(list.count, "\(list.count) sauvegarde", "\(list.count) sauvegardes")) {
                    ForEach(list) { b in
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(b.date.formatted(date: .abbreviated, time: .shortened))
                                Text(ByteCountFormatter.string(fromByteCount: Int64(b.size), countStyle: .file)).font(.caption).foregroundStyle(Theme.quiet)
                            }
                            Spacer()
                            Menu {
                                Button(L("Restaurer…"), systemImage: "clock.arrow.circlepath") { restoring = b }
                                Button(L("Partager…"), systemImage: "square.and.arrow.up") { share = SharedFile(url: b.url, temporary: false) }
                                Button(L("Supprimer"), systemImage: "trash", role: .destructive) { model.deleteBackup(b) }
                            } label: { Image(systemName: "ellipsis").foregroundStyle(Theme.quiet).frame(width: 44, height: 44).contentShape(Rectangle()) }
                            .accessibilityLabel(L("Actions"))
                        }
                    }
                }
            }
        }
        .confirmationDialog(L("Restaurer cette sauvegarde ?"), isPresented: Binding(get: { restoring != nil }, set: { if !$0 { restoring = nil } }), titleVisibility: .visible) {
            Button(L("Restaurer"), role: .destructive) {
                if let b = restoring { Task { await model.restoreBackup(b) } }
                restoring = nil
            }
        } message: {
            Text(L("Le coffre actuel est d'abord sauvegardé, puis remplacé par celui du \(restoring?.date.formatted(date: .abbreviated, time: .shortened) ?? ""). Les modifications faites depuis sur tes autres appareils reviendront à la prochaine synchronisation."))
        }
        .shareSheet($share)
    }
}

// MARK: Journal d'activité

struct AuditLogView: View {
    @EnvironmentObject var model: AppModel
    @State private var share: SharedFile?
    @State private var query = ""

    var body: some View {
        let all = (model.vault?.auditLog ?? []).reversed()
        let q = query.trimmingCharacters(in: .whitespaces)
        let list = Array(all.filter { q.isEmpty || $0.title.localizedCaseInsensitiveContains(q) || $0.label.localizedCaseInsensitiveContains(q) || $0.device.localizedCaseInsensitiveContains(q) }.prefix(300))
        List(list) { e in
            VStack(alignment: .leading, spacing: 3) {
                HStack {
                    Text(e.label).font(.subheadline.weight(.semibold))
                    Spacer()
                    Text(e.date.formatted(.relative(presentation: .named))).font(.caption).foregroundStyle(Theme.quiet)
                }
                if !e.title.isEmpty || !e.detail.isEmpty {
                    Text([e.title, e.detail].filter { !$0.isEmpty }.joined(separator: " · ")).font(.subheadline).foregroundStyle(Theme.quiet).lineLimit(2)
                }
                if !e.device.isEmpty { Label(e.device, systemImage: "laptopcomputer.and.iphone").font(.caption).foregroundStyle(.tertiary) }
            }
            .padding(.vertical, 2)
        }
        .overlay { if list.isEmpty { ContentUnavailableView(L("Aucune activité"), systemImage: "list.bullet.clipboard") } }
        .searchable(text: $query, prompt: L("Rechercher dans le journal"))
        .navigationTitle(L("Journal d'activité"))
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button(L("Exporter"), systemImage: "square.and.arrow.up") { if let u = model.exportAudit() { share = SharedFile(url: u) } }
            }
        }
        .shareSheet($share)
    }
}

// MARK: Confirmation du propriétaire

/// Action sensible en attente de la confirmation du propriétaire.
struct OwnerRequest: Identifiable {
    let id = UUID()
    let reason: String
    let run: @MainActor () -> Void
}

extension View {
    /// Demande Face ID ou le mot de passe maître avant d'exécuter l'action.
    func ownerCheck(_ request: Binding<OwnerRequest?>) -> some View { modifier(OwnerCheckModifier(request: request)) }
}

private struct OwnerCheckModifier: ViewModifier {
    @EnvironmentObject var model: AppModel
    @Binding var request: OwnerRequest?
    @State private var asking: OwnerRequest?
    @State private var password = ""
    @State private var secretKey = ""
    @State private var failure: String?

    private var needsSecretKey: Bool {
        guard let id = model.vault?.secretKeyId else { return false }
        return failure != nil || Keychain.secretKey(id: id) == nil
    }

    func body(content: Content) -> some View {
        content
            .onChange(of: request?.id) { _, id in
                guard id != nil, let r = request else { return }
                request = nil
                Task { await start(r) }
            }
            .alert(L("Confirme que c'est toi"), isPresented: Binding(get: { asking != nil }, set: { if !$0 { asking = nil } }), presenting: asking) { r in
                SecureField(L("Mot de passe maître"), text: $password)
                if needsSecretKey { TextField(L("Clé secrète"), text: $secretKey).autocorrectionDisabled().textInputAutocapitalization(.characters) }
                Button(L("Confirmer")) { check(r) }
                Button(L("Annuler"), role: .cancel) { password = ""; secretKey = "" }
            } message: { r in Text(failure ?? r.reason) }
    }

    private func start(_ r: OwnerRequest) async {
        guard let v = model.vault else { return }
        try? await Task.sleep(for: .milliseconds(350))
        if model.canUseBiometry {
            var key = await Keychain.dataKey(reason: r.reason)
            let ok = OwnerCheck.matches(key, vaultKey: v.dataKeyForKeychain)
            if key != nil { Bytes.wipe(&key!) }
            guard model.vault === v else { return }
            if ok { r.run(); return }
        }
        guard model.vault === v else { return }
        password = ""; secretKey = ""; failure = nil
        asking = r
    }

    private func check(_ r: OwnerRequest) {
        let typed = password, sk = secretKey.trimmingCharacters(in: .whitespaces)
        password = ""; secretKey = ""
        asking = nil
        guard let v = model.vault else { return }
        let secret = sk.isEmpty ? v.secretKeyId.flatMap { Keychain.secretKey(id: $0) } : sk
        let check = v.passwordCheck
        Task {
            let why: String
            do {
                if try await check.verify(typed, secretKey: secret) {
                    try? await Task.sleep(for: .milliseconds(350))
                    if model.vault === v { r.run() }
                    return
                }
                why = L("Mot de passe maître incorrect.")
            } catch { why = error.readable }
            try? await Task.sleep(for: .milliseconds(350))
            guard model.vault === v else { return }
            failure = why
            asking = r
        }
    }
}
