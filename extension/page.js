// asukey — s'exécute dans la page (monde principal) pour intercepter navigator.credentials.
// Toute décision passe par le script de contenu isolé, qui affiche la confirmation et parle à asukey.
(() => {
  'use strict';
  if (!window.isSecureContext || !navigator.credentials || !window.PublicKeyCredential || window.top !== window) return;
  const orig = { create: navigator.credentials.create.bind(navigator.credentials), get: navigator.credentials.get.bind(navigator.credentials) };

  const toB64u = src => {
    if (!src) return '';
    const b = src instanceof ArrayBuffer ? new Uint8Array(src) : new Uint8Array(src.buffer, src.byteOffset, src.byteLength);
    let s = ''; for (let i = 0; i < b.length; i++) s += String.fromCharCode(b[i]);
    return btoa(s).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  };
  const fromB64u = s => {
    s = String(s || '').replace(/-/g, '+').replace(/_/g, '/'); while (s.length % 4) s += '=';
    const bin = atob(s), u = new Uint8Array(bin.length); for (let i = 0; i < bin.length; i++) u[i] = bin.charCodeAt(i);
    return u.buffer;
  };

  let seq = 0; const pending = new Map();
  window.addEventListener('message', e => {
    if (e.source !== window || !e.data || e.data.__coffre !== 'res') return;
    const p = pending.get(e.data.id); if (p) { pending.delete(e.data.id); p(e.data); }
  });
  const ask = (type, payload, signal) => new Promise((resolve, reject) => {
    const id = 'c' + (++seq) + Math.random().toString(36).slice(2);
    pending.set(id, resolve);
    if (signal) signal.addEventListener('abort', () => { pending.delete(id); window.postMessage({ __coffre: 'abort', id }, location.origin); reject(new DOMException('Opération annulée', 'AbortError')); }, { once: true });
    window.postMessage({ __coffre: 'req', id, type, payload }, location.origin);
  });
  const fail = r => { throw new DOMException(r.error || 'Opération refusée', r.errorName || 'NotAllowedError'); };
  const define = (obj, props) => { for (const [k, v] of Object.entries(props)) Object.defineProperty(obj, k, { value: v, enumerable: true }); return obj; };

  function attestationCredential(c) {
    const rawId = fromB64u(c.id);
    const response = define(Object.create(AuthenticatorAttestationResponse.prototype), {
      clientDataJSON: fromB64u(c.clientDataJSON), attestationObject: fromB64u(c.attestationObject),
      getTransports: () => c.transports.slice(), getAuthenticatorData: () => fromB64u(c.authenticatorData),
      getPublicKey: () => fromB64u(c.publicKey), getPublicKeyAlgorithm: () => c.publicKeyAlgorithm
    });
    return define(Object.create(PublicKeyCredential.prototype), {
      id: c.id, rawId, type: 'public-key', authenticatorAttachment: 'platform', response,
      getClientExtensionResults: () => ({ credProps: { rk: true } }),
      toJSON: () => ({ id: c.id, rawId: c.id, type: 'public-key', authenticatorAttachment: 'platform', clientExtensionResults: { credProps: { rk: true } },
        response: { clientDataJSON: c.clientDataJSON, attestationObject: c.attestationObject, authenticatorData: c.authenticatorData, transports: c.transports, publicKey: c.publicKey, publicKeyAlgorithm: c.publicKeyAlgorithm } })
    });
  }
  function assertionCredential(a) {
    const response = define(Object.create(AuthenticatorAssertionResponse.prototype), {
      clientDataJSON: fromB64u(a.clientDataJSON), authenticatorData: fromB64u(a.authenticatorData),
      signature: fromB64u(a.signature), userHandle: a.userHandle ? fromB64u(a.userHandle) : null
    });
    return define(Object.create(PublicKeyCredential.prototype), {
      id: a.id, rawId: fromB64u(a.id), type: 'public-key', authenticatorAttachment: 'platform', response,
      getClientExtensionResults: () => ({}),
      toJSON: () => ({ id: a.id, rawId: a.id, type: 'public-key', authenticatorAttachment: 'platform', clientExtensionResults: {},
        response: { clientDataJSON: a.clientDataJSON, authenticatorData: a.authenticatorData, signature: a.signature, userHandle: a.userHandle } })
    });
  }

  navigator.credentials.create = async function (options) {
    const pk = options && options.publicKey;
    if (!pk || (pk.authenticatorSelection && pk.authenticatorSelection.authenticatorAttachment === 'cross-platform')) return orig.create(options);
    const r = await ask('create', {
      rp: { id: pk.rp && pk.rp.id, name: pk.rp && pk.rp.name },
      user: { id: toB64u(pk.user.id), name: pk.user.name, displayName: pk.user.displayName },
      challenge: toB64u(pk.challenge),
      algs: (pk.pubKeyCredParams || []).map(p => p.alg),
      exclude: (pk.excludeCredentials || []).map(c => toB64u(c.id))
    }, options.signal);
    if (r.fallback) return orig.create(options);
    if (r.error) fail(r);
    return attestationCredential(r.credential);
  };
  navigator.credentials.get = async function (options) {
    const pk = options && options.publicKey;
    if (!pk) return orig.get(options);
    const r = await ask('get', {
      rpId: pk.rpId, challenge: toB64u(pk.challenge),
      allow: (pk.allowCredentials || []).map(c => toB64u(c.id)), mediation: options.mediation || 'optional'
    }, options.signal);
    if (r.fallback) return orig.get(options);
    if (r.error) fail(r);
    return assertionCredential(r.assertion);
  };
  try {
    PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable = async () => true;
    PublicKeyCredential.isConditionalMediationAvailable = async () => true;
  } catch {}
})();
