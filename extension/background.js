// asukey — service worker : seul point de contact avec l'application (127.0.0.1:47920).
// L'origine transmise à asukey vient toujours du navigateur (sender), jamais de la page.
// Liste des suffixes publics (0.1.6.1) : même règle « même site » que l'application. Chrome : importScripts ;
// Firefox : psl.js est chargé avant ce fichier par le manifeste.
if (typeof AsukeyPSL === 'undefined' && typeof importScripts === 'function') importScripts('psl.js');
const BASE = 'http://127.0.0.1:47920/v1/';
const PAGE_ROUTES = ['status', 'show', 'unlock', 'never/save', 'passkey/list', 'passkey/create', 'passkey/get', 'login/list', 'login/fill', 'generate', 'username', 'alias/new', 'fill/list', 'fill/get'];
// Formulaires intégrés (iframes, 0.1.8) : remplissage et enregistrement seulement ; jamais de passkey. L'origine est
// toujours celle du cadre, donnée par le navigateur : un cadre ne voit que les identifiants de son propre site.
const FRAME_ROUTES = ['status', 'show', 'unlock', 'never/save', 'login/list', 'login/fill', 'generate', 'username', 'alias/new', 'fill/list', 'fill/get'];
const WEB = /^https:|^http:\/\/(localhost|127\.0\.0\.1)[:/]/;
const SSO_PROVIDERS = ['Google', 'Apple', 'Microsoft', 'Facebook', 'GitHub'];
const PENDING_MS = 180_000; // 3 minutes : le temps de déverrouiller asukey si besoin (0.1.5.1)

async function call(path, body) {
  const { token } = await chrome.storage.local.get('token');
  const ctl = new AbortController(); const t = setTimeout(() => ctl.abort(), path === 'show' || path === 'unlock' ? 5000 : 120000);
  try {
    const r = await fetch(BASE + path, {
      method: 'POST', signal: ctl.signal,
      headers: { 'content-type': 'application/json', ...(token ? { authorization: 'Bearer ' + token } : {}) },
      body: JSON.stringify(body || {})
    });
    const j = await r.json();
    // Réglage de Suki (1.0.0), gardé pour les moments où asukey ne répond pas.
    if (path === 'status' && j && j.suki && j.suki !== (await chrome.storage.local.get('suki')).suki) await chrome.storage.local.set({ suki: j.suki });
    if (j && j.error === 'UNPAIRED' && token) await chrome.storage.local.remove('token');
    return j;
  } catch { return { ok: false, error: 'OFFLINE' }; }
  finally { clearTimeout(t); }
}

// Identifiants soumis en attente de confirmation (mémoire de session uniquement, jamais sur disque).
const pendingKey = tabId => 'pending:' + tabId;
async function putPending(tabId, data) { await chrome.storage.session.set({ [pendingKey(tabId)]: { ...data, t: Date.now() } }); }
async function getPending(tabId) {
  const k = pendingKey(tabId); const v = (await chrome.storage.session.get(k))[k];
  if (!v || Date.now() - v.t > PENDING_MS) { if (v) await chrome.storage.session.remove(k); return null; }
  return v;
}
chrome.tabs.onRemoved.addListener(id => { chrome.storage.session.remove([pendingKey(id), 'user:' + id, 'continue:' + id]); badgeAt.delete(id); });

