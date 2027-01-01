import AppKit
import CoffreKit
import SwiftUI

/// Fenêtre de l'extension, au-dessus de Safari ou d'une app : déverrouillage, puis ce qui correspond au site.
public struct AutoFillView: View {
    static let size = NSSize(width: 420, height: 480)

    @EnvironmentObject var model: AutoFillModel
    @State private var password = ""
    @State private var query = ""
    /// Élément d'un autre site choisi malgré l'alerte : confirmation demandée avant de remplir.
    @State private var risky: Item?
    @FocusState private var focused: Bool

    /// Lue dans le paquet : `NSApp.applicationIconImage` interroge un service de macOS et peut bloquer la fenêtre.
    private static let icon = Bundle.main.url(forResource: "AppIcon", withExtension: "icns").flatMap(NSImage.init(contentsOf:)) ?? NSImage()

    public init() {}

    public var body: some View {
        VStack(spacing: 0) {
            header
            if !model.hasVault {
                message("lock.rectangle.stack", L("Aucun coffre à remplir"), L("Ouvre asukey et déverrouille ton coffre une fois, puis reviens ici."))
            } else if !model.unlocked {
                lock
            } else if case .register = model.request {
                message("person.badge.key", L("Clé d'accès non créée"), model.error ?? "")
            } else if let risky {
                confirm(risky)
            } else {
                list
            }
        }
        .frame(width: Self.size.width, height: Self.size.height)
        .background(Color(nsColor: .windowBackgroundColor))
    }

    private var title: String {
        let site = model.site
        switch model.request {
        case .register: return L("Nouvelle clé d'accès")
        case .code: return site.isEmpty ? L("Choisir un code") : L("Code pour \(site)")
        default: return site.isEmpty ? L("Remplir avec asukey") : L("Connexion à \(site)")
        }
    }

    private var header: some View {
        HStack(spacing: 10) {
            Image(nsImage: Self.icon).resizable().frame(width: 26, height: 26).accessibilityHidden(true)
            Text(title).font(.system(size: 14, weight: .semibold)).lineLimit(1).truncationMode(.middle)
            Spacer(minLength: 8)
            Button(L("Annuler")) { model.cancel() }
                .buttonStyle(.plain).foregroundStyle(.secondary).font(.system(size: 13))
                .keyboardShortcut(.cancelAction)
        }
        .padding(.horizontal, 18).frame(height: 54)
    }

