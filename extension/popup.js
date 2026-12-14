// asukey — fenêtre de l'extension (0.1.5.1) : compte, recherche, générateur, nouvel élément ; liste des identifiants
// (suggestions pour le site ouvert, tous, favoris) ; fiche avec « Remplir automatiquement » et copie au clic.
// Le mot de passe n'est jamais affiché : il est copié à la demande (popup/copy) ou rempli dans la page (tab/fill).
const $ = s => document.querySelector(s);
// Textes à variable (0.4.1) : la valeur passe par chrome.i18n (placeholders), jamais par un remplacement après coup.
const withSubs = (s, subs) => s.replace(/\$(\d)/g, (_, n) => subs[n - 1] ?? '');
const t = (k, fr, ...subs) => { try { return chrome.i18n.getMessage(k, subs) || withSubs(fr || k, subs); } catch { return withSubs(fr || k, subs); } };
for (const el of document.querySelectorAll('[data-i18n]')) el.textContent = t(el.dataset.i18n);
for (const el of document.querySelectorAll('[data-i18n-ph]')) el.placeholder = t(el.dataset.i18nPh);
for (const el of document.querySelectorAll('[data-i18n-title]')) { el.title = t(el.dataset.i18nTitle); el.setAttribute('aria-label', el.title); }
document.documentElement.lang = chrome.i18n.getUILanguage().slice(0, 2);
const msg = (path, body) => new Promise(r => chrome.runtime.sendMessage({ path, body }, x => r(x || { ok: false, error: 'OFFLINE' })));
const browserName = () => /Edg\//.test(navigator.userAgent) ? 'Microsoft Edge' : /Firefox\//.test(navigator.userAgent) ? 'Firefox' : 'Google Chrome';
/** Icônes fixes de ce fichier sans innerHTML (0.1.9) : balisage SVG analysé puis copié. */
function svgMarkup(target, html) {
  const doc = new DOMParser().parseFromString(`<svg xmlns="http://www.w3.org/2000/svg">${html}</svg>`, 'image/svg+xml');
  target.replaceChildren(...[...doc.documentElement.childNodes].map(n => document.importNode(n, true)));
}
function htmlMarkup(target, html) {
  const doc = new DOMParser().parseFromString(`<body>${html}</body>`, 'text/html');
  target.replaceChildren(...[...doc.body.childNodes].map(n => document.importNode(n, true)));
}
const el = (tag, props = {}, ...kids) => { const e = Object.assign(document.createElement(tag), props); e.append(...kids.filter(k => k != null)); return e; };

let mode = localStorage.getItem('mode') || 'suggestions';
let items = [], selected = null, status = null, searchTimer = 0;

/* ---------- Tuiles à initiales (pastel stable dérivé du titre, comme dans asukey) ---------- */
function initials(s) {
  const w = (s || '?').replace(/[^\p{L}\p{N} ]/gu, ' ').trim().split(/\s+/);
  return (w.length > 1 ? w[0][0] + w[1][0] : (w[0] || '?').slice(0, 2)).replace(/^./, c => c.toUpperCase());
}
function pastel(s) {
  let h = 0; for (const ch of s || '') h = (h * 31 + ch.charCodeAt(0)) | 0;
  const hue = Math.abs(h % 360), dark = matchMedia('(prefers-color-scheme: dark)').matches;
  return dark ? [`hsl(${hue} 35% 32%)`, `hsl(${hue} 55% 85%)`] : [`hsl(${hue} 55% 86%)`, `hsl(${hue} 45% 32%)`];
}
function tile(title, cls = 'tile') {
  const [bg, fg] = pastel(title);
  return el('div', { className: cls, textContent: initials(title), style: `background:${bg};color:${fg}`, ariaHidden: 'true' });
}

function toast(text) {
  const n = $('#toast'); n.textContent = text; n.classList.remove('hidden');
  clearTimeout(toast.t); toast.t = setTimeout(() => n.classList.add('hidden'), 1600);
}