// Icône de la barre d'outils (0.4.0) : nombre d'identifiants pour le site ouvert, et l'état d'asukey dans l'info-bulle
// (verrouillé, pas lancé, pas associé). La page la redemande à son chargement et quand elle revient au premier plan.
const badgeAt = new Map();
const msgText = (k, fr, ...subs) => { try { return chrome.i18n.getMessage(k, subs) || fr; } catch { return fr; } };
async function refreshBadge(tabId, origin) {
  if (!chrome.action || Date.now() - (badgeAt.get(tabId) || 0) < 2500) return;
  badgeAt.set(tabId, Date.now());
  let text = '', title = 'asukey', alert = false;
  const { token } = await chrome.storage.local.get('token');
  const s = token ? await call('status', {}) : { ok: false, error: 'UNPAIRED' };
  if (!s.ok) {
    alert = s.error === 'UNPAIRED';
    text = alert ? '!' : '';
    title = alert ? msgText('notPaired', 'Associe ce navigateur dans asukey') : msgText('notRunning', 'asukey n\'est pas lancé');
  } else if (!s.unlocked) title = msgText('locked', 'asukey est verrouillé');
  else {
    const l = await call('login/list', { origin });
    const n = l.ok && Array.isArray(l.logins) ? l.logins.length : 0;
    const host = new URL(origin).hostname.replace(/^www\./, '');
    text = n ? (n > 9 ? '9+' : String(n)) : '';
    title = n === 1 ? msgText('toolOne', '1 identifiant pour $1', host) : n ? msgText('toolCount', '$1 identifiants pour $2', String(n), host) : 'asukey';
  }
  try {
    await chrome.action.setBadgeText({ tabId, text });
    await chrome.action.setBadgeBackgroundColor({ tabId, color: alert ? '#c42b1c' : '#0570eb' });
    if (chrome.action.setBadgeTextColor) await chrome.action.setBadgeTextColor({ tabId, color: '#ffffff' });
    await chrome.action.setTitle({ tabId, title });
  } catch { /* onglet fermé entre-temps */ }
}

// Déverrouillage demandé depuis la fenêtre de l'extension (0.4.0) : asukey lance Windows Hello ; la fenêtre de
// l'extension se ferme quand asukey passe devant, elle est donc rouverte une fois le coffre ouvert (si le navigateur le permet).
let unlocking = false;
async function unlockFromPopup() {
  if (unlocking) return { ok: true };
  unlocking = true;
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    const origin = tab && tab.url && WEB.test(tab.url) ? new URL(tab.url).origin : undefined;
    const r = await call('unlock', origin ? { origin } : {});
    if (!r.ok || r.unlocked) { unlocking = false; return r.ok ? { ok: true, unlocked: true } : r; }
    (async () => {
      try {
        for (const end = Date.now() + 120000; Date.now() < end;) {
          await new Promise(res => setTimeout(res, 800));
          await chrome.storage.session.get('pairAsk'); // appel d'API : garde le service worker actif pendant l'attente
          const s = await call('status', {});
          if (!s.ok) return;
          if (s.unlocked) {
            if (tab && tab.id >= 0) { badgeAt.delete(tab.id); if (origin) refreshBadge(tab.id, origin); }
            try { await chrome.action.openPopup(); } catch { /* Firefox ou fenêtre sans focus : l'icône suffit */ }
            return;
          }
        }
      } finally { unlocking = false; }
    })();
    return { ok: true, unlocked: false };
  } catch { unlocking = false; return { ok: false, error: 'OFFLINE' }; }
}

