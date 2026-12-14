// Vecteurs de compatibilité avec la version Electron (coffre-win). Usage :
//   COFFRE_ELECTRON_SRC=../../../coffre-win/src node gen-compat.js
const path = require('path'), crypto = require('crypto'), fs = require('fs');
const SRC = process.env.COFFRE_ELECTRON_SRC || path.join(__dirname, '../../../coffre-win/src');
const VC = require(path.join(SRC, 'vault-crypto.js'));
const S = require(path.join(SRC, 'sharing.js'));
const PK = require(path.join(SRC, 'passkeys.js'));
(async () => {
  const out = {};
  // Coffre v2 (Argon2id)
  const k = await VC.newKey('Tortue-Volcan-Phare-Mistral-42');
  out.vaultV2 = VC.encrypt({ version: 1, vaults: [{ id: 'p', name: 'Personnel', color: '#0a66f0' }], profile: { firstName: 'Erc', email: 'erc@exemple.fr' },
    items: [{ id: 'i1', vaultId: 'p', category: 'login', title: 'Banque', fields: { username: 'erc', password: 'Z9!long-and-strong' }, tags: [], custom: [], history: [], notes: 'Élément réel', created: 1, updated: 2 },
            { id: 'e1', vaultId: 'p', category: 'login', title: 'GitHub', fields: { username: 'x', password: 'y' }, tags: ['exemple'], custom: [], history: [], notes: 'Exemple : tu peux le modifier ou le supprimer.', created: 1, updated: 1 }],
    identity: S.newIdentity('Erc') }, k.key, k.salt, k.kdf);
  // Coffre v1 (scrypt)
  const salt = crypto.randomBytes(16), iv = crypto.randomBytes(12);
  const key = crypto.scryptSync('ancien-mot-de-passe-1', salt, 32, { N: 1 << 14, r: 8, p: 1 });
  const header = { format: 'coffre-vault', version: 1, kdf: { name: 'scrypt', N: 1 << 14, r: 8, p: 1, salt: salt.toString('base64') }, iv: iv.toString('base64') };
  const c = crypto.createCipheriv('aes-256-gcm', key, iv); c.setAAD(Buffer.from(JSON.stringify(header)));
  const ct = Buffer.concat([c.update(JSON.stringify({ vaults: [{ id: 'p', name: 'Perso' }], items: [{ id: 'x', vaultId: 'p', category: 'note', title: 'Ancien', notes: 'ça marche', fields: {}, custom: [], tags: [], history: [] }] })), c.final()]);
  out.vaultV1 = JSON.stringify({ ...header, tag: c.getAuthTag().toString('base64'), data: ct.toString('base64') });
  // Coffre partagé écrit par Node : Alice propriétaire, Bruno éditeur
  const A = S.newIdentity('Alice'), B = S.newIdentity('Bruno');
  const st = S.newSharedVault(A, 'vs1', { meta: { name: 'Famille ✓', color: '#0f8a6a', updated: 5 }, items: [{ id: 'n1', title: 'Netflix « famille »', category: 'login', fields: { username: 'fam', password: 'P@ss-éè' }, updated: 10 }], tombs: {} });
  S.changeMembers(st, A, m => [...m, { ...S.parseShareCode(S.shareCode(B)), role: 'editor' }]);
  out.shared = { file: S.encodeShared(st, A), alice: A, bruno: B };
  // Passkey créée par Node
  const cd = t => Buffer.from(JSON.stringify({ type: t, challenge: 'Y2hhbA', origin: 'https://login.exemple.fr', crossOrigin: false })).toString('base64url');
  const pk = PK.create({ origin: 'https://login.exemple.fr', rpId: 'exemple.fr', rpName: 'Exemple', user: { id: 'dXNlcg', name: 'erc', displayName: 'Erc' }, clientDataJSON: cd('webauthn.create') });
  out.passkey = { record: pk.record, publicKey: pk.response.publicKey, clientDataGet: cd('webauthn.get') };
  out.canon = { input: { b: [1, 'x"y\\z\n', { d: null, c: true }], a: 'é😀\u0001</script>', 'Z': 1.5, n: -3 }, expected: S.canon({ b: [1, 'x"y\\z\n', { d: null, c: true }], a: 'é😀\u0001</script>', 'Z': 1.5, n: -3 }) };
  fs.writeFileSync(path.join(__dirname, '../../tests/Asukey.Tests/Vectors/compat.json'), JSON.stringify(out, null, 1));
  console.log('ok', Object.keys(out));
})();
