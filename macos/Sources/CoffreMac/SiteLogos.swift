import AppKit
import CoffreKit
import ImageIO
import UniformTypeIdentifiers

/// Logos des sites, comme la version Windows : l'icône d'un site enregistré dans un élément est téléchargée directement
/// depuis ce site (jamais par un service tiers), puis gardée sur ce Mac. Seul le nom du site est demandé : aucune donnée
/// du coffre ne sort. Réglages › Confidentialité › Logos des sites.
@MainActor
final class SiteLogos {
    static let shared = SiteLogos()
    nonisolated static let settingKey = "siteLogos"

    private let images = NSCache<NSString, NSImage>()
    private var loading: [String: Task<Data?, Never>] = [:]
    /// Sites sans logo, ou injoignables : pas de nouvel essai avant cette date.
    private var pause: [String: Date] = [:]
    private let loader = LogoLoader()

    private var enabled: Bool { UserDefaults.standard.object(forKey: Self.settingKey) as? Bool ?? true }

    private init() { images.countLimit = 400 }

    /// Logo déjà chargé, lisible sans attendre.
    func cached(_ host: String) -> NSImage? { images.object(forKey: host as NSString) }

    /// Logo du site, depuis la mémoire, le disque ou le site lui-même ; nil s'il n'y en a pas d'utilisable.
    func logo(for host: String) async -> NSImage? {
        guard enabled, SiteIcons.isPublicHost(host) else { return nil }
        if let image = cached(host) { return image }
        if let until = pause[host], until > Date() { return nil }
        let task = loading[host] ?? Task { [loader] in await loader.load(host) }
        loading[host] = task
        let data = await task.value
        if loading[host] == task { loading[host] = nil }
        // Annulé au verrouillage : rien n'est retenu, le logo sera redemandé plus tard.
        guard enabled, !task.isCancelled else { return nil }
        if let image = cached(host) { return image }
        guard let data, let image = NSImage(data: data) else {
            pause[host] = Date().addingTimeInterval(600)
            return nil
        }
        images.setObject(image, forKey: host as NSString)
        return image
    }

    /// Coffre verrouillé : arrête les téléchargements en cours et libère les images en mémoire. Le dossier reste.
    func suspend() {
        loading.values.forEach { $0.cancel() }
        loading = [:]
        images.removeAllObjects()
    }

    /// Option désactivée : oublie tout et vide le dossier.
    func clear() {
        loading.values.forEach { $0.cancel() }
        loading = [:]
        images.removeAllObjects()
        pause = [:]
        Task { [loader] in await loader.clear() }
    }
}

/// Lecture du dossier des logos et téléchargements, hors du fil principal. Quatre sites au plus en même temps.
private actor LogoLoader {
    private enum Answer { case found(Data), none, unreachable }

    private var free = 4
    private var waiting: [CheckedContinuation<Void, Never>] = []

    private let session: URLSession = {
        // Aucun cookie, aucun cache partagé, aucun identifiant : seulement la page d'accueil et l'icône du site.
        let c = URLSessionConfiguration.ephemeral
        c.httpCookieStorage = nil
        c.httpShouldSetCookies = false
        c.urlCredentialStorage = nil
        c.urlCache = nil
        c.timeoutIntervalForRequest = 8
        c.timeoutIntervalForResource = 15
        c.httpAdditionalHeaders = [
            "User-Agent": "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) asukey",
            "Accept": "text/html,image/webp,image/png,image/*;q=0.8,*/*;q=0.5",
        ]
        return URLSession(configuration: c, delegate: PublicRedirects(), delegateQueue: nil)
    }()

    private static let folder = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        .appendingPathComponent(Bundle.main.bundleIdentifier ?? "dev.sierrda.asukey", isDirectory: true)
        .appendingPathComponent("Logos", isDirectory: true)

    func clear() { try? FileManager.default.removeItem(at: Self.folder) }

    /// Image prête à afficher (PNG carré). Un fichier vide veut dire « ce site n'a pas de logo ».
    func load(_ host: String) async -> Data? {
        let file = Self.folder.appendingPathComponent(SiteIcons.cacheName(host))
        let kept = try? Data(contentsOf: file)
        let date = (try? FileManager.default.attributesOfItem(atPath: file.path))?[.modificationDate] as? Date
        if let kept, let date, Date().timeIntervalSince(date) < (kept.isEmpty ? SiteIcons.retryMissing : SiteIcons.refresh) {
            return kept.isEmpty ? nil : kept
        }
        await enter()
        defer { leave() }
        guard !Task.isCancelled else { return nil }
        let answer = await fetch(host)
        guard !Task.isCancelled else { return nil }
        let old = kept.flatMap { $0.isEmpty ? nil : $0 }
        switch answer {
        case .found(let data): write(data, to: file); return data
        case .none: write(old ?? Data(), to: file); return old
        case .unreachable: return old                                   // hors ligne : rien n'est retenu
        }
    }

    private func write(_ data: Data, to file: URL) {
        try? FileManager.default.createDirectory(at: Self.folder, withIntermediateDirectories: true)
        try? data.write(to: file, options: .atomic)
    }

    private func enter() async {
        if free > 0 { free -= 1; return }
        await withCheckedContinuation { waiting.append($0) }
    }

    private func leave() {
        if waiting.isEmpty { free += 1 } else { waiting.removeFirst().resume() }
    }

    // MARK: Téléchargement

    /// Icônes annoncées par la page d'accueil, puis /apple-touch-icon.png, puis /favicon.ico.
    private func fetch(_ host: String) async -> Answer {
        guard let home = URL(string: "https://\(host)/") else { return .none }
        var candidates: [URL] = []
        var reached = false
        if let (data, http) = await get(home, limit: SiteIcons.maxPageBytes, truncate: true) {
            reached = true
            if (200..<300).contains(http.statusCode), (http.value(forHTTPHeaderField: "Content-Type") ?? "text/html").contains("html") {
                let html = String(decoding: data, as: UTF8.self)
                let head = html.range(of: "</head>", options: .caseInsensitive).map { String(html[..<$0.lowerBound]) } ?? html
                let page = http.url ?? home
                candidates = Array(SiteIcons.parseIcons(head, page: page).prefix(4))
                if page.host != home.host { candidates += Self.usual(page) }
            }
        }
        candidates += Self.usual(home)
        var seen = Set<URL>()
        for url in candidates where seen.insert(url).inserted {
            guard !Task.isCancelled else { return .unreachable }
            guard let (data, http) = await get(url, limit: SiteIcons.maxBytes, truncate: false) else { continue }
            reached = true
            if (200..<300).contains(http.statusCode), let tile = SiteTile.make(data) { return .found(tile) }
        }
        if reached { return .none }
        // Le coffre retient « site.fr » pour « www.site.fr » : certains sites ne répondent qu'avec www.
        return host.hasPrefix("www.") ? .unreachable : await fetch("www." + host)
    }

    private static func usual(_ page: URL) -> [URL] {
        ["/apple-touch-icon.png", "/favicon.ico"].compactMap { URL(string: $0, relativeTo: page)?.absoluteURL }
    }

    private func get(_ url: URL, limit: Int, truncate: Bool) async -> (Data, HTTPURLResponse)? {
        guard await PublicRedirects.allowed(url), let (bytes, response) = try? await session.bytes(from: url),
              let http = response as? HTTPURLResponse else { return nil }
        var data = Data()
        do {
            for try await byte in bytes {
                if data.count == limit {
                    bytes.task.cancel()
                    return truncate ? (data, http) : (Data(), http)
                }
                data.append(byte)
            }
        } catch { return nil }
        return (data, http)
    }
}