// Raccourci clavier et menu contextuel (0.2.1). La page n'envoie rien : l'action part du navigateur vers le cadre
// concerné, qui ouvre la même bulle qu'un clic sur l'icône asukey du champ.
const WEB_TAB = tab => tab && tab.id >= 0 && tab.url && /^https:|^http:\/\/(localhost|127\.0\.0\.1)[:/]/.test(tab.url);
function menus() {
  if (!chrome.contextMenus) return;
  chrome.contextMenus.removeAll(() => {
    const contexts = ['editable'];
    const documentUrlPatterns = ['https://*/*', 'http://localhost/*', 'http://127.0.0.1/*'];
    chrome.contextMenus.create({ id: 'asukey-fill', title: chrome.i18n.getMessage('ctxFill') || 'Remplir avec asukey', contexts, documentUrlPatterns });
    chrome.contextMenus.create({ id: 'asukey-generate', title: chrome.i18n.getMessage('ctxGenerate') || 'Générer un mot de passe', contexts, documentUrlPatterns });
    chrome.contextMenus.create({ id: 'asukey-user', title: chrome.i18n.getMessage('ctxUser') || 'Générer un nom d\'utilisateur', contexts, documentUrlPatterns });
  });
}
chrome.runtime.onInstalled.addListener(menus);
chrome.runtime.onStartup && chrome.runtime.onStartup.addListener(menus);
if (chrome.contextMenus) chrome.contextMenus.onClicked.addListener((info, tab) => {
  if (!WEB_TAB(tab)) return;
  const action = { 'asukey-fill': 'menu', 'asukey-generate': 'generate', 'asukey-user': 'user' }[info.menuItemId];
  if (action) chrome.tabs.sendMessage(tab.id, { coffre: 'action', action, from: 'context' }, { frameId: info.frameId || 0 }).catch(() => {});
});
if (chrome.commands) chrome.commands.onCommand.addListener(async (command, tab) => {
  if (command !== 'fill-login') return;
  if (!tab) [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!WEB_TAB(tab)) return;
  // Tous les cadres reçoivent la demande : seul celui qui a le focus (ou la page, à défaut) y répond.
  chrome.tabs.sendMessage(tab.id, { coffre: 'action', action: 'menu', from: 'key' }).catch(() => {});
});

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (!msg || typeof msg.path !== 'string') return;
  const fromPopup = sender.id === chrome.runtime.id && !!sender.url && sender.url.startsWith(chrome.runtime.getURL(''));
  (async () => {
    if (fromPopup) {
      if (msg.path === 'pair') {
        const r = await call('pair', msg.body);
        if (r.ok) await chrome.storage.local.set({ token: r.token });
        return { ok: r.ok, error: r.error };
      }
      if (msg.path === 'unpair') { await chrome.storage.local.remove('token'); return { ok: true }; }
      // Association en un clic (0.4.0) : asukey demande « Autoriser ce navigateur ? ». La fenêtre de l'extension se
      // ferme quand asukey passe devant : la demande est gardée (2 minutes) et réclamée à sa prochaine ouverture.
      if (msg.path === 'pair/request') {
        const bytes = crypto.getRandomValues(new Uint8Array(32));
        const secret = btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
        await chrome.storage.session.set({ pairAsk: { secret, t: Date.now() } });
        const r = await call('pair/request', { secret, name: (msg.body || {}).name });
        if (r.ok && r.token) { await chrome.storage.local.set({ token: r.token }); await chrome.storage.session.remove('pairAsk'); }
        else if (r.error !== 'OFFLINE') await chrome.storage.session.remove('pairAsk');
        return { ok: !!(r.ok && r.token), error: r.error };
      }
      if (msg.path === 'pair/claim') {
        const ask = (await chrome.storage.session.get('pairAsk')).pairAsk;
        if (!ask || Date.now() - ask.t > 150000) return { ok: false, error: 'NONE' };
        const r = await call('pair/claim', { secret: ask.secret });
        if (r.ok && r.token) { await chrome.storage.local.set({ token: r.token }); await chrome.storage.session.remove('pairAsk'); return { ok: true }; }
        if (r.error !== 'PAIR_PENDING') await chrome.storage.session.remove('pairAsk');
        return { ok: false, error: r.error };
      }
      if (msg.path === 'status' || msg.path === 'show' || msg.path === 'generate') return call(msg.path, {});
      if (msg.path === 'unlock') return unlockFromPopup();
      if (msg.path === 'tab/logins') {
        const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
        if (!tab || !tab.url || !/^https:|^http:\/\/(localhost|127\.0\.0\.1)[:/]/.test(tab.url)) return { ok: true, logins: [] };
        return call('login/list', { origin: new URL(tab.url).origin });
      }
      // Fenêtre de l'extension (0.1.5.1) : liste et fiche, avec l'origine de l'onglet ouvert (jamais fournie par une page).
      if (msg.path === 'popup/items' || msg.path === 'popup/item') {
        const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
        const origin = tab && tab.url && /^https:|^http:\/\/(localhost|127\.0\.0\.1)[:/]/.test(tab.url) ? new URL(tab.url).origin : '';
        return call(msg.path, { ...(msg.body || {}), origin });
      }
      if (msg.path === 'popup/copy' || msg.path === 'popup/change') return call(msg.path, msg.body || {});
      if (msg.path === 'tab/fill') {
        const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
        if (!tab) return { ok: false, error: 'TAB' };
        // Page principale d'abord, puis les formulaires intégrés (0.1.8) : seul un cadre qui a un champ répond.
        const top = await chrome.tabs.sendMessage(tab.id, { coffre: 'fill', id: msg.body.id }, { frameId: 0 }).catch(() => null);
        if (top && top.ok) return top;
        const any = await chrome.tabs.sendMessage(tab.id, { coffre: 'fill', id: msg.body.id, frames: true }).catch(() => null);
        return any || top || { ok: false, error: 'TAB' };
      }
      return { ok: false, error: 'ROUTE' };
    }

    // Messages des scripts de contenu : origine imposée par le navigateur (celle du cadre qui envoie).
    if (!sender.tab || typeof sender.frameId !== 'number') return { ok: false, error: 'FRAME' };
    const origin = sender.origin || new URL(sender.url).origin;
    if (!WEB.test(origin + '/')) return { ok: false, error: 'FRAME' };
    const tabId = sender.tab.id, inFrame = sender.frameId !== 0;
    // Cadre intégré : quel site l'affiche ? (avertissement quand ce n'est pas le même site)
    if (msg.path === 'frame/info') {
      const top = sender.tab.url && WEB.test(sender.tab.url) ? new URL(sender.tab.url).hostname : '';
      const host = new URL(origin).hostname;
      return { ok: true, frame: inFrame, host, top, sameSite: !inFrame || (!!top && AsukeyPSL.sameSite(host, top)) };
    }

    if (msg.path === 'badge/refresh') { if (!inFrame) refreshBadge(tabId, origin); return { ok: true }; }
    // Autre gestionnaire de mots de passe vu dans une page (0.4.1) : sa présence seulement, gardée pour la session.
    if (msg.path === 'others/seen') {
      if (inFrame) return { ok: false };
      await chrome.storage.session.set({ otherManager: Date.now() });
      return { ok: true };
    }
    // Identifiant sur deux pages : élément choisi sur la page du nom d'utilisateur, proposé sur celle du mot de passe.
    // Étape suivante (0.1.8) : « password » (mot de passe sur la page suivante) ou « otp » (code 2FA ensuite).
    const stepKind = k => k === 'otp' ? 'otp' : 'password';
    if (msg.path === 'continue/put') {
      if (typeof (msg.body || {}).id !== 'string') return { ok: false };
      await chrome.storage.session.set({ ['continue:' + tabId]: { id: msg.body.id, kind: stepKind(msg.body.kind), host: new URL(origin).hostname, t: Date.now() } });
      return { ok: true };
    }
    if (msg.path === 'continue/take') {
      const k = 'continue:' + tabId; const v = (await chrome.storage.session.get(k))[k];
      if (!v || v.kind !== stepKind((msg.body || {}).kind)) return { ok: true };
      await chrome.storage.session.remove(k);
      const host = new URL(origin).hostname, same = AsukeyPSL.sameSite(host, v.host);
      return same && Date.now() - v.t < 180000 ? { ok: true, id: v.id } : { ok: true };
    }
    // Connexion en deux pages (0.1.5.1) : identifiant de la première page, repris avec le mot de passe de la seconde.
    const sameSite = AsukeyPSL.sameSite;
    if (msg.path === 'user/put') {
      const u = String((msg.body || {}).username || '').trim().slice(0, 300);
      if (u) await chrome.storage.session.set({ ['user:' + tabId]: { username: u, host: new URL(origin).hostname, t: Date.now() } });
      return { ok: true };
    }
    if (msg.path === 'pending/put') {
      const b = msg.body || {};
      if (typeof b.password !== 'string' || !b.password || b.password.length > 4096) return { ok: false };
      let username = String(b.username || '').slice(0, 300);
      if (!username) {
        const k = 'user:' + tabId; const u = (await chrome.storage.session.get(k))[k];
        if (u && Date.now() - u.t < 300000 && sameSite(new URL(origin).hostname, u.host)) username = u.username;
      }
      await putPending(tabId, { origin, username, password: b.password });
      return { ok: true };
    }
    // « Continuer avec Google » (0.2.0) : le service de connexion est gardé pendant l'aller-retour chez Google, Apple…
    // et la bulle s'affiche au retour sur le site (jamais sur la page du service de connexion).
    if (msg.path === 'sso/put') {
      const provider = String((msg.body || {}).provider || '');
      if (!SSO_PROVIDERS.includes(provider) || inFrame) return { ok: false };
      const cur = await getPending(tabId);
      if (cur && cur.password) return { ok: true }; // un mot de passe en attente passe avant
      await putPending(tabId, { origin, sso: provider });
      return { ok: true };
    }
    if (msg.path === 'pending/check') {
      const p = await getPending(tabId); if (!p) return { ok: true, state: 'none' };
      if (p.sso) {
        if (!sameSite(new URL(origin).hostname, new URL(p.origin).hostname)) return { ok: true, state: 'none' }; // encore chez le service
        const r = await call('sso/match', { origin: p.origin, provider: p.sso });
        if (!r.ok && r.error === 'LOCKED') return { ok: true, state: 'locked', sso: p.sso, host: new URL(p.origin).hostname };
        if (!r.ok || r.state === 'same' || r.state === 'none' || r.state === 'readonly') await chrome.storage.session.remove(pendingKey(tabId));
        return r.ok ? { ok: true, state: r.state, title: r.title, sso: p.sso, host: new URL(p.origin).hostname } : r;
      }
      const r = await call('login/match', { origin: p.origin, username: p.username, password: p.password });
      // asukey verrouillé (0.1.5.1) : la demande est gardée, la bulle propose de déverrouiller puis d'enregistrer.
      if (!r.ok && r.error === 'LOCKED') return { ok: true, state: 'locked', username: p.username, host: new URL(p.origin).hostname };
      if (!r.ok || r.state === 'same' || r.state === 'none' || r.state === 'readonly' || r.state === 'never') await chrome.storage.session.remove(pendingKey(tabId));
      return r.ok ? { ok: true, state: r.state, title: r.title, username: p.username, host: new URL(p.origin).hostname, lookalike: r.lookalike || null } : r;
    }
    if (msg.path === 'pending/save' || msg.path === 'pending/drop') {
      const p = await getPending(tabId); await chrome.storage.session.remove(pendingKey(tabId));
      if (!p || msg.path === 'pending/drop') return { ok: true };
      if (p.sso) {
        const m = await call('sso/match', { origin: p.origin, provider: p.sso });
        if (!m.ok) return m;
        return call('sso/save', { origin: p.origin, provider: p.sso, id: m.state === 'update' ? m.id : undefined });
      }
      const m = await call('login/match', { origin: p.origin, username: p.username, password: p.password });
      if (!m.ok) return m;
      return call('login/save', { origin: p.origin, username: p.username, password: p.password, id: m.state === 'update' ? m.id : undefined });
    }
    if (!PAGE_ROUTES.includes(msg.path) || (inFrame && !FRAME_ROUTES.includes(msg.path))) return { ok: false, error: 'ROUTE' };
    return call(msg.path, { ...(msg.body || {}), origin });
  })().then(sendResponse);
  return true;
});
