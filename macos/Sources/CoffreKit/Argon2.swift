import Foundation

/// Argon2id (RFC 9106, version 0x13). Portage direct d'Argon2.cs : même résultat, vérifié par les tests
/// (vecteurs produits par l'implémentation de référence). Les voies (lanes) sont calculées en parallèle.
public enum Argon2 {
    private static let blockWords = 128   // 1 024 octets
    private static let syncPoints = 4

    public static func hashId(password: [UInt8], salt: [UInt8], memoryKiB: Int, iterations: Int, parallelism: Int, tagLength: Int = 32) -> [UInt8] {
        precondition(parallelism >= 1 && parallelism <= 255 && iterations >= 1 && memoryKiB >= 8 * parallelism && tagLength >= 4 && salt.count >= 8)
        let type: UInt32 = 2 // Argon2id

        var h = Blake2b(outLen: 64)
        h.updateLE32(UInt32(parallelism)); h.updateLE32(UInt32(tagLength)); h.updateLE32(UInt32(memoryKiB))
        h.updateLE32(UInt32(iterations)); h.updateLE32(0x13); h.updateLE32(type)
        h.updateLE32(UInt32(password.count)); h.update(password)
        h.updateLE32(UInt32(salt.count)); h.update(salt)
        h.updateLE32(0); h.updateLE32(0) // ni secret ni données associées
        let h0 = h.final()

        let segmentLength = memoryKiB / (syncPoints * parallelism)
        let laneLength = segmentLength * syncPoints
        let blockCount = laneLength * parallelism
        let memory = UnsafeMutablePointer<UInt64>.allocate(capacity: blockCount * blockWords)
        memory.initialize(repeating: 0, count: blockCount * blockWords)
        defer {
            memory.update(repeating: 0, count: blockCount * blockWords)
            memory.deallocate()
        }

        var seed = h0 + [UInt8](repeating: 0, count: 8)
        for l in 0..<parallelism {
            for j in 0..<2 {
                writeLE32(&seed, 64, UInt32(j))
                writeLE32(&seed, 68, UInt32(l))
                let block = hashLong(seed, 1024)
                let off = (l * laneLength + j) * blockWords
                for k in 0..<blockWords { memory[off + k] = readLE64(block, k * 8) }
            }
        }

        let ctx = Ctx(memory: memory, laneLength: laneLength, segmentLength: segmentLength, lanes: parallelism, blockCount: blockCount, passes: iterations)
        for pass in 0..<iterations {
            for slice in 0..<syncPoints {
                if parallelism == 1 {
                    fillSegment(ctx, pass: pass, lane: 0, slice: slice)
                } else {
                    DispatchQueue.concurrentPerform(iterations: parallelism) { lane in
                        fillSegment(ctx, pass: pass, lane: lane, slice: slice)
                    }
                }
            }
        }

        var final = [UInt64](repeating: 0, count: blockWords)
        for l in 0..<parallelism {
            let off = (l * laneLength + laneLength - 1) * blockWords
            for k in 0..<blockWords { final[k] ^= memory[off + k] }
        }
        var finalBytes = [UInt8](repeating: 0, count: 1024)
        for k in 0..<blockWords { writeLE64(&finalBytes, k * 8, final[k]) }
        let tag = hashLong(finalBytes, tagLength)
        Bytes.wipe(&finalBytes)
        return tag
    }

    /// Les voies d'Argon2 écrivent des zones distinctes de `memory` : le partage entre files est voulu.
    private struct Ctx: @unchecked Sendable {
        let memory: UnsafeMutablePointer<UInt64>
        let laneLength: Int
        let segmentLength: Int
        let lanes: Int
        let blockCount: Int
        let passes: Int
    }

    @inline(__always) private static func writeLE32(_ b: inout [UInt8], _ at: Int, _ v: UInt32) {
        b[at] = UInt8(v & 0xff); b[at + 1] = UInt8((v >> 8) & 0xff); b[at + 2] = UInt8((v >> 16) & 0xff); b[at + 3] = UInt8((v >> 24) & 0xff)
    }

