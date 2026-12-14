using System.Buffers.Binary;
using System.Numerics;

namespace Asukey.Core.Crypto;

public enum Argon2Type { Argon2d = 0, Argon2i = 1, Argon2id = 2 }

/// <summary>
/// Argon2 version 1.3 (RFC 9106). Implémentation de référence en C#, validée contre hash-wasm
/// (voir les tests). Les voies (lanes) d'une même tranche sont calculées en parallèle.
/// </summary>
public static class Argon2
{
    private const int BlockWords = 128;        // 1 024 octets
    private const int SyncPoints = 4;

    public static byte[] Hash(Argon2Type type, ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt,
        int memoryKiB, int iterations, int parallelism, int tagLength = 32,
        ReadOnlySpan<byte> secret = default, ReadOnlySpan<byte> associatedData = default)
    {
        if (parallelism is < 1 or > 255) throw new ArgumentOutOfRangeException(nameof(parallelism));
        if (iterations < 1) throw new ArgumentOutOfRangeException(nameof(iterations));
        if (memoryKiB < 8 * parallelism) throw new ArgumentOutOfRangeException(nameof(memoryKiB));
        if (tagLength < 4) throw new ArgumentOutOfRangeException(nameof(tagLength));
        if (salt.Length < 8) throw new ArgumentException("Sel trop court", nameof(salt));

        // H0
        var h = new Blake2b(64);
        h.UpdateLE32((uint)parallelism); h.UpdateLE32((uint)tagLength); h.UpdateLE32((uint)memoryKiB);
        h.UpdateLE32((uint)iterations); h.UpdateLE32(0x13); h.UpdateLE32((uint)type);
        h.UpdateLE32((uint)password.Length); h.Update(password);
        h.UpdateLE32((uint)salt.Length); h.Update(salt);
        h.UpdateLE32((uint)secret.Length); h.Update(secret);
        h.UpdateLE32((uint)associatedData.Length); h.Update(associatedData);
        var h0 = h.Final();

        var segmentLength = memoryKiB / (SyncPoints * parallelism);
        var laneLength = segmentLength * SyncPoints;
        var blockCount = laneLength * parallelism;
        var memory = new ulong[blockCount * BlockWords];
        try
        {
            var seed = new byte[72];
            h0.CopyTo(seed, 0);
            var tmp = new byte[1024];
            for (var l = 0; l < parallelism; l++)
            {
                for (var j = 0; j < 2; j++)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(seed.AsSpan(64), (uint)j);
                    BinaryPrimitives.WriteUInt32LittleEndian(seed.AsSpan(68), (uint)l);
                    HashLong(seed, tmp);
                    LoadBlock(memory, (l * laneLength + j) * BlockWords, tmp);
                }
            }

            var ctx = new Ctx(memory, type, laneLength, segmentLength, parallelism, blockCount, iterations);
            for (var pass = 0; pass < iterations; pass++)
            {
                for (var slice = 0; slice < SyncPoints; slice++)
                {
                    var p = pass; var s = slice;
                    if (parallelism == 1) FillSegment(ctx, p, 0, s);
                    else Parallel.For(0, parallelism, lane => FillSegment(ctx, p, lane, s));
                }
            }

            var final = new ulong[BlockWords];
            for (var l = 0; l < parallelism; l++)
            {
                var off = (l * laneLength + laneLength - 1) * BlockWords;
                for (var k = 0; k < BlockWords; k++) final[k] ^= memory[off + k];
            }
            var finalBytes = new byte[1024];
            for (var k = 0; k < BlockWords; k++) BinaryPrimitives.WriteUInt64LittleEndian(finalBytes.AsSpan(k * 8), final[k]);
            var tag = new byte[tagLength];
            HashLong(finalBytes, tag);
            Array.Clear(finalBytes);
            return tag;
        }
        finally
        {
            Array.Clear(memory);
        }
    }

    private sealed record Ctx(ulong[] Memory, Argon2Type Type, int LaneLength, int SegmentLength, int Lanes, int BlockCount, int Passes);

    private static void LoadBlock(ulong[] mem, int offset, byte[] bytes)
    {
        for (var k = 0; k < BlockWords; k++) mem[offset + k] = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(k * 8));
    }

    /// <summary>Fonction de hachage à sortie variable H' (RFC 9106, §3.3).</summary>
    internal static void HashLong(ReadOnlySpan<byte> input, Span<byte> output)
    {
        var T = output.Length;
        if (T <= 64)
        {
            var b = new Blake2b(T); b.UpdateLE32((uint)T); b.Update(input);
            b.Final().CopyTo(output);
            return;
        }
        var r = (T + 31) / 32 - 2;
        var first = new Blake2b(64); first.UpdateLE32((uint)T); first.Update(input);
        var v = first.Final();
        v.AsSpan(0, 32).CopyTo(output);
        var pos = 32;
        for (var i = 2; i <= r; i++)
        {
            v = Blake2b.Hash(64, v);
            v.AsSpan(0, 32).CopyTo(output[pos..]);
            pos += 32;
        }
        Blake2b.Hash(T - 32 * r, v).CopyTo(output[pos..]);
    }

    private static void FillSegment(Ctx c, int pass, int lane, int slice)
    {
        var mem = c.Memory;
        var dataIndependent = c.Type == Argon2Type.Argon2i || (c.Type == Argon2Type.Argon2id && pass == 0 && slice < SyncPoints / 2);
        var address = new ulong[BlockWords];
        var input = new ulong[BlockWords];
        var zero = new ulong[BlockWords];
        var scratch = new ulong[BlockWords];
        if (dataIndependent)
        {
            input[0] = (ulong)pass; input[1] = (ulong)lane; input[2] = (ulong)slice;
            input[3] = (ulong)c.BlockCount; input[4] = (ulong)c.Passes; input[5] = (ulong)c.Type;
        }
        var start = 0;
        if (pass == 0 && slice == 0)
        {
            start = 2;
            if (dataIndependent) NextAddresses(address, input, zero, scratch);
        }
        var current = lane * c.LaneLength + slice * c.SegmentLength + start;
        var prev = current % c.LaneLength == 0 ? current + c.LaneLength - 1 : current - 1;

        for (var i = start; i < c.SegmentLength; i++, current++, prev++)
        {
            if (current % c.LaneLength == 1) prev = current - 1;
            ulong pseudo;
            if (dataIndependent)
            {
                if (i % BlockWords == 0) NextAddresses(address, input, zero, scratch);
                pseudo = address[i % BlockWords];
            }
            else pseudo = mem[prev * BlockWords];

            var refLane = (int)((pseudo >> 32) % (ulong)c.Lanes);
            if (pass == 0 && slice == 0) refLane = lane;
            var sameLane = refLane == lane;
            long refArea;
            if (pass == 0)
                refArea = sameLane ? slice * c.SegmentLength + i - 1 : slice * c.SegmentLength + (i == 0 ? -1 : 0);
            else
                refArea = sameLane ? c.LaneLength - c.SegmentLength + i - 1 : c.LaneLength - c.SegmentLength + (i == 0 ? -1 : 0);
            var j1 = pseudo & 0xFFFFFFFFUL;
            var x = (j1 * j1) >> 32;
            var y = ((ulong)refArea * x) >> 32;
            var relative = (ulong)refArea - 1 - y;
            var startPos = pass != 0 && slice != SyncPoints - 1 ? (ulong)((slice + 1) * c.SegmentLength) : 0UL;
            var refIndex = (int)((startPos + relative) % (ulong)c.LaneLength);
            var refBlock = refLane * c.LaneLength + refIndex;

            FillBlock(mem, prev * BlockWords, refBlock * BlockWords, current * BlockWords, pass != 0, scratch);
        }
    }

    private static void NextAddresses(ulong[] address, ulong[] input, ulong[] zero, ulong[] scratch)
    {
        input[6]++;
        var tmp = new ulong[BlockWords];
        Compress(zero, 0, input, 0, tmp, 0, false, scratch);
        Compress(zero, 0, tmp, 0, address, 0, false, scratch);
    }

    private static void FillBlock(ulong[] mem, int prevOff, int refOff, int outOff, bool withXor, ulong[] scratch)
        => Compress(mem, prevOff, mem, refOff, mem, outOff, withXor, scratch);

    /// <summary>Fonction de compression G : out = P(X ⊕ Y) ⊕ (X ⊕ Y) [⊕ out si passe &gt; 0].</summary>
    private static void Compress(ulong[] xa, int xo, ulong[] ya, int yo, ulong[] outA, int oo, bool withXor, ulong[] r)
    {
        var q = new ulong[BlockWords];
        for (var k = 0; k < BlockWords; k++) { r[k] = xa[xo + k] ^ ya[yo + k]; q[k] = r[k]; }
        for (var row = 0; row < 8; row++)
        {
            var b = row * 16;
            P(q, b, b + 1, b + 2, b + 3, b + 4, b + 5, b + 6, b + 7, b + 8, b + 9, b + 10, b + 11, b + 12, b + 13, b + 14, b + 15);
        }
        for (var col = 0; col < 8; col++)
        {
            var b = col * 2;
            P(q, b, b + 1, b + 16, b + 17, b + 32, b + 33, b + 48, b + 49, b + 64, b + 65, b + 80, b + 81, b + 96, b + 97, b + 112, b + 113);
        }
        if (withXor) for (var k = 0; k < BlockWords; k++) outA[oo + k] ^= q[k] ^ r[k];
        else for (var k = 0; k < BlockWords; k++) outA[oo + k] = q[k] ^ r[k];
    }

    private static void P(ulong[] v, int v0, int v1, int v2, int v3, int v4, int v5, int v6, int v7,
        int v8, int v9, int v10, int v11, int v12, int v13, int v14, int v15)
    {
        GB(v, v0, v4, v8, v12); GB(v, v1, v5, v9, v13); GB(v, v2, v6, v10, v14); GB(v, v3, v7, v11, v15);
        GB(v, v0, v5, v10, v15); GB(v, v1, v6, v11, v12); GB(v, v2, v7, v8, v13); GB(v, v3, v4, v9, v14);
    }

    private static ulong FBlaMka(ulong x, ulong y) => x + y + 2 * (x & 0xFFFFFFFFUL) * (y & 0xFFFFFFFFUL);

    private static void GB(ulong[] v, int a, int b, int c, int d)
    {
        v[a] = FBlaMka(v[a], v[b]); v[d] = BitOperations.RotateRight(v[d] ^ v[a], 32);
        v[c] = FBlaMka(v[c], v[d]); v[b] = BitOperations.RotateRight(v[b] ^ v[c], 24);
        v[a] = FBlaMka(v[a], v[b]); v[d] = BitOperations.RotateRight(v[d] ^ v[a], 16);
        v[c] = FBlaMka(v[c], v[d]); v[b] = BitOperations.RotateRight(v[b] ^ v[c], 63);
    }
}