/* ---------- Menus ---------- */
function openMenu(anchor, entries) {
  const m = $('#menu'); m.replaceChildren();
  for (const e of entries) {
    const b = el('button', { textContent: e.label, className: e.check ? 'check' : '', role: 'menuitem' });
    b.onclick = () => { closeMenus(); e.run(); };
    m.append(b);
  }
  const r = anchor.getBoundingClientRect();
  m.classList.remove('hidden');
  const left = Math.min(r.left, document.body.clientWidth - m.offsetWidth - 8);
  Object.assign(m.style, { left: left + 'px', top: (r.bottom + 4) + 'px' });
  m.querySelector('button')?.focus();
}
function closeMenus() { $('#menu').classList.add('hidden'); $('#gen').classList.add('hidden'); }
document.addEventListener('click', e => { if (!e.target.closest('#menu, #gen, #acct, #mode, #genBtn, #more')) closeMenus(); });
document.addEventListener('keydown', e => { if (e.key === 'Escape') closeMenus(); });

/* ---------- État : association, verrouillé, hors ligne ---------- */
function gate(kind) {
  const g = $('#gate'); g.replaceChildren(); g.classList.remove('hidden'); $('#main').classList.add('hidden');
  g.append(el('img', { src: 'icon128.png', alt: '' }));
  if (kind === 'pair') {
    // 0.4.0 : « Connecter à asukey », puis « Autoriser » dans asukey. Le code d'association reste possible.
    const help = el('p', { textContent: t('popupConnectHelp', 'asukey va te demander d\'autoriser ce navigateur.') });
    const err = el('div', { className: 'err', role: 'alert' });
    const connect = el('button', { className: 'btn', textContent: t('popupConnect', 'Connecter à asukey') });
    connect.onclick = async () => {
      err.textContent = ''; connect.disabled = true;
      help.textContent = t('popupConnectWait', 'Clique sur « Autoriser » dans asukey.');
      const r = await msg('pair/request', { name: browserName() });
      connect.disabled = false;
      if (r.ok) { start(); return; }
      help.textContent = t('popupConnectHelp', 'asukey va te demander d\'autoriser ce navigateur.');
      err.textContent = r.error === 'PAIR_DENIED' ? t('popupConnectDenied', 'Refusé dans asukey.')
        : r.error === 'PAIR_BUSY' || r.error === 'PAIR_WAIT' ? t('popupConnectBusy', 'Une demande est déjà en cours. Réessaie dans quelques secondes.')
        : r.error === 'ROUTE' || r.error === 'METHOD' ? t('popupConnectOld', 'Mets asukey à jour pour te connecter en un clic, ou utilise un code.')
        // 0.4.1 : une version d'asukey antérieure à la 0.4.0 (souvent la version installée, restée ouverte près de l'horloge)
        // répond « UNPAIRED » à cette demande qu'elle ne connaît pas : ce n'est pas « injoignable ».
        : r.error === 'UNPAIRED' ? t('popupConnectOther', 'Une ancienne version d\'asukey répond. Quitte-la (icône près de l\'horloge), ou utilise un code.')
        : t('popupUnreachable');
    };
    const input = el('input', { placeholder: 'XXXX-XXXX', maxLength: 9, autocomplete: 'off', spellcheck: false, ariaLabel: 'Code' });
    const go = el('button', { className: 'btn sub', textContent: t('popupPair') });
    go.onclick = async () => {
      err.textContent = '';
      const r = await msg('pair', { code: input.value, name: browserName() });
      if (!r.ok) { err.textContent = t(r.error === 'PAIR_CODE' ? 'popupCodeBad' : r.error === 'PAIR_EXPIRED' ? 'popupCodeExpired' : 'popupUnreachable'); return; }
      start();
    };
    input.addEventListener('keydown', e => { if (e.key === 'Enter') go.click(); });
    const codeBox = el('div', { className: 'codebox hidden' }); codeBox.append(el('p', { textContent: t('popupPairHelp') }), input, go);
    const useCode = el('button', { className: 'link', textContent: t('popupUseCode', 'J\'ai un code d\'association') });
    useCode.onclick = () => { useCode.remove(); codeBox.classList.remove('hidden'); input.focus(); };
    g.append(el('h2', { textContent: t('popupUnpaired') }), help, connect, err, useCode, codeBox);
    setTimeout(() => connect.focus(), 50);
  } else if (kind === 'locked') {
    // 0.4.0 : « Déverrouiller » lance Windows Hello dans asukey ; cette fenêtre se rouvre (ou se recharge) toute seule après.
    const help = el('p', { textContent: t('popupLockedHelp2', 'Déverrouille asukey avec Windows Hello ou ton mot de passe maître.') });
    const err = el('div', { className: 'err', role: 'alert' });
    const unlock = el('button', { className: 'btn', textContent: t('unlock', 'Déverrouiller') });
    unlock.onclick = async () => {
      unlock.disabled = true; err.textContent = '';
      help.textContent = t('unlockingText', 'Valide Windows Hello ou saisis ton mot de passe maître dans asukey. Tes identifiants s\'afficheront ici.');
      const r = await msg('unlock', {});
      if (!r.ok) { unlock.disabled = false; err.textContent = t('popupUnreachable'); return; }
      if (r.unlocked) { start(); return; }
      for (const end = Date.now() + 120000; Date.now() < end;) {
        await new Promise(res => setTimeout(res, 700));
        const s = await msg('status', {});
        if (s.ok && s.unlocked) { start(); return; }
      }
      unlock.disabled = false;
    };
    g.append(el('h2', { textContent: t('popupLocked') }), help, unlock, err);
    setTimeout(() => unlock.focus(), 50);
  } else {
    g.append(el('h2', { textContent: t('popupOffline') }), el('p', { textContent: t('popupOfflineHelp', 'L\'extension fonctionne uniquement quand asukey est ouvert sur ton ordinateur.') }));
  }
}

