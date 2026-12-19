import AppKit
import AuthenticationServices
import CoffreKit
import SwiftUI

/// Interface de l'extension : déverrouillage, puis identifiants (et clés d'accès) du site.
public struct AutoFillView: View {
    @EnvironmentObject var model: AutoFillModel
    @State private var password = ""
    @State private var query = ""
    @FocusState private var focused: Bool

    public init() {}

    public var body: some View {
        NavigationStack {
            Group {
                if !model.hasVault {
                    VStack(spacing: 12) {
                        Image(systemName: "lock.rectangle.stack").font(.system(size: 40)).foregroundStyle(.secondary)
                        Text("Aucun coffre").font(.title3.weight(.semibold))
                        Text("Ouvre l'app asukey et choisis ton coffre, puis reviens ici.")
                            .foregroundStyle(.secondary).multilineTextAlignment(.center)
                    }
                    .padding()
                } else if model.unlocked {
                    list
                } else {
                    lock
                }
            }
            .frame(minWidth: 360, minHeight: 420)
            .navigationTitle("asukey")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Annuler", role: .cancel) { model.cancel() }
                }
            }
        }
    }

    private var lock: some View {
        VStack(spacing: 18) {
            Spacer()
            Image(systemName: "lock.shield.fill")
                .font(.system(size: 48))
                .foregroundStyle(Color(red: 5 / 255, green: 112 / 255, blue: 235 / 255))
            Text("asukey est verrouillé").font(.title3.weight(.semibold))
            if let h = model.hosts.first {
                Text("Remplir pour \(h)").foregroundStyle(.secondary)
            }
            if model.canUseBiometry {
                Button {
                    Task { await model.unlockWithBiometry() }
                } label: {
                    Label("Déverrouiller avec Touch ID", systemImage: "touchid")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.large)
            }
            SecureField("Mot de passe maître", text: $password)
                .focused($focused)
                .textFieldStyle(.roundedBorder)
                .onSubmit { Task { await model.unlock(password: password); password = "" } }
            Button {
                Task { await model.unlock(password: password); password = "" }
            } label: {
                if model.busy { ProgressView() } else { Text("Déverrouiller") }
            }
            .disabled(model.busy || password.isEmpty)
            if let e = model.error {
                Text(e).font(.callout).foregroundStyle(.red).multilineTextAlignment(.center)
            }
            Spacer()
        }
        .padding(22)
        .onAppear { if !model.canUseBiometry { focused = true } }
    }

    private var list: some View {
        let q = query.trimmingCharacters(in: .whitespaces)
        let pairs = AutoFillMatch.passwordItems(from: model.items, hosts: model.hosts)
        let suggested = filter(pairs.suggested, q: q)
        let others = filter(pairs.others, q: q)
        let passkeys = model.passkeyCandidates()
        return List {
            if !passkeys.isEmpty {
                Section("Clés d'accès") {
                    ForEach(Array(passkeys.enumerated()), id: \.offset) { _, pair in
                        Button { model.fillPasskey(pair.record) } label: {
                            Label {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(pair.record.userName.isEmpty ? pair.item.title : pair.record.userName)
                                        .foregroundStyle(.primary)
                                    Text(pair.record.rpId).font(.caption).foregroundStyle(.secondary)
                                }
                            } icon: {
                                Image(systemName: "person.badge.key.fill")
                            }
                        }
                    }
                }
            }
            if !suggested.isEmpty {
                Section(model.hosts.first.map { "Pour \($0)" } ?? "Suggestions") {
                    ForEach(suggested) { row($0) }
                }
            }
            Section(suggested.isEmpty ? "Identifiants" : "Autres identifiants") {
                ForEach(others) { row($0) }
            }
        }
        .searchable(text: $query, prompt: "Rechercher")
    }

    private func filter(_ items: [Item], q: String) -> [Item] {
        guard !q.isEmpty else { return items }
        return items.filter {
            [$0.title, model.user($0), $0.host].contains { $0.localizedCaseInsensitiveContains(q) }
        }
    }

    private func row(_ item: Item) -> some View {
        Button { model.fillPassword(item) } label: {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).foregroundStyle(.primary).lineLimit(1)
                    Text(model.user(item).isEmpty ? item.host : model.user(item))
                        .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
                Spacer()
                Image(systemName: "arrow.up.forward.app")
            }
        }
    }
}
