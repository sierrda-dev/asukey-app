#if canImport(Compression)
import Compression
#endif
import Foundation

/// Archives zip sans outil externe (iPhone, où « ditto » n'existe pas) : écriture sans compression (méthode 0,
/// comme les pièces jointes dans les sauvegardes Windows), lecture des méthodes 0 et 8 (deflate, utilisée par
/// les exports .1pux et les sauvegardes Windows). Pas de zip64 : 4 Go au plus, largement assez pour un coffre.
enum ZipLite {
    // MARK: Écriture

    static func create(from folder: URL, to zip: URL) throws {
        let fm = FileManager.default
        let base = folder.standardizedFileURL.path
        var files: [(name: String, url: URL)] = []
        if let e = fm.enumerator(at: folder, includingPropertiesForKeys: [.isRegularFileKey], options: []) {
            for case let f as URL in e {
                guard (try? f.resourceValues(forKeys: [.isRegularFileKey]))?.isRegularFile == true else { continue }
                var rel = f.standardizedFileURL.path
                if rel.hasPrefix(base) { rel = String(rel.dropFirst(base.count)) }
                while rel.hasPrefix("/") { rel.removeFirst() }
                guard !rel.isEmpty else { continue }
                files.append((rel, f))
            }
        }
        files.sort { $0.name < $1.name }

        var out = Data()
        var central = Data()
        let (time, date) = dosStamp(Date())
        for f in files {
            let content = try Data(contentsOf: f.url)
            guard content.count < Int(UInt32.max), out.count < Int(UInt32.max) else { throw VaultError("ZIP", L("Archive trop volumineuse")) }
            let name = Data(f.name.utf8)
            let crc = crc32(content)
            let offset = UInt32(out.count)
            // En-tête local
            out.le32(0x0403_4B50); out.le16(20); out.le16(0x0800); out.le16(0)
            out.le16(time); out.le16(date); out.le32(crc)
            out.le32(UInt32(content.count)); out.le32(UInt32(content.count))
            out.le16(UInt16(name.count)); out.le16(0)
            out.append(name); out.append(content)
            // Entrée du répertoire central
            central.le32(0x0201_4B50); central.le16(20); central.le16(20); central.le16(0x0800); central.le16(0)
            central.le16(time); central.le16(date); central.le32(crc)
            central.le32(UInt32(content.count)); central.le32(UInt32(content.count))
            central.le16(UInt16(name.count)); central.le16(0); central.le16(0); central.le16(0); central.le16(0)
            central.le32(0); central.le32(offset)
            central.append(name)
        }
        let cdOffset = UInt32(out.count)
        out.append(central)
        out.le32(0x0605_4B50); out.le16(0); out.le16(0)
        out.le16(UInt16(files.count)); out.le16(UInt16(files.count))
        out.le32(UInt32(central.count)); out.le32(cdOffset); out.le16(0)
        try? fm.removeItem(at: zip)
        try out.write(to: zip, options: [.atomic])
    }

    // MARK: Lecture

