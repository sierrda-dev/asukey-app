// asukey — vecteurs de test « différentiels » (0.1.6.1) : beaucoup d'entrées aléatoires, résultats calculés par des
// implémentations de référence indépendantes (OpenSSL via Node, hash-wasm). Les tests du cœur vérifient que les
// primitives écrites à la main dans asukey (BLAKE2b, Argon2, Ed25519, X25519) donnent exactement les mêmes résultats.
//   cd tools/vectors && npm install && node gen-differential.js
const { argon2id, argon2d, argon2i, blake2b } = require('hash-wasm');
const crypto = require('crypto');
const hex = b => Buffer.from(b).toString('hex');
const rnd = n => crypto.randomInt(n);
(async () => {
  const out = { blake2b: [], argon2: [], ed25519: [], x25519: [] };
  // BLAKE2b : longueurs de message autour des blocs de 128 octets, toutes les longueurs de sortie.
  for (let i = 0; i < 300; i++) {
    const len = i < 64 ? i + 1 : 1 + rnd(64);
    const size = [0, 1, 127, 128, 129, 255, 256, 257][i % 8] + (i >= 8 ? rnd(400) : 0);
    const msg = crypto.randomBytes(size);
    out.blake2b.push({ msg: hex(msg), len, out: await blake2b(msg, len * 8) });
  }
  // Argon2 : petits paramètres variés (mémoire minimale 8 Kio × voies), sorties de longueurs diverses (> 64 : H').
  for (let i = 0; i < 60; i++) {
    const t = ['argon2id', 'argon2d', 'argon2i'][i % 3];
    const p = 1 + rnd(4), m = 8 * p + rnd(200), it = 1 + rnd(3), len = [4, 16, 32, 64, 65, 100, 128][rnd(7)];
    const pw = crypto.randomBytes(1 + rnd(40)), salt = crypto.randomBytes(8 + rnd(24));
    const fn = { argon2id, argon2d, argon2i }[t];
    const tag = await fn({ password: pw, salt, parallelism: p, iterations: it, memorySize: m, hashLength: len, outputType: 'hex' });
    out.argon2.push({ t, m, it, p, len, pw: hex(pw), salt: hex(salt), tag });
  }
  // Ed25519 : clés et messages aléatoires (OpenSSL), plus une signature altérée à refuser.
  for (let i = 0; i < 120; i++) {
    const { publicKey, privateKey } = crypto.generateKeyPairSync('ed25519');
    const seed = privateKey.export({ format: 'der', type: 'pkcs8' }).subarray(16);
    const msg = crypto.randomBytes(rnd(300));
    const sig = crypto.sign(null, msg, privateKey);
    const bad = Buffer.from(sig); bad[rnd(64)] ^= 1 << rnd(8);
    out.ed25519.push({ seed: hex(seed), pub: hex(publicKey.export({ format: 'der', type: 'spki' }).subarray(12)), msg: hex(msg), sig: hex(sig), bad: hex(bad), badValid: crypto.verify(null, msg, publicKey, bad) });
  }
  // X25519 : clés privées aléatoires (OpenSSL applique le « clamping », comme asukey).
  for (let i = 0; i < 120; i++) {
    const a = crypto.generateKeyPairSync('x25519'), b = crypto.generateKeyPairSync('x25519');
    out.x25519.push({ priv: hex(a.privateKey.export({ format: 'der', type: 'pkcs8' }).subarray(16)), pub: hex(a.publicKey.export({ format: 'der', type: 'spki' }).subarray(12)), peer: hex(b.publicKey.export({ format: 'der', type: 'spki' }).subarray(12)), shared: hex(crypto.diffieHellman({ privateKey: a.privateKey, publicKey: b.publicKey })) });
  }
  require('fs').writeFileSync(require('path').join(__dirname, '../../tests/Asukey.Tests/Vectors/differential.json'), JSON.stringify(out));
  console.log('ok', Object.fromEntries(Object.entries(out).map(([k, v]) => [k, v.length])));
})();