    @inline(__always) private static func writeLE64(_ b: inout [UInt8], _ at: Int, _ v: UInt64) {
        var w = v
        for i in 0..<8 { b[at + i] = UInt8(w & 0xff); w >>= 8 }
    }

    @inline(__always) private static func readLE64(_ b: [UInt8], _ at: Int) -> UInt64 {
        var w: UInt64 = 0
        for i in 0..<8 { w |= UInt64(b[at + i]) << (8 * UInt64(i)) }
        return w
    }

    /// H' : hachage de longueur variable (RFC 9106, 3.3).
    static func hashLong(_ input: [UInt8], _ t: Int) -> [UInt8] {
        let lenPrefix: [UInt8] = [UInt8(t & 0xff), UInt8((t >> 8) & 0xff), UInt8((t >> 16) & 0xff), UInt8((t >> 24) & 0xff)]
        if t <= 64 {
            var b = Blake2b(outLen: t); b.update(lenPrefix); b.update(input)
            return b.final()
        }
        let r = (t + 31) / 32 - 2
        var first = Blake2b(outLen: 64); first.update(lenPrefix); first.update(input)
        var v = first.final()
        var out = Array(v[0..<32])
        if r >= 2 {
            for _ in 2...r {
                v = Blake2b.hash(64, v)
                out += v[0..<32]
            }
        }
        out += Blake2b.hash(t - 32 * r, v)
        return out
    }

    private static func fillSegment(_ c: Ctx, pass: Int, lane: Int, slice: Int) {
        let mem = c.memory
        let dataIndependent = pass == 0 && slice < syncPoints / 2 // Argon2id
        var address = [UInt64](repeating: 0, count: blockWords)
        var input = [UInt64](repeating: 0, count: blockWords)
        let zero = [UInt64](repeating: 0, count: blockWords)
        if dataIndependent {
            input[0] = UInt64(pass); input[1] = UInt64(lane); input[2] = UInt64(slice)
            input[3] = UInt64(c.blockCount); input[4] = UInt64(c.passes); input[5] = 2
        }
        var start = 0
        if pass == 0 && slice == 0 {
            start = 2
            if dataIndependent { nextAddresses(&address, &input, zero) }
        }
        var current = lane * c.laneLength + slice * c.segmentLength + start
        var prev = current % c.laneLength == 0 ? current + c.laneLength - 1 : current - 1

        var i = start
        while i < c.segmentLength {
            if current % c.laneLength == 1 { prev = current - 1 }
            let pseudo: UInt64
            if dataIndependent {
                if i % blockWords == 0 { nextAddresses(&address, &input, zero) }
                pseudo = address[i % blockWords]
            } else {
                pseudo = mem[prev * blockWords]
            }
            var refLane = Int((pseudo >> 32) % UInt64(c.lanes))
            if pass == 0 && slice == 0 { refLane = lane }
            let sameLane = refLane == lane
            let refArea: Int
            if pass == 0 {
                refArea = sameLane ? slice * c.segmentLength + i - 1 : slice * c.segmentLength + (i == 0 ? -1 : 0)
            } else {
                refArea = sameLane ? c.laneLength - c.segmentLength + i - 1 : c.laneLength - c.segmentLength + (i == 0 ? -1 : 0)
            }
            let j1 = pseudo & 0xFFFF_FFFF
            let x = (j1 &* j1) >> 32
            let y = (UInt64(refArea) &* x) >> 32
            let relative = UInt64(refArea) &- 1 &- y
            let startPos: UInt64 = (pass != 0 && slice != syncPoints - 1) ? UInt64((slice + 1) * c.segmentLength) : 0
            let refIndex = Int((startPos &+ relative) % UInt64(c.laneLength))
            let refBlock = refLane * c.laneLength + refIndex
            compress(mem + prev * blockWords, mem + refBlock * blockWords, mem + current * blockWords, withXor: pass != 0)
            i += 1; current += 1; prev += 1
        }
    }