    static func extract(_ zip: URL, to dir: URL) throws {
        let bytes = [UInt8](try Data(contentsOf: zip))
        func bad() -> VaultError { VaultError("ZIP", L("Archive zip illisible")) }
        func u16(_ o: Int) throws -> Int {
            guard o >= 0, o + 2 <= bytes.count else { throw bad() }
            return Int(bytes[o]) | Int(bytes[o + 1]) << 8
        }
        func u32(_ o: Int) throws -> Int {
            guard o >= 0, o + 4 <= bytes.count else { throw bad() }
            return Int(bytes[o]) | Int(bytes[o + 1]) << 8 | Int(bytes[o + 2]) << 16 | Int(bytes[o + 3]) << 24
        }
        // Fin du répertoire central : cherchée depuis la fin (commentaire de 64 Ko au plus).
        guard bytes.count >= 22 else { throw bad() }
        var eocd = -1
        var i = bytes.count - 22
        let stop = max(0, bytes.count - 22 - 65_535)
        while i >= stop {
            if bytes[i] == 0x50 && bytes[i + 1] == 0x4B && bytes[i + 2] == 0x05 && bytes[i + 3] == 0x06 { eocd = i; break }
            i -= 1
        }
        guard eocd >= 0 else { throw bad() }
        let count = try u16(eocd + 10)
        var p = try u32(eocd + 16)
        let fm = FileManager.default
        let root = dir.standardizedFileURL
        for _ in 0..<count {
            guard try u32(p) == 0x0201_4B50 else { throw bad() }
            let method = try u16(p + 10)
            let crc = try UInt32(u32(p + 16))
            let csize = try u32(p + 20)
            let usize = try u32(p + 24)
            let nlen = try u16(p + 28), elen = try u16(p + 30), clen = try u16(p + 32)
            let local = try u32(p + 42)
            guard p + 46 + nlen <= bytes.count else { throw bad() }
            let name = String(decoding: bytes[(p + 46)..<(p + 46 + nlen)], as: UTF8.self).replacingOccurrences(of: "\\", with: "/")
            p += 46 + nlen + elen + clen

            // Jamais d'écriture hors du dossier d'extraction.
            let parts = name.split(separator: "/")
            guard !name.hasPrefix("/"), !parts.contains(".."), !parts.isEmpty else { continue }
            let target = root.appendingPathComponent(parts.joined(separator: "/"))
            if name.hasSuffix("/") { try fm.createDirectory(at: target, withIntermediateDirectories: true); continue }

            guard try u32(local) == 0x0403_4B50 else { throw bad() }
            let start = try local + 30 + u16(local + 26) + u16(local + 28)
            guard start + csize <= bytes.count, usize <= 1_073_741_824 else { throw bad() }
            let packed = Array(bytes[start..<(start + csize)])
            let content: [UInt8]
            switch method {
            case 0: content = packed
            case 8: content = try inflate(packed, size: usize)
            default: throw VaultError("ZIP", L("Méthode de compression non prise en charge (\(method))"))
            }
            guard content.count == usize, crc32(Data(content)) == crc else { throw VaultError("ZIP", L("Archive zip abîmée (\(name))")) }
            try fm.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Data(content).write(to: target, options: [.atomic])
        }
    }

    /// Deflate brut (RFC 1951) avec le framework Compression d'Apple (COMPRESSION_ZLIB = deflate sans en-tête).
    private static func inflate(_ src: [UInt8], size: Int) throws -> [UInt8] {
        if size == 0 { return [] }
        #if canImport(Compression)
        var dst = [UInt8](repeating: 0, count: size)
        let n = dst.withUnsafeMutableBufferPointer { d in
            src.withUnsafeBufferPointer { s in
                compression_decode_buffer(d.baseAddress!, size, s.baseAddress!, src.count, nil, COMPRESSION_ZLIB)
            }
        }
        guard n == size else { throw VaultError("ZIP", L("Archive zip abîmée (décompression)")) }
        return dst
        #else
        throw VaultError("ZIP", L("Décompression non disponible sur cet appareil"))
        #endif
    }

    // MARK: Outils

    private static let table: [UInt32] = (0..<256).map { n -> UInt32 in
        var c = UInt32(n)
        for _ in 0..<8 { c = (c & 1) != 0 ? 0xEDB8_8320 ^ (c >> 1) : c >> 1 }
        return c
    }

    static func crc32(_ data: Data) -> UInt32 {
        var c: UInt32 = 0xFFFF_FFFF
        for b in data { c = table[Int((c ^ UInt32(b)) & 0xFF)] ^ (c >> 8) }
        return c ^ 0xFFFF_FFFF
    }

    private static func dosStamp(_ d: Date) -> (UInt16, UInt16) {
        let c = Calendar(identifier: .gregorian).dateComponents(in: .current, from: d)
        let time = UInt16(((c.hour ?? 0) << 11) | ((c.minute ?? 0) << 5) | ((c.second ?? 0) / 2))
        let date = UInt16((max(0, (c.year ?? 1980) - 1980) << 9) | ((c.month ?? 1) << 5) | (c.day ?? 1))
        return (time, date)
    }
}

private extension Data {
    mutating func le16(_ v: UInt16) { append(UInt8(v & 0xFF)); append(UInt8(v >> 8)) }
    mutating func le32(_ v: UInt32) { for s in stride(from: 0, to: 32, by: 8) { append(UInt8((v >> UInt32(s)) & 0xFF)) } }
}
