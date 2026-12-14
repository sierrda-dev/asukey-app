const { argon2id, argon2d, argon2i, blake2b } = require('hash-wasm');
const crypto = require('crypto');
const hex = b => Buffer.from(b).toString('hex');
(async () => {
  const out = { blake2b: [], argon2: [], ed25519: [], x25519: [], scrypt: [], chacha20: [] };
  for (const [msg, len] of [['', 64], ['abc', 64], ['abc', 32], ['x'.repeat(300), 48]]) out.blake2b.push({ msg: hex(Buffer.from(msg)), len, out: await blake2b(msg, len * 8) });
  const cases = [
    { t: 'argon2id', m: 64, it: 1, p: 1, len: 32 }, { t: 'argon2id', m: 256, it: 3, p: 4, len: 32 }, { t: 'argon2d', m: 128, it: 2, p: 2, len: 32 },
    { t: 'argon2i', m: 128, it: 3, p: 1, len: 64 }, { t: 'argon2id', m: 1024, it: 2, p: 3, len: 100 }, { t: 'argon2id', m: 65536, it: 3, p: 4, len: 32 }
  ];
  for (const c of cases) {
    const pw = crypto.randomBytes(12), salt = crypto.randomBytes(16);
    const fn = { argon2id, argon2d, argon2i }[c.t];
    const tag = await fn({ password: pw, salt, parallelism: c.p, iterations: c.it, memorySize: c.m, hashLength: c.len, outputType: 'hex' });
    out.argon2.push({ ...c, pw: hex(pw), salt: hex(salt), tag });
  }
  // avec secret (KeePass) — vérifié en recalculant avec hash-wasm (option secret)
  { const pw = crypto.randomBytes(8), salt = crypto.randomBytes(16), secret = crypto.randomBytes(8);
    out.argon2.push({ t: 'argon2d', m: 64, it: 2, p: 1, len: 32, pw: hex(pw), salt: hex(salt), secret: hex(secret), tag: await argon2d({ password: pw, salt, secret, parallelism: 1, iterations: 2, memorySize: 64, hashLength: 32, outputType: 'hex' }) }); }
  for (let i = 0; i < 4; i++) {
    const { publicKey, privateKey } = crypto.generateKeyPairSync('ed25519');
    const seed = privateKey.export({ format: 'der', type: 'pkcs8' }).subarray(16);
    const msg = crypto.randomBytes(i * 37);
    out.ed25519.push({ seed: hex(seed), pub: hex(publicKey.export({ format: 'der', type: 'spki' }).subarray(12)), msg: hex(msg), sig: hex(crypto.sign(null, msg, privateKey)) });
  }
  for (let i = 0; i < 4; i++) {
    const a = crypto.generateKeyPairSync('x25519'), b = crypto.generateKeyPairSync('x25519');
    out.x25519.push({ priv: hex(a.privateKey.export({ format: 'der', type: 'pkcs8' }).subarray(16)), pub: hex(a.publicKey.export({ format: 'der', type: 'spki' }).subarray(12)), peer: hex(b.publicKey.export({ format: 'der', type: 'spki' }).subarray(12)), shared: hex(crypto.diffieHellman({ privateKey: a.privateKey, publicKey: b.publicKey })) });
  }
  for (const [N, r, p] of [[16, 1, 1], [1024, 8, 1], [16384, 8, 2]]) { const pw = crypto.randomBytes(10), salt = crypto.randomBytes(16); out.scrypt.push({ N, r, p, pw: hex(pw), salt: hex(salt), dk: hex(crypto.scryptSync(pw, salt, 32, { N, r, p, maxmem: 1 << 30 })) }); }
  { const key = crypto.randomBytes(32), nonce = crypto.randomBytes(12), pt = crypto.randomBytes(200);
    const c = crypto.createCipheriv('chacha20', key, Buffer.concat([Buffer.alloc(4), nonce])); // compteur 0 + nonce 96 bits
    out.chacha20.push({ key: hex(key), nonce: hex(nonce), pt: hex(pt), ct: hex(Buffer.concat([c.update(pt), c.final()])) }); }
  require('fs').writeFileSync(require('path').join(__dirname, '../../tests/Asukey.Tests/Vectors/crypto.json'), JSON.stringify(out, null, 1));
  console.log('ok', Object.fromEntries(Object.entries(out).map(([k, v]) => [k, v.length])));
})();