    private static func nextAddresses(_ address: inout [UInt64], _ input: inout [UInt64], _ zero: [UInt64]) {
        input[6] = input[6] &+ 1
        var tmp = [UInt64](repeating: 0, count: blockWords)
        zero.withUnsafeBufferPointer { z in
            input.withUnsafeBufferPointer { inp in
                tmp.withUnsafeMutableBufferPointer { t in
                    compress(UnsafeMutablePointer(mutating: z.baseAddress!), UnsafeMutablePointer(mutating: inp.baseAddress!), t.baseAddress!, withXor: false)
                }
            }
            tmp.withUnsafeBufferPointer { t in
                address.withUnsafeMutableBufferPointer { a in
                    compress(UnsafeMutablePointer(mutating: z.baseAddress!), UnsafeMutablePointer(mutating: t.baseAddress!), a.baseAddress!, withXor: false)
                }
            }
        }
    }

    /// Fonction de compression G (bloc de 1 024 octets) : out (^)= P(x ^ y) ^ (x ^ y).
    private static func compress(_ x: UnsafeMutablePointer<UInt64>, _ y: UnsafeMutablePointer<UInt64>, _ out: UnsafeMutablePointer<UInt64>, withXor: Bool) {
        var r = [UInt64](repeating: 0, count: 128)
        var q = [UInt64](repeating: 0, count: 128)
        for k in 0..<128 { r[k] = x[k] ^ y[k]; q[k] = r[k] }
        q.withUnsafeMutableBufferPointer { qb in
            let v = qb.baseAddress!
            for row in 0..<8 {
                let b = row * 16
                permute(v, b, b + 1, b + 2, b + 3, b + 4, b + 5, b + 6, b + 7, b + 8, b + 9, b + 10, b + 11, b + 12, b + 13, b + 14, b + 15)
            }
            for col in 0..<8 {
                let b = col * 2
                permute(v, b, b + 1, b + 16, b + 17, b + 32, b + 33, b + 48, b + 49, b + 64, b + 65, b + 80, b + 81, b + 96, b + 97, b + 112, b + 113)
            }
        }
        if withXor { for k in 0..<128 { out[k] ^= q[k] ^ r[k] } }
        else { for k in 0..<128 { out[k] = q[k] ^ r[k] } }
    }

    @inline(__always) private static func permute(_ v: UnsafeMutablePointer<UInt64>, _ v0: Int, _ v1: Int, _ v2: Int, _ v3: Int, _ v4: Int, _ v5: Int, _ v6: Int, _ v7: Int,
                                                  _ v8: Int, _ v9: Int, _ v10: Int, _ v11: Int, _ v12: Int, _ v13: Int, _ v14: Int, _ v15: Int) {
        gb(v, v0, v4, v8, v12); gb(v, v1, v5, v9, v13); gb(v, v2, v6, v10, v14); gb(v, v3, v7, v11, v15)
        gb(v, v0, v5, v10, v15); gb(v, v1, v6, v11, v12); gb(v, v2, v7, v8, v13); gb(v, v3, v4, v9, v14)
    }

    @inline(__always) private static func fBlaMka(_ x: UInt64, _ y: UInt64) -> UInt64 {
        x &+ y &+ 2 &* (x & 0xFFFF_FFFF) &* (y & 0xFFFF_FFFF)
    }

    @inline(__always) private static func rotr(_ x: UInt64, _ n: UInt64) -> UInt64 { (x >> n) | (x << (64 - n)) }

    @inline(__always) private static func gb(_ v: UnsafeMutablePointer<UInt64>, _ a: Int, _ b: Int, _ c: Int, _ d: Int) {
        v[a] = fBlaMka(v[a], v[b]); v[d] = rotr(v[d] ^ v[a], 32)
        v[c] = fBlaMka(v[c], v[d]); v[b] = rotr(v[b] ^ v[c], 24)
        v[a] = fBlaMka(v[a], v[b]); v[d] = rotr(v[d] ^ v[a], 16)
        v[c] = fBlaMka(v[c], v[d]); v[b] = rotr(v[b] ^ v[c], 63)
    }
}