/* ---------- Liste ---------- */
const MODES = {
  suggestions: { label: () => t('popupSuggestions', 'Suggestions'), icon: '<g fill="none" stroke="#0570eb" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M9.937 15.5A2 2 0 0 0 8.5 14.063l-6.135-1.582a.5.5 0 0 1 0-.962L8.5 9.936A2 2 0 0 0 9.937 8.5l1.582-6.135a.5.5 0 0 1 .963 0L14.063 8.5A2 2 0 0 0 15.5 9.937l6.135 1.581a.5.5 0 0 1 0 .964L15.5 14.063a2 2 0 0 0-1.437 1.437l-1.582 6.135a.5.5 0 0 1-.963 0z"/><path d="M20 3v4"/><path d="M22 5h-4"/></g>' },
  all: { label: () => t('popupAll', 'Tous les identifiants'), icon: '<g fill="none" stroke="#0570eb" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect width="7" height="7" x="3" y="3" rx="1"/><rect width="7" height="7" x="14" y="3" rx="1"/><rect width="7" height="7" x="14" y="14" rx="1"/><rect width="7" height="7" x="3" y="14" rx="1"/></g>' },
  fav: { label: () => t('popupFavorites', 'Favoris'), icon: '<path d="M11.525 2.295a.53.53 0 0 1 .95 0l2.31 4.679a2.123 2.123 0 0 0 1.595 1.16l5.166.756a.53.53 0 0 1 .294.904l-3.736 3.638a2.123 2.123 0 0 0-.611 1.878l.882 5.14a.53.53 0 0 1-.771.56l-4.618-2.428a2.122 2.122 0 0 0-1.973 0L6.396 21.01a.53.53 0 0 1-.77-.56l.881-5.139a2.122 2.122 0 0 0-.611-1.879L2.16 9.795a.53.53 0 0 1 .294-.906l5.165-.755a2.122 2.122 0 0 0 1.597-1.16z" fill="#f59e0b" stroke="#f59e0b" stroke-width="1.5" stroke-linejoin="round"/>' },
};
function showMode() {
  $('#modeText').textContent = $('#q').value.trim() ? t('popupResults', 'Résultats') : MODES[mode].label();
  svgMarkup($('#modeIcon'), MODES[mode].icon); // icônes fixes de ce fichier, aucun contenu externe
}
$('#mode').onclick = e => {
  e.stopPropagation();
  openMenu($('#mode'), Object.keys(MODES).map(k => ({ label: MODES[k].label(), check: k === mode, run: () => { mode = k; localStorage.setItem('mode', k); $('#q').value = ''; load(); } })));
};