/// Jamais d'adresse du réseau local, même si le nom ou une redirection y mène ; https seulement.
private final class PublicRedirects: NSObject, URLSessionTaskDelegate {
    static func allowed(_ url: URL) async -> Bool {
        guard url.scheme == "https", let host = url.host, SiteIcons.isPublicHost(host) else { return false }
        return await withCheckedContinuation { done in
            DispatchQueue.global(qos: .utility).async { done.resume(returning: SiteIcons.resolvesToPublicAddress(host)) }
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest) async -> URLRequest? {
        guard let url = request.url, await Self.allowed(url) else { return nil }
        return request
    }
}

/// Met une icône de site au format des tuiles : carré de 128 pixels. Une icône pleine remplit la tuile ; un dessin
/// détouré est posé sur du blanc avec une marge, pour rester lisible en sombre comme sur la sélection bleue.
private enum SiteTile {
    static let side = 128

    static func make(_ data: Data) -> Data? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil), let image = best(source),
              let context = CGContext(data: nil, width: side, height: side, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return nil }
        let full = CGFloat(side)
        let longest = CGFloat(max(image.width, image.height))
        let square = abs(image.width - image.height) <= 2
        var fit = full
        if !square || hasClearCorner(image) { fit = full * 0.78 }
        // Une toute petite icône n'est pas étirée jusqu'au flou.
        fit = min(fit, max(longest * 2.5, full * 0.5))
        let w = CGFloat(image.width) / longest * fit, h = CGFloat(image.height) / longest * fit
        context.setFillColor(CGColor(red: 1, green: 1, blue: 1, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: full, height: full))
        context.interpolationQuality = .high
        context.draw(image, in: CGRect(x: (full - w) / 2, y: (full - h) / 2, width: w, height: h))
        guard let tile = context.makeImage() else { return nil }
        let out = NSMutableData()
        guard let target = CGImageDestinationCreateWithData(out, UTType.png.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(target, tile, nil)
        return CGImageDestinationFinalize(target) ? out as Data : nil
    }

    /// La plus grande image du fichier (un .ico en contient plusieurs), entre 16 et 4096 pixels de côté.
    private static func best(_ source: CGImageSource) -> CGImage? {
        let sizes = (0..<min(CGImageSourceGetCount(source), 32)).compactMap { i -> (index: Int, width: Int)? in
            guard let p = CGImageSourceCopyPropertiesAtIndex(source, i, nil) as? [CFString: Any],
                  let w = p[kCGImagePropertyPixelWidth] as? Int, let h = p[kCGImagePropertyPixelHeight] as? Int,
                  min(w, h) >= 16, max(w, h) <= 4096 else { return nil }
            return (i, w)
        }
        guard let top = sizes.max(by: { $0.width < $1.width }) else { return nil }
        let options: [CFString: Any] = [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceThumbnailMaxPixelSize: 256]
        return CGImageSourceCreateThumbnailAtIndex(source, top.index, options as CFDictionary)
    }

    /// Vrai si un des quatre coins laisse voir le fond.
    private static func hasClearCorner(_ image: CGImage) -> Bool {
        let n = 16
        var pixels = [UInt8](repeating: 0, count: n * n)
        let drawn = pixels.withUnsafeMutableBytes { buffer -> Bool in
            guard let c = CGContext(data: buffer.baseAddress, width: n, height: n, bitsPerComponent: 8, bytesPerRow: n,
                                    space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.alphaOnly.rawValue) else { return false }
            c.draw(image, in: CGRect(x: 0, y: 0, width: n, height: n))
            return true
        }
        return drawn && [0, n - 1, n * (n - 1), n * n - 1].contains { pixels[$0] < 128 }
    }
}
