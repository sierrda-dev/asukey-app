// asukey — script de contenu isolé : vérifie l'origine, demande confirmation, relaie vers l'application.
(() => {
  'use strict';
  // 0.1.8 : l'interface (fenêtre, bulle) sert aussi aux formulaires intégrés (iframes) ; les passkeys restent
  // réservées à la page principale.
  const TOP = window.top === window;
  const ORIGIN = location.origin, HOST = location.hostname;

  const call = (path, body) => new Promise(res => {
    try {
      chrome.runtime.sendMessage({ path, body }, r => res(chrome.runtime.lastError ? { ok: false, error: 'EXTENSION' } : (r || { ok: false, error: 'OFFLINE' })));
    } catch { res({ ok: false, error: 'EXTENSION' }); }
  });
  const b64uText = str => btoa(unescape(encodeURIComponent(str))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  const err = (name, message) => Object.assign(new Error(message), { name });
  const aborted = new Set();
  const t = (k, fr, ...subs) => { try { return chrome.i18n.getMessage(k, subs) || fr; } catch { return fr; } };

  /** Balisage fixe de l'extension (styles, icônes) sans innerHTML (0.1.9, exigence des boutiques) : analysé puis copié. */
  function markup(target, html, svg = false) {
    const doc = new DOMParser().parseFromString(svg ? `<svg xmlns="http://www.w3.org/2000/svg">${html}</svg>` : `<body>${html}</body>`, svg ? 'image/svg+xml' : 'text/html');
    const src = svg ? doc.documentElement : doc.body;
    target.replaceChildren(...[...src.childNodes].map(n => document.importNode(n, true)));
  }

  /* ---------- Fenêtre de confirmation (Shadow DOM fermé) ---------- */
  let current = null;
  function panel({ title, text, list = [], actions = [], bubble = false }) {
    close();
    return new Promise(resolve => {
      const host = document.createElement('asukey-panel');
      const root = host.attachShadow({ mode: 'closed' });
      const dark = matchMedia('(prefers-color-scheme: dark)').matches;
      markup(root, `<style>
        :host { all: initial; }
        .p { position: fixed; top: 16px; right: 16px; z-index: 2147483647; width: 340px; font: 14px/1.45 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;
          background: ${dark ? '#212125' : '#fff'}; color: ${dark ? '#fff' : '#1c1c1c'}; border-radius: 8px; box-shadow: 0 18px 50px rgba(0,0,0,.28), 0 0 0 1px ${dark ? '#34343b' : 'rgba(0,0,0,.08)'};
          padding: 16px; animation: in .14s ease-out; box-sizing: border-box; }
        ${bubble ? '.p { top: auto; bottom: 16px; }' : ''}
        @keyframes in { from { opacity: 0; transform: translateY(-6px); } }
        .h { display: flex; align-items: center; gap: 10px; margin-bottom: 8px; }
        .logo { width: 16px; height: 24px; display: block; flex: none; line-height: 0; }
        .t { font-weight: 600; flex: 1; }
        .x { border: 0; background: transparent; color: inherit; opacity: .55; cursor: pointer; font-size: 18px; width: 28px; height: 28px; border-radius: 7px; }
        .x { border-radius: 4px; } .x:hover { opacity: 1; background: ${dark ? 'rgba(255,255,255,.06)' : 'rgba(0,0,0,.04)'}; }
        .d { color: ${dark ? '#c6c6c9' : '#616161'}; margin: 0 0 12px; word-break: break-word; }
        .l { display: flex; flex-direction: column; gap: 4px; margin-bottom: 12px; }
        .o { display: flex; gap: 10px; align-items: center; text-align: left; width: 100%; border: 0; border-radius: 8px; padding: 9px 10px; cursor: pointer; background: ${dark ? '#2a2a2f' : '#f4f4f6'}; color: inherit; font: inherit; }
        .o:hover, .o:focus-visible { background: ${dark ? '#152c4a' : '#e4effd'}; outline: none; }
        .o b, .o > span > span:first-child { font-weight: 600; }
        .av { width: 30px; height: 30px; border-radius: 50%; background: #0570eb; color: #fff; display: grid; place-items: center; font-weight: 600; flex: none; }
        .o small { display: block; color: ${dark ? '#c6c6c9' : '#616161'}; font-size: 12px; font-weight: 400; }
        .a { display: flex; gap: 8px; justify-content: flex-end; }
        .b { border: 1px solid ${dark ? '#34343b' : '#dedee3'}; border-radius: 4px; height: 32px; padding: 0 12px; white-space: nowrap; font-weight: 600; font-size: 13.5px; font-family: inherit; cursor: pointer; background: ${dark ? '#2a2a2f' : '#f4f4f6'}; color: inherit; }
        .b.primary { background: #0570eb; border-color: #0570eb; color: #fff; } .b.primary:hover { background: #0461cc; }
        .a { flex-wrap: wrap; }
        .b.link { order: 9; flex-basis: 100%; height: 26px; background: transparent; border: 0; font-weight: 500; font-size: 12.5px; text-align: right; padding: 0 2px; opacity: .75; }
        .b.link:hover { opacity: 1; text-decoration: underline; }
        .b:focus-visible { outline: 2px solid #0570eb; outline-offset: 2px; }
      </style>
      <div class="p" role="dialog" aria-label="asukey">
        <div class="h"><span class="logo"><svg viewBox="16 8 32 48" width="16" height="24" aria-hidden="true"><defs><linearGradient id="v" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8A6BFF"/><stop offset="1" stop-color="#5B3BEF"/></linearGradient><linearGradient id="bv" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#2A8BFF"/><stop offset="1" stop-color="#6A45F5"/></linearGradient></defs><path fill="url(#v)" d="M25 33h14l4.6 19.6a2.4 2.4 0 0 1 -2.4 2.9H22.8a2.4 2.4 0 0 1 -2.4 -2.9z"/><circle cx="32" cy="24" r="15" fill="url(#bv)"/></svg></span><span class="t"></span><button class="x" data-v="cancel" aria-label="Fermer">×</button></div>
        <p class="d"></p><div class="l"></div><div class="a"></div>
      </div>`);
      root.querySelector('.t').textContent = title;
      const d = root.querySelector('.d'); if (text) d.textContent = text; else d.remove();
      const L = root.querySelector('.l');
      for (const it of list) {
        const b = document.createElement('button'); b.className = 'o'; b.dataset.v = it.value;
        const av = document.createElement('span'); av.className = 'av'; av.textContent = (it.label || '?')[0].toUpperCase();
        const m = document.createElement('span'); m.textContent = it.label; const s = document.createElement('small'); s.textContent = it.sub || ''; m.appendChild(s);
        b.append(av, m); L.appendChild(b);
      }
      if (!list.length) L.remove();
      const A = root.querySelector('.a');
      for (const a of actions) { const b = document.createElement('button'); b.className = 'b ' + (a.kind || ''); b.textContent = a.label; b.dataset.v = a.value; A.appendChild(b); }
      const finish = v => { if (current && current.host === host) current = null; host.remove(); resolve(v); };
      root.addEventListener('click', e => {
        const b = e.target.closest('[data-v]'); if (!b || !e.isTrusted) return; // ignore les clics simulés par la page
        finish(b.dataset.v);
      });
      root.addEventListener('keydown', e => { if (e.key === 'Escape' && e.isTrusted) finish('cancel'); });
      (document.body || document.documentElement).appendChild(host);
      const first = root.querySelector('.o, .b.primary'); if (first && !bubble) setTimeout(() => first.focus(), 30);
      current = { host, resolve };
    });
  }
  function close() { if (current) { current.host.remove(); const r = current.resolve; current = null; r('closed'); } }
  function toast(text) {
    panel({ title: text, actions: [] });
    const mine = current; setTimeout(() => { if (current === mine) close(); }, 2200); // ne ferme que sa propre bulle
  }

  /* ---------- Connexion à l'application ---------- */
  async function ready(kind) {
    for (;;) {
      const s = await call('status', {});
      if (s.ok && s.unlocked) return true;
      if (s.ok && !s.unlocked) {
        const v = await panel({ title: t('locked','asukey est verrouillé'), text: (kind === 'create' ? t('pkUnlockSave','Déverrouille asukey pour enregistrer ta clé d\'accès.') : t('pkUnlockUse','Déverrouille asukey pour utiliser ta clé d\'accès.')), actions: [{ label: t('pkOther','Autre méthode'), value: 'fallback' }, { label: t('open','Ouvrir asukey'), kind: 'primary', value: 'show' }] });
        if (v === 'show') { await call('show', {}); const ok = await waitUnlock(); if (ok) continue; return 'cancel'; }
        return v;
      }
      if (kind === 'get') return 'fallback'; // ne pas déranger pour une connexion si asukey n'est pas joignable
      const unpaired = s.error === 'UNPAIRED';
      const v = await panel({
        title: unpaired ? t('popupUnpaired','Navigateur non associé') : t('pkNotOpen','asukey n\'est pas ouvert'),
        text: unpaired ? t('pkPairHelp','Associe ce navigateur dans asukey (Réglages, Navigateur) puis clique sur l\'icône asukey de la barre d\'outils.') : t('pkLaunch','Lance l\'application asukey pour enregistrer cette clé d\'accès.'),
        actions: [{ label: t('pkOther','Autre méthode'), value: 'fallback' }, ...(unpaired ? [] : [{ label: t('pkRetry','Réessayer'), kind: 'primary', value: 'retry' }])]
      });
      if (v !== 'retry') return v;
    }
  }
  function waitUnlock() {
    return new Promise(resolve => {
      let n = 0;
      const t = setInterval(async () => {
        const s = await call('status', {});
        if (s.ok && s.unlocked) { clearInterval(t); close(); resolve(true); }
        else if (++n > 180) { clearInterval(t); resolve(false); }
      }, 1000);
      panel({ title: t('pkWaiting','En attente d\'asukey…'), text: t('pkWaitingText','Déverrouille l\'application, la page continuera toute seule.'), actions: [{ label: t('cancel','Annuler'), value: 'cancel' }] })
        .then(v => { if (v === 'cancel') { clearInterval(t); resolve(false); } });
    });
  }
  function rpIdFor(rpId) {
    rpId = String(rpId || HOST).toLowerCase();
    if (!(HOST === rpId || HOST.endsWith('.' + rpId))) throw err('SecurityError', 'rpId non valide pour ce site');
    return rpId;
  }

  /* ---------- Création ---------- */
  async function onCreate(p) {
    const rpId = rpIdFor(p.rp.id);
    if (p.algs.length && !p.algs.includes(-7)) return { fallback: true };
    const st = await ready('create');
    if (st === 'fallback') return { fallback: true };
    if (st !== true) throw err('NotAllowedError', 'Annulé');
    const who = p.user.name || p.user.displayName || '';
    const v = await panel({
      title: t('pkSaveTitle','Enregistrer une clé d\'accès ?'),
      text: (who ? who + ' · ' : '') + rpId,
      actions: [{ label: t('pkOther','Autre méthode'), value: 'fallback' }, { label: t('pkSave','Enregistrer dans asukey'), kind: 'primary', value: 'save' }]
    });
    if (v === 'fallback') return { fallback: true };
    if (v !== 'save') throw err('NotAllowedError', 'Annulé');
    const clientDataJSON = b64uText(JSON.stringify({ type: 'webauthn.create', challenge: p.challenge, origin: ORIGIN, crossOrigin: false }));
    const r = await call('passkey/create', { rpId, rpName: p.rp.name, user: p.user, clientDataJSON, exclude: p.exclude });
    if (!r.ok) {
      if (r.error === 'EXCLUDED') { toast(t('pkExists','Une clé d\'accès existe déjà pour ce compte')); throw err('InvalidStateError', 'Déjà enregistrée'); }
      toast(t('pkFailed','asukey n\'a pas pu enregistrer la clé')); throw err('NotAllowedError', r.error);
    }
    toast(t('pkSaved','Clé d\'accès enregistrée dans asukey'));
    return { credential: r.credential };
  }

  /* ---------- Connexion ---------- */
  async function onGet(p, id) {
    const rpId = rpIdFor(p.rpId);
    const conditional = p.mediation === 'conditional';
    const s = await call('status', {});
    if (!s.ok) return { fallback: true };
    if (!s.unlocked) {
      if (conditional) return { fallback: true };
      const st = await ready('get'); if (st !== true) return st === 'fallback' ? { fallback: true } : (() => { throw err('NotAllowedError', 'Annulé'); })();
    }
    const l = await call('passkey/list', { rpId, allow: p.allow });
    if (!l.ok || !l.passkeys.length) return { fallback: true };
    const v = await panel({
      title: conditional ? t('pkAvailable','Clé d\'accès disponible') : t('pkSignInTo','Se connecter à $1', rpId).replace('$1', rpId),
      text: conditional ? t('pkCanSignIn','asukey peut te connecter à $1.', rpId).replace('$1', rpId) : t('pkChoose','Choisis le compte à utiliser.'),
      list: l.passkeys.map(k => ({ label: k.userName || k.displayName || k.title, sub: k.title + (k.vault ? ' · ' + k.vault : ''), value: k.id })),
      actions: [{ label: t('pkOther','Autre méthode'), value: 'fallback' }], bubble: conditional
    });
    if (aborted.has(id)) throw err('AbortError', 'Annulé');
    if (v === 'fallback' || (conditional && v !== 'cancel' && !l.passkeys.some(k => k.id === v))) return { fallback: true };
    if (!l.passkeys.some(k => k.id === v)) throw err('NotAllowedError', 'Annulé');
    const clientDataJSON = b64uText(JSON.stringify({ type: 'webauthn.get', challenge: p.challenge, origin: ORIGIN, crossOrigin: false }));
    const r = await call('passkey/get', { rpId, credentialId: v, clientDataJSON });
    if (!r.ok) throw err('NotAllowedError', r.error);
    return { assertion: r.assertion };
  }

  globalThis.__coffreUI = { panel, close, toast, call, markup };

  if (TOP) window.addEventListener('message', async e => {
    if (e.source !== window || !e.data) return;
    if (e.data.__coffre === 'abort') { aborted.add(e.data.id); close(); return; }
    if (e.data.__coffre !== 'req') return;
    const { id, type, payload } = e.data;
    let out;
    try { out = type === 'create' ? await onCreate(payload) : type === 'get' ? await onGet(payload, id) : { fallback: true }; }
    catch (x) { out = { error: x.message, errorName: x.name || 'NotAllowedError' }; }
    window.postMessage({ __coffre: 'res', id, ...out }, ORIGIN);
  });
})();