async function load() {
  showMode();
  const r = await msg('popup/items', { mode, query: $('#q').value.trim() });
  if (!r.ok) { if (r.error === 'LOCKED') gate('locked'); else if (r.error === 'UNPAIRED') gate('pair'); else gate('offline'); return; }
  items = r.items || [];
  const list = $('#list'); list.replaceChildren();
  if (!items.length) {
    list.append(el('div', { className: 'empty', textContent: $('#q').value.trim() ? t('popupNoResult', 'Aucun résultat.') : mode === 'suggestions' ? t('popupNone') : t('popupEmpty', 'Aucun identifiant.') }));
    select(null); return;
  }
  for (const x of items) {
    const row = el('button', { className: 'row', role: 'option' }, tile(x.title), el('div', {}, el('b', { textContent: x.title }), el('small', { textContent: x.username || '—' })));
    row.dataset.id = x.id;
    row.onclick = () => select(x.id);
    row.ondblclick = () => fill(x.id);
    list.append(row);
  }
  select(items.some(x => x.id === selected) ? selected : items[0].id);
}

$('#list').addEventListener('keydown', e => {
  if (!['ArrowDown', 'ArrowUp', 'Enter'].includes(e.key)) return;
  e.preventDefault();
  const i = items.findIndex(x => x.id === selected);
  if (e.key === 'Enter') { if (selected) fill(selected); return; }
  const next = items[Math.max(0, Math.min(items.length - 1, i + (e.key === 'ArrowDown' ? 1 : -1)))];
  if (next) { select(next.id); $(`.row[data-id="${CSS.escape(next.id)}"]`)?.focus(); }
});
$('#q').addEventListener('input', () => { clearTimeout(searchTimer); searchTimer = setTimeout(load, 120); });
$('#q').addEventListener('keydown', e => { if (e.key === 'ArrowDown' || e.key === 'Enter') { e.preventDefault(); $('#list .row.on')?.focus(); if (e.key === 'Enter' && selected) fill(selected); } });