    private func message(_ symbol: String, _ title: String, _ text: String) -> some View {
        VStack(spacing: 10) {
            Image(systemName: symbol).font(.system(size: 34, weight: .light)).foregroundStyle(.secondary)
            Text(title).font(.system(size: 16, weight: .semibold))
            Text(text).font(.system(size: 13)).foregroundStyle(.secondary).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
        }
        .padding(30).frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    // MARK: Verrouillé

    private var lock: some View {
        VStack(spacing: 14) {
            Spacer()
            Image(systemName: model.canUseBiometry ? "touchid" : "lock.fill").font(.system(size: 40, weight: .light)).foregroundStyle(Look.blue)
                .accessibilityHidden(true)
            Text(lockText).font(.system(size: 15, weight: .medium)).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
            VStack(spacing: 10) {
                if model.canUseBiometry {
                    Button(L("Utiliser Touch ID")) { Task { await model.unlockWithBiometry() } }.buttonStyle(PillButton(main: true))
                }
                HStack(spacing: 8) {
                    SecureField(L("Mot de passe maître"), text: $password).focused($focused).modifier(PillInput(focused: focused)).onSubmit(unlock)
                    Button(action: unlock) {
                        if model.busy { ProgressView().controlSize(.small) } else { Image(systemName: "arrow.right") }
                    }
                    .buttonStyle(PillButton(main: !model.canUseBiometry)).disabled(model.busy || password.isEmpty)
                    .accessibilityLabel(L("Déverrouiller"))
                }
            }
            .frame(width: 320).padding(.top, 6)
            .opacity(model.scanning ? 0 : 1).disabled(model.scanning).accessibilityHidden(model.scanning)
            errorText
            Spacer(); Spacer()
        }
        .padding(.horizontal, 30).frame(maxWidth: .infinity)
        .onAppear { if !model.canUseBiometry { focused = true } }
    }

    private var lockText: String {
        guard case .register(let c) = model.request else { return L("Déverrouille asukey pour remplir") }
        return c.userName.isEmpty ? L("asukey va garder une clé d'accès pour \(c.rpId)") : L("asukey va garder une clé d'accès pour \(c.userName) sur \(c.rpId)")
    }

    private func unlock() {
        let typed = password
        guard !typed.isEmpty else { return }
        password = ""
        Task { await model.unlock(password: typed) }
    }

    @ViewBuilder private var errorText: some View {
        if let e = model.error {
            Text(e).font(.system(size: 13)).foregroundStyle(Look.alert).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
        }
    }

    // MARK: Ouvert

    private var list: some View {
        let keys = model.passkeys
        let found = model.logins(query)
        return VStack(spacing: 10) {
            TextField(L("Rechercher"), text: $query).focused($focused).modifier(PillInput(focused: focused)).padding(.horizontal, 18)
                .onSubmit { if keys.isEmpty || !query.isEmpty, let first = found.suggested.first { pick(first) } }
            errorText.padding(.horizontal, 18)
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 2) {
                    if let hit = model.lookalike { alert(hit) }
                    if !keys.isEmpty && query.isEmpty {
                        section(L("Clés d'accès"))
                        ForEach(keys) { key in
                            Row(title: key.record.userName.isEmpty ? key.item.title : key.record.userName, detail: key.record.rpId, symbol: "person.badge.key.fill") {
                                model.sign(key.record)
                            }
                        }
                    }
                    if !found.suggested.isEmpty {
                        section(model.hosts.first.map { L("Pour \($0)") } ?? L("Suggestions"))
                        ForEach(found.suggested) { row($0) }
                    }
                    if !found.others.isEmpty {
                        section(found.suggested.isEmpty && keys.isEmpty ? L("Tous tes identifiants") : L("Autres identifiants"))
                        ForEach(found.others) { row($0) }
                    }
                    if keys.isEmpty && found.suggested.isEmpty && found.others.isEmpty {
                        Text(query.isEmpty ? L("Rien dans ton coffre pour ce site.") : L("Aucun résultat pour « \(query) »."))
                            .font(.system(size: 13)).foregroundStyle(.secondary).padding(18)
                    }
                }
                .padding(.horizontal, 10).padding(.bottom, 12)
            }
        }
        .onAppear { focused = true }
    }

    private func section(_ title: String) -> some View {
        Text(title).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary).padding(.horizontal, 12).padding(.top, 8).padding(.bottom, 2)
            .accessibilityAddTraits(.isHeader)
    }

    private func row(_ item: Item) -> some View {
        Row(title: item.title, detail: model.user(item).isEmpty ? item.host : model.user(item), symbol: nil) { pick(item) }
    }

    private func pick(_ item: Item) {
        if model.lookalike != nil { risky = item } else { model.choose(item) }
    }

    private func alert(_ hit: LookalikeHit) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(Look.alert)
            VStack(alignment: .leading, spacing: 3) {
                Text(L("Site peut-être trompeur")).font(.system(size: 13, weight: .semibold))
                Text(L("\(hit.message) Ne remplis rien si tu n'es pas sûr de l'adresse."))
                    .font(.system(size: 12.5)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }
        .padding(14).background(RoundedRectangle(cornerRadius: 20, style: .continuous).fill(Look.alert.opacity(0.1)))
        .accessibilityElement(children: .combine)
    }

    private func confirm(_ item: Item) -> some View {
        VStack(spacing: 12) {
            Spacer()
            Image(systemName: "exclamationmark.triangle.fill").font(.system(size: 34)).foregroundStyle(Look.alert).accessibilityHidden(true)
            Text(L("Remplir sur ce site ?")).font(.system(size: 16, weight: .semibold))
            Text(L("« \(item.title) » est enregistré pour \(item.host.isEmpty ? L("un autre usage") : item.host), pas pour \(model.site). Un site qui en imite un autre sert souvent à voler des mots de passe."))
                .font(.system(size: 13)).foregroundStyle(.secondary).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 8) {
                Button(L("Remplir quand même")) { model.choose(item) }.buttonStyle(PillButton())
                Button(L("Ne pas remplir")) { risky = nil }.buttonStyle(PillButton(main: true))
            }
            .padding(.top, 6)
            Spacer(); Spacer()
        }
        .padding(.horizontal, 30)
    }
}

/// Ligne pilule, surlignée au survol.
private struct Row: View {
    let title: String
    let detail: String
    /// nil : l'initiale du titre.
    let symbol: String?
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 12) {
                RoundedRectangle(cornerRadius: 9, style: .continuous).fill(Look.soft).frame(width: 32, height: 32).overlay {
                    if let symbol { Image(systemName: symbol).font(.system(size: 12, weight: .medium)) }
                    else { Text(title.first { $0.isLetter || $0.isNumber }.map { String($0).uppercased() } ?? "•").font(.system(size: 13, weight: .semibold)) }
                }
                .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 1) {
                    Text(title).font(.system(size: 14, weight: .medium)).lineLimit(1)
                    if !detail.isEmpty { Text(detail).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1) }
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 12).frame(height: 48)
            .background(Capsule().fill(hovering ? Look.soft : .clear))
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
    }
}
