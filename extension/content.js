// asukey — script de contenu isolé : vérifie l'origine, demande confirmation, relaie vers l'application.
(() => {
  'use strict';
  // 0.1.8 : l'interface (fenêtre, bulle) sert aussi aux formulaires intégrés (iframes) ; les passkeys restent
  // réservées à la page principale.
  const TOP = window.top === window;
  const ORIGIN = location.origin, HOST = location.hostname;

  // Suki (1.0.0) : réglage de l'application (Apparence › Suki), gardé pour les moments où asukey ne répond pas.
  const { face, vars, tile, shown } = globalThis.AsukeySuki;
  let withSuki = shown;
  try { chrome.storage.local.get('suki').then(v => { withSuki = shown && v.suki !== 'never'; }, () => {}); } catch { /* extension rechargée */ }

  const call = (path, body) => new Promise(res => {
    try {
      chrome.runtime.sendMessage({ path, body }, r => {
        if (!chrome.runtime.lastError && r && r.suki) withSuki = shown && r.suki !== 'never';
        res(chrome.runtime.lastError ? { ok: false, error: 'EXTENSION' } : (r || { ok: false, error: 'OFFLINE' }));
      });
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

  /* ---------- Pilule de confirmation (Shadow DOM fermé) ----------
   * Pilule noire en clair, blanche en sombre, comme les alertes et la recherche rapide de l'application. Sans liste : une ligne, logo, texte, boutons
   * (ils passent dessous si la place manque). Avec une liste : les choix sont des capsules, les actions en bas. */
  const LOGO = '<svg viewBox="16 8 32 48" width="16" height="24" aria-hidden="true"><defs><linearGradient id="v" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8A6BFF"/><stop offset="1" stop-color="#5B3BEF"/></linearGradient><linearGradient id="bv" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#2A8BFF"/><stop offset="1" stop-color="#6A45F5"/></linearGradient></defs><path fill="url(#v)" d="M25 33h14l4.6 19.6a2.4 2.4 0 0 1 -2.4 2.9H22.8a2.4 2.4 0 0 1 -2.4 -2.9z"/><circle cx="32" cy="24" r="15" fill="url(#bv)"/></svg>';
  let current = null;
  function panel({ title, text, list = [], actions = [], bubble = false, mood = 'calm' }) {
    close();
    return new Promise(resolve => {
      const host = document.createElement('asukey-panel');
      const root = host.attachShadow({ mode: 'closed' });
      const say = !actions.length && !list.length; // message court
      markup(root, `<style>
        :host { all: initial; }
        ${vars('.p')}
        .p { position: fixed; ${bubble || say ? 'bottom' : 'top'}: 20px; right: 20px; z-index: 2147483647; box-sizing: border-box; width: max-content; max-width: min(${list.length ? '400px' : '700px'}, calc(100vw - 24px)); max-height: calc(100vh - 40px); overflow: auto;
          font: 14px/1.4 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif; text-align: left; background: var(--pill); color: var(--pillInk); border-radius: 12px;
          box-shadow: 0 0 0 1px var(--pillRing), 0 14px 40px rgba(0,0,0,.28); padding: 10px 12px; display: flex; align-items: center; gap: 8px 6px;
          transform-origin: ${bubble || say ? 'calc(100% - 38px) 100%' : 'calc(100% - 38px) 0'}; animation: pop .28s cubic-bezier(.1,.9,.2,1); }
        @media (max-width: 600px) { .p { right: 12px; flex-wrap: wrap; } .m { flex: 1 1 190px; } }
        @keyframes pop { from { opacity: 0; transform: translateY(${bubble || say ? '16px' : '-16px'}) scale(.96); } }
        @media (prefers-reduced-motion: reduce) { .p { animation: none; } }
        .face { flex: none; line-height: 0; padding: 6px 8px 6px 10px; cursor: pointer; }
        .face.logo { padding: 8px 8px 8px 12px; }
        .m { flex: 0 1 auto; min-width: 0; padding-right: 10px; }
        .say { flex-wrap: nowrap; } .say .m { flex: 0 1 auto; }
        .from { display: block; font-size: 12px; color: var(--pillInk2); }
        .t { font-weight: 600; font-size: 15px; overflow-wrap: anywhere; }
        .say .t { font-weight: 500; }
        .d { font-size: 13px; margin: 1px 0 0; overflow-wrap: anywhere; }
        button { font: inherit; color: inherit; border: 0; cursor: pointer; }
        button:focus-visible { outline: 2px solid var(--pillInk); outline-offset: 2px; }
        .x { background: transparent; font-size: 18px; line-height: 1; width: 28px; height: 28px; border-radius: 6px; display: inline-flex; align-items: center; justify-content: center; flex: none; }
        .x:hover, .b:hover { background: var(--pillHover); }
        .a { display: flex; flex: none; max-width: 100%; align-items: center; justify-content: flex-end; gap: 6px; margin-left: auto; }
        .b { height: 32px; padding: 0 14px; border-radius: 8px; display: inline-flex; align-items: center; justify-content: center; line-height: 1; font-size: 13px; background: transparent; white-space: nowrap; }
        .b.primary { background: var(--accent); color: #fff; font-weight: 600; padding: 0 14px; } .b.primary:hover { background: var(--accentHover); }
        .b.link { height: auto; padding: 2px 0; margin-top: 2px; font-size: 13px; color: var(--pillLink); border-radius: 4px; } .b.link:hover { background: transparent; text-decoration: underline; }
        .many { width: 400px; flex-wrap: wrap; border-radius: 12px; padding: 10px; } .many .m { flex: 1 1 190px; } .many .face { margin-left: -4px; }
        .l { display: flex; flex-direction: column; gap: 2px; flex: 1 0 100%; min-width: 0; }
        .o { display: flex; gap: 12px; align-items: center; text-align: left; width: 100%; min-height: 48px; border-radius: 8px; padding: 6px 12px 6px 8px; background: transparent; box-sizing: border-box; }
        .o:hover, .o:focus-visible { background: var(--pillHover); } .o:focus-visible { outline-offset: -2px; }
        .o > span:last-child { min-width: 0; } .o b, .o small { display: block; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .o b { font-weight: 600; } .o small { color: var(--pillInk2); font-size: 13px; }
        .av { width: 36px; height: 36px; border-radius: 8px; font-size: 14px; display: grid; place-items: center; font-weight: 600; flex: none; }
        .p.worried { box-shadow: 0 0 0 1.5px var(--badFill), 0 14px 40px rgba(0,0,0,.28); }
        .p.worried .t { color: var(--pillDanger); }
        .p.worried .b.primary { background: var(--badFill); color: #fff; }
        @media (forced-colors: active) { .p, .b, .x { border: 1px solid ButtonText; } }
      </style>
      <div class="p" role="dialog" aria-label="asukey"><span class="face"></span><div class="m"><div class="t"></div><p class="d"></p></div><button class="x" data-v="cancel">×</button><div class="l"></div><div class="a"></div></div>`);
      const $ = s => root.querySelector(s);
      $('.p').classList.toggle('many', !!list.length); $('.p').classList.toggle('say', say); $('.p').classList.toggle('worried', mood === 'worried');
      if (withSuki) $('.face').replaceChildren(face(mood, 26)); else { $('.face').classList.add('logo'); markup($('.face'), LOGO); }
      $('.t').textContent = title;
      // La page n'est pas asukey : le nom est toujours écrit quelque part dans la pilule.
      if (!/asukey/i.test(title + ' ' + (text || ''))) { const from = document.createElement('span'); from.className = 'from'; from.textContent = 'asukey'; $('.m').prepend(from); }
      if (say) $('.p').setAttribute('role', 'status');
      const d = $('.d'); if (text) d.textContent = text; else d.remove();
      const L = $('.l');
      for (const it of list) {
        const b = document.createElement('button'); b.className = 'o'; b.dataset.v = it.value;
        const av = document.createElement('span'); av.className = 'av'; const { text: letters, ...colors } = tile(it.name || it.label); av.textContent = letters; Object.assign(av.style, colors);
        const m = document.createElement('span'), name = document.createElement('b'), s = document.createElement('small');
        name.textContent = it.label; s.textContent = it.sub || ''; m.append(name, s);
        b.append(av, m); L.appendChild(b);
      }
      if (!list.length) L.remove();
      const A = $('.a');
      for (const a of actions) {
        const b = document.createElement('button'); b.className = 'b ' + (a.kind || ''); b.textContent = a.label; b.dataset.v = a.value;
        (a.kind === 'link' ? $('.m') : A).appendChild(b);
      }
      if (!A.childElementCount) A.remove();
      // Pas de croix quand un bouton dit déjà non (« Annuler », « Pas maintenant »), ni sur un message qui part seul.
      if (say || actions.some(a => a.value === 'cancel' || a.value === 'drop')) $('.x').remove();
      else { $('.x').setAttribute('aria-label', t('popupClose', 'Fermer')); if (!list.length) $('.p').appendChild($('.x')); }
      const finish = v => { if (current && current.host === host) current = null; host.remove(); resolve(v); };
      // Un clic sur Suki la replie : même réponse que la croix.
      if (withSuki) $('.face').dataset.v = 'cancel'; else $('.face').style.cursor = 'auto';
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
  function toast(text, mood) {
    panel({ title: text, mood });
    const mine = current; setTimeout(() => { if (current === mine) close(); }, Math.max(2200, text.length * 50)); // ne ferme que sa propre bulle
  }

  /* ---------- Connexion à l'application ---------- */
  async function ready(kind) {
    for (;;) {
      const s = await call('status', {});
      if (s.ok && s.unlocked) return true;
      if (s.ok && !s.unlocked) {
        const v = await panel({ mood: 'asleep', title: t('locked','asukey est verrouillé'), text: (kind === 'create' ? t('pkUnlockSave','Déverrouille asukey pour enregistrer ta clé d\'accès.') : t('pkUnlockUse','Déverrouille asukey pour utiliser ta clé d\'accès.')), actions: [{ label: t('pkOther','Autre méthode'), value: 'fallback' }, { label: t('open','Ouvrir asukey'), kind: 'primary', value: 'show' }] });
        if (v === 'show') { await call('show', {}); const ok = await waitUnlock(); if (ok) continue; return 'cancel'; }
        return v;
      }
      if (kind === 'get') return 'fallback'; // ne pas déranger pour une connexion si asukey n'est pas joignable
      const unpaired = s.error === 'UNPAIRED';
      const v = await panel({
        mood: 'curious',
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
      panel({ mood: 'focused', title: t('pkWaiting','En attente d\'asukey…'), text: t('pkWaitingText','Déverrouille l\'application, la page continuera toute seule.'), actions: [{ label: t('cancel','Annuler'), value: 'cancel' }] })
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
      mood: 'curious',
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
      toast(t('pkFailed','asukey n\'a pas pu enregistrer la clé'), 'worried'); throw err('NotAllowedError', r.error);
    }
    toast(t('pkSaved','Clé d\'accès enregistrée dans asukey'), 'happy');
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
      list: l.passkeys.map(k => ({ label: k.userName || k.displayName || k.title, sub: k.title + (k.vault ? ' · ' + k.vault : ''), name: k.title, value: k.id })),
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

  globalThis.__coffreUI = { panel, close, toast, call, markup, sukiOn: () => withSuki };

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