/* ---------- Fiche ---------- */
async function select(id) {
  selected = id;
  for (const r of document.querySelectorAll('.row')) r.classList.toggle('on', r.dataset.id === id);
  const d = $('#detail');
  if (!id) { d.replaceChildren(el('div', { className: 'none', textContent: t('popupPick', 'Sélectionne un identifiant') })); return; }
  const it = await msg('popup/item', { id });
  if (!it.ok || selected !== id) return;

  const fillBtn = el('button', { className: 'outline', textContent: t('popupAutofill', 'Remplir automatiquement') });
  fillBtn.disabled = !it.match;
  fillBtn.title = it.match ? '' : t('popupOtherSite', 'Cet identifiant n\'est pas enregistré pour le site ouvert');
  fillBtn.onclick = () => fill(id);
  const more = el('button', { className: 'icon', id: 'more', ariaLabel: t('popupMore', 'Plus d\'actions'), title: t('popupMore', 'Plus d\'actions') });
  htmlMarkup(more, '<svg width="16" height="16" viewBox="0 0 16 16" fill="currentColor"><circle cx="8" cy="3" r="1.5"/><circle cx="8" cy="8" r="1.5"/><circle cx="8" cy="13" r="1.5"/></svg>');
  more.onclick = e => {
    e.stopPropagation();
    openMenu(more, [
      { label: t('popupCopyUser', 'Copier le nom d\'utilisateur'), run: () => copy(id, 'username') },
      ...(it.hasPassword ? [{ label: t('popupCopyPassword', 'Copier le mot de passe'), run: () => copy(id, 'password') }] : []),
      ...(it.totp ? [{ label: t('popupCopyTotp', 'Copier le code 2FA'), run: () => copy(id, 'totp') }] : []),
      { label: t('popupOpen'), run: () => msg('show', {}) },
    ]);
  };
  const crumb = el('div', { className: 'crumb' });
  if (it.owner) { const [bg, fg] = pastel(it.owner); crumb.append(el('div', { className: 'av', textContent: initials(it.owner), style: `background:${bg};color:${fg}` }), el('span', { textContent: it.owner }), el('div', { className: 'sep' })); }
  crumb.append(el('div', { className: 'av', style: `background:${/^#[0-9a-f]{6}$/i.test(it.vaultColor) ? it.vaultColor : '#0570eb'}` }), el('span', { textContent: it.vault }));

  const card = el('div', { className: 'card' });
  const field = (label, value, f, extra) => {
    const b = el('button', { className: 'f', title: t('popupClickCopy', 'Cliquer pour copier') }, el('div', {}, el('small', { textContent: label }), value), extra);
    b.onclick = async () => {
      if (!(await copy(id, f, true)) || b.querySelector('.copied')) return;
      const c = el('span', { className: 'copied', textContent: t('popupCopied') });
      if (extra) extra.classList.add('hidden');
      b.append(c);
      setTimeout(() => { c.remove(); if (extra) extra.classList.remove('hidden'); }, 1300);
    };
    card.append(b);
  };
  if (it.username) field(t('popupUsername', 'nom d\'utilisateur'), el('span', { className: 'v', textContent: it.username }), 'username');
  if (it.hasPassword) {
    let str = null;
    if (it.strength) {
      const dark = matchMedia('(prefers-color-scheme: dark)').matches; // couleurs de robustesse de l'app (Theme.BadFill, WarnFill, GoodFill)
      const colors = dark ? ['#d13438', '#d13438', '#e07b00', '#16a34a', '#16a34a'] : ['#c42b1c', '#c42b1c', '#c25e00', '#0f7b0f', '#0f7b0f'], s = it.strength.score, c = 2 * Math.PI * 7;
      str = el('span', { className: 'str' }, it.strength.label);
      const ring = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
      ring.setAttribute('width', '18'); ring.setAttribute('height', '18'); ring.setAttribute('viewBox', '0 0 18 18');
      svgMarkup(ring, `<circle cx="9" cy="9" r="7" fill="none" stroke="currentColor" stroke-opacity=".18" stroke-width="2.4"/><circle cx="9" cy="9" r="7" fill="none" stroke="${colors[s]}" stroke-width="2.4" stroke-linecap="round" stroke-dasharray="${c * (s + 1) / 5} ${c}" transform="rotate(-90 9 9)"/>`);
      str.append(ring);
    }
    field(t('popupPassword', 'mot de passe'), el('span', { className: 'v dots', textContent: '••••••••••' }), 'password', str);
  }
  if (it.totp) field(t('popupTotp', 'code 2FA'), el('span', { className: 'v', textContent: it.totp.code.replace(/^(\d{3})(\d{3})$/, '$1 $2') }), 'totp', el('span', { className: 'str', textContent: it.totp.left + ' s' }));

  const sites = el('div', { className: 'sites' });
  for (const u of it.urls || []) {
    let a;
    try {
      const url = new URL(/^[a-z]+:\/\//i.test(u) ? u : 'https://' + u);
      if (!/^https?:$/.test(url.protocol)) continue;
      const rest = url.pathname + url.search === '/' ? '' : url.pathname + url.search;
      a = el('a', { href: url.href, target: '_blank', rel: 'noopener noreferrer' }, url.protocol + '//', el('b', { textContent: url.host }), rest);
    } catch { continue; }
    sites.append(el('small', { textContent: t('popupWebsite', 'site web') }), a);
  }

  d.replaceChildren(
    el('div', { className: 'dhead' }, crumb, fillBtn, more),
    el('div', { className: 'scroll' }, el('div', { className: 'hero' }, tile(it.title), el('h1', { textContent: it.title })), card.childElementCount ? card : null, sites.childElementCount ? sites : null));
}

async function copy(id, field, quiet) {
  const r = await msg('popup/copy', { id, field });
  if (!r.ok) { toast(t('popupCopyFailed', 'Copie impossible')); return false; }
  await navigator.clipboard.writeText(r.value).catch(() => {});
  if (!quiet) toast(t('popupCopied'));
  return true;
}

async function fill(id) {
  const r = await msg('tab/fill', { id });
  if (r.ok) window.close(); else toast(r.error === 'NO_FIELD' ? t('popupNoField', 'Aucun champ de connexion sur cette page') : t('popupFillFailed', 'Remplissage impossible'));
}

/* ---------- Barre du haut ---------- */
$('#acct').onclick = e => {
  e.stopPropagation();
  openMenu($('#acct'), [
    { label: t('popupOpen'), run: () => msg('show', {}) },
    { label: t('popupUnpair'), run: async () => { await msg('unpair', {}); start(); } },
  ]);
};
$('#add').onclick = async () => { await msg('show', {}); window.close(); };

function colorPw(s) {
  const c = $('#pw'); c.replaceChildren();
  for (const ch of s) c.append(/\d/.test(ch) ? el('i', { textContent: ch }) : /[^\p{L}\p{N}]/u.test(ch) ? el('u', { textContent: ch }) : document.createTextNode(ch));
}
let generated = '';
async function regen() { const r = await msg('generate', {}); if (r.ok) { generated = r.password; colorPw(generated); } }
$('#genBtn').onclick = async e => { e.stopPropagation(); $('#menu').classList.add('hidden'); const g = $('#gen'); g.classList.toggle('hidden'); if (!g.classList.contains('hidden')) await regen(); };
$('#regen').onclick = regen;
$('#copyPw').onclick = async () => { await navigator.clipboard.writeText(generated).catch(() => {}); toast(t('popupCopied')); closeMenus(); };

/* ---------- Démarrage ---------- */
/* ---------- Deux gestionnaires de mots de passe à la fois (0.1.9, revu en 0.4.1) ----------
   Deux bulles, deux listes à chaque connexion. Deux cas, sans nommer l'autre gestionnaire (l'utilisateur sait lequel) :
   - une autre extension (1Password, Bitwarden…), repérée dans une page : « Ouvrir les extensions » pour la désactiver ;
   - le gestionnaire intégré du navigateur : avec l'autorisation facultative « privacy » (demandée seulement au clic),
     asukey coupe l'enregistrement des mots de passe (et, dans Chrome et Edge, le remplissage des cartes et adresses).
     Sans cette autorisation, son état est inconnu : on propose de le couper sans affirmer qu'il est actif. */
const PRIVACY = { permissions: ['privacy'] };
const hasPermission = p => new Promise(r => chrome.permissions.contains(p, x => r(!chrome.runtime.lastError && x)));
function browserSettings() {
  const s = chrome.privacy?.services;
  if (!s) return [];
  return [s.passwordSavingEnabled, s.autofillCreditCardEnabled, s.autofillAddressEnabled].filter(Boolean);
}
async function builtInActive() {
  for (const setting of browserSettings()) {
    const d = await new Promise(r => setting.get({}, x => r(chrome.runtime.lastError ? null : x)));
    if (d && d.value && d.levelOfControl !== 'not_controllable') return true;
  }
  return false;
}
async function makeDefault() {
  const granted = await new Promise(r => chrome.permissions.request(PRIVACY, ok => r(!chrome.runtime.lastError && ok)));
  if (!granted) return false;
  let ok = true;
  for (const setting of browserSettings())
    ok = await new Promise(r => setting.set({ value: false }, () => r(!chrome.runtime.lastError))) && ok;
  return ok;
}
/** Page des extensions du navigateur (Firefox n'autorise pas à l'ouvrir : on l'indique). */
function openExtensions() {
  if (/Firefox\//.test(navigator.userAgent)) { toast(t('otherPmFirefox', 'Ouvre Modules et thèmes (Ctrl+Maj+A) pour désactiver l\'autre gestionnaire.')); return false; }
  chrome.tabs.create({ url: /Edg\//.test(navigator.userAgent) ? 'edge://extensions' : 'chrome://extensions' });
  return true;
}
function showNotice(text, yes, onYes, dismissKey) {
  const box = $('#defaultPm');
  $('#defaultPmText').textContent = text;
  $('#defaultPmYes').textContent = yes;
  $('#defaultPmNo').textContent = t('defaultPmNo', 'Plus tard');
  box.classList.remove('hidden');
  $('#defaultPmYes').onclick = async () => { if (await onYes()) box.classList.add('hidden'); };
  $('#defaultPmNo').onclick = async () => { box.classList.add('hidden'); await chrome.storage.local.set({ [dismissKey]: true }); };
}
async function checkDefault() {
  const local = await chrome.storage.local.get(['otherPmDismissed', 'defaultPmDismissed']);
  // 1. Une autre extension de gestion de mots de passe, repérée dans une page pendant cette session.
  if (!local.otherPmDismissed && (await chrome.storage.session.get('otherManager')).otherManager) {
    showNotice(t('otherPmText', 'Un autre gestionnaire de mots de passe est aussi actif. Tu auras deux propositions à chaque connexion.'),
      t('otherPmYes', 'Ouvrir les extensions'), async () => openExtensions(), 'otherPmDismissed');
    return;
  }
  // 2. Le gestionnaire intégré du navigateur : affirmé seulement s'il a pu être vérifié.
  if (local.defaultPmDismissed) return;
  const checked = await hasPermission(PRIVACY);
  if (checked && !(await builtInActive())) return;
  showNotice(checked
      ? t('defaultPmText', 'Le gestionnaire de mots de passe du navigateur est aussi actif. Tu auras deux propositions à chaque connexion.')
      : t('defaultPmMaybe', 'Pour éviter deux propositions à chaque connexion, asukey peut couper le gestionnaire de mots de passe du navigateur.'),
    t('defaultPmYes', 'Utiliser asukey seul'), async () => {
      if (await makeDefault()) { toast(t('defaultPmDone', 'asukey est maintenant le seul gestionnaire de mots de passe de ce navigateur.')); return true; }
      toast(t('defaultPmFailed', 'Changement refusé par le navigateur. Ce réglage est peut-être imposé.')); return false;
    }, 'defaultPmDismissed');
}

async function start() {
  status = await msg('status', {});
  $('#gate').classList.add('hidden'); $('#main').classList.remove('hidden');
  if (!status.ok && status.error === 'UNPAIRED') {
    // Autorisé dans asukey pendant que cette fenêtre était fermée (0.4.0) : on récupère l'association.
    const c = await msg('pair/claim', {});
    if (c.ok) status = await msg('status', {});
  }
  if (!status.ok) { gate(status.error === 'UNPAIRED' ? 'pair' : 'offline'); return; }
  $('#acctName').textContent = status.user ? 'asukey · ' + status.user : 'asukey';
  if (!status.unlocked) { gate('locked'); return; }
  checkDefault();
  await load();
  $('#q').focus();
}
start();
