// asukey — fenêtre de l'extension (0.1.5.1) : compte, recherche, générateur, nouvel élément ; liste des identifiants
// (site ouvert, tous, favoris) ; fiche avec « Remplir » et copie au clic. 1.0.1 : les écrans de l'application Windows
// (feuille arrondie, tuiles de couleur, menus en liste, alerte en tête de la fiche).
// Le mot de passe n'est jamais affiché : il est copié à la demande (popup/copy) ou rempli dans la page (tab/fill).
const $ = s => document.querySelector(s);
// Textes à variable (0.4.1) : la valeur passe par chrome.i18n (placeholders), jamais par un remplacement après coup.
const withSubs = (s, subs) => s.replace(/\$(\d)/g, (_, n) => subs[n - 1] ?? '');
const t = (k, fr, ...subs) => { try { return chrome.i18n.getMessage(k, subs) || withSubs(fr || k, subs); } catch { return withSubs(fr || k, subs); } };
for (const el of document.querySelectorAll('[data-i18n]')) el.textContent = t(el.dataset.i18n);
for (const el of document.querySelectorAll('[data-i18n-ph]')) el.placeholder = t(el.dataset.i18nPh);
for (const el of document.querySelectorAll('[data-i18n-title]')) { el.title = t(el.dataset.i18nTitle); el.setAttribute('aria-label', el.title); }
{ const style = document.createElement('style'); style.textContent = AsukeySuki.vars(':root'); document.head.append(style); }
document.documentElement.lang = chrome.i18n.getUILanguage().slice(0, 2);
const msg = (path, body) => new Promise(r => chrome.runtime.sendMessage({ path, body }, x => r(x || { ok: false, error: 'OFFLINE' })));
const browserName = () => /Edg\//.test(navigator.userAgent) ? 'Microsoft Edge' : /Firefox\//.test(navigator.userAgent) ? 'Firefox' : 'Google Chrome';
const el = (tag, props = {}, ...kids) => { const e = Object.assign(document.createElement(tag), props); e.append(...kids.filter(k => k != null)); return e; };

let mode = localStorage.getItem('mode') || 'suggestions';
let items = [], selected = null, status = null, searchTimer = 0, otpTimer = 0;

/* ---------- Tuiles et icônes de l'application ---------- */
function tile(title) {
  const { text, ...colors } = AsukeySuki.tile(title), e = el('div', { className: 'tile', textContent: text, ariaHidden: 'true' });
  Object.assign(e.style, colors); return e;
}
const ICONS = { // Lucide, comme dans asukey
  open: ['M15 3h6v6', 'M10 14 21 3', 'M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6'],
  unlink: ['m18.84 12.25 1.72-1.71a5 5 0 0 0-7.07-7.07l-1.72 1.71', 'm5.17 11.75-1.71 1.71a5 5 0 0 0 7.07 7.07l1.71-1.71', 'M8 2v3', 'M2 8h3', 'M16 19v3', 'M19 16h3'],
  key: ['m15.5 7.5 2.3 2.3a1 1 0 0 0 1.4 0l2.1-2.1a1 1 0 0 0 0-1.4L19 4', 'm21 2-9.6 9.6', 'M13 15.5a5.5 5.5 0 1 1-11 0 5.5 5.5 0 0 1 11 0'],
  check: ['M20 6 9 17l-5-5'],
};
function icon(name, size = 18) {
  const make = (n, a) => { const e = document.createElementNS('http://www.w3.org/2000/svg', n); for (const k in a) e.setAttribute(k, a[k]); return e; };
  const svg = make('svg', { width: size, height: size, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': 2, 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' });
  svg.append(...ICONS[name].map(d => make('path', { d }))); return svg;
}

/* ---------- Suki (1.0.0) ----------
   Au repos, une petite pilule ; un clic, et elle donne le conseil de l'identifiant ouvert. Elle ne parle d'elle-même que
   pour un mot de passe trouvé dans une fuite, et porte les messages courts. Réglage : asukey › Apparence › Suki ;
   « Jamais » garde les messages, sans visage. Les conseils sont calculés par asukey, sur cet ordinateur.
   Sans elle (1.0.1) : le problème du mot de passe est un bloc en tête de la fiche, la proposition du navigateur une carte violette. */
const suki = { mode: 'always', message: null, notice: null, advice: null, open: false, later: [], timer: 0 };
const withFace = () => AsukeySuki.shown && suki.mode !== 'never';
function drawSuki() {
  const box = $('#suki'), a = suki.advice;
  const now = suki.message || suki.notice || (suki.open && a) || null;
  document.body.classList.toggle('talking', !!now && now !== suki.message);
  if (now && box.shown === now) return;
  box.shown = now; box.replaceChildren();
  if (now) {
    const text = el('p', {}, now.detail ? el('b', { textContent: now.title }) : now.title, now.detail || null);
    const bubble = el('div', { className: 'pill say' + (now === suki.message ? ' short' : '') + (withFace() ? '' : ' plain') + (now === suki.notice && !AsukeySuki.shown ? ' tip' : '') }, withFace() ? foldable(now) : null, text);
    for (const [label, run, main] of now.buttons || []) { const b = el('button', { textContent: label, className: main ? 'main' : '' }); b.onclick = run; bubble.append(b); }
    box.append(bubble);
  } else if (a && withFace()) {
    const ask = t('sukiAsk', 'Demander un conseil à Suki');
    const coin = el('button', { className: 'pill coin', title: ask, ariaLabel: ask }, AsukeySuki.face(a.kind === 'ok' ? 'calm' : a.kind === 'breached' ? 'worried' : 'curious', 34, true));
    coin.onclick = () => { suki.open = true; drawSuki(); $('#suki button:last-child')?.focus(); };
    box.append(coin);
  }
}
/** Suki dans sa bulle : un clic la replie, comme dans l'application. */
function foldable(now) {
  const label = t('sukiFold', 'Replier Suki');
  const b = el('button', { className: 'suki', title: label, ariaLabel: label }, AsukeySuki.face(now.mood, 26));
  b.onclick = () => { if (now === suki.message) { clearTimeout(suki.timer); suki.message = null; drawSuki(); } else now.buttons[0][1](); };
  return b;
}
/** Message court, puis retour au repos. */
function toast(title, mood = 'calm') {
  suki.message = { title, mood }; drawSuki();
  clearTimeout(suki.timer); suki.timer = setTimeout(() => { suki.message = null; drawSuki(); }, Math.max(2000, title.length * 50));
}
/** Conseil pour l'identifiant ouvert (popup/item : advice) ; une application plus ancienne n'en donne pas. */
function advise(it) {
  const a = it && it.advice;
  suki.advice = null; suki.open = false;
  if (a) {
    const [mood, title, detail, action] = {
      pending: ['focused', t('sukiPending', 'Changement commencé, à confirmer'), t('sukiPendingText', 'Ta fiche garde l\'ancien mot de passe en attendant.'), t('sukiResume', 'Reprendre')],
      breached: ['worried', t('sukiLeak', 'Ce mot de passe a fuité'), t('sukiLeakText', 'Change-le dès maintenant.'), t('sukiChange', 'Le changer')],
      reused: ['curious', a.count === 1 ? t('sukiReused', 'Même mot de passe que $1', a.with) : t('sukiReusedMany', 'Mot de passe utilisé sur plusieurs sites'), t('sukiReusedText', 'Si l\'un des sites fuit, les autres tombent avec.'), t('sukiChange', 'Le changer')],
      weak: ['curious', t('sukiWeak', 'Ce mot de passe est facile à deviner'), t('sukiWeakText', 'asukey peut t\'en proposer un solide.'), t('sukiChange', 'Le changer')],
    }[a.kind] || ['happy', t('sukiOk', 'Rien à signaler ici'), t('sukiOkText', 'Aucun problème repéré sur cet identifiant.')];
    const fold = async () => {
      suki.open = false; drawSuki(); $('#suki .coin')?.focus();
      if (a.kind === 'breached') { suki.later.push(it.id); await chrome.storage.session.set({ sukiLater: suki.later }); }
    };
    const act = action && a.canChange;
    suki.advice = { kind: a.kind, mood, title, detail, buttons: [[act ? t('defaultPmNo', 'Plus tard') : t('popupClose', 'Fermer'), fold]] };
    if (act) suki.advice.buttons.push([action, async () => { const r = await msg('popup/change', { id: it.id }); if (r.ok) window.close(); else toast(t('popupUnreachable'), 'worried'); }, true]);
    suki.open = a.kind === 'breached' && suki.mode === 'always' && !suki.later.includes(it.id);
    if (!AsukeySuki.shown) { alertCard(it, a, act); suki.advice = null; suki.open = false; }
  }
  drawSuki();
}
/** Bloc noir en tête de la fiche, comme dans l'application. « Plus tard » le retire jusqu'à la fermeture du navigateur. */
function alertCard(it, a, act) {
  if (a.kind === 'ok' || suki.later.includes(it.id)) return;
  const { title, detail, buttons } = suki.advice;
  const later = el('button', { textContent: t('defaultPmNo', 'Plus tard') });
  later.onclick = async () => { $('.alert')?.remove(); $('#detail .btn:not(:disabled), #detail button.f')?.focus(); suki.later.push(it.id); await chrome.storage.session.set({ sukiLater: suki.later }); };
  const go = act && el('button', { className: 'main', textContent: buttons[1][0] }); if (go) go.onclick = buttons[1][1];
  $('#detail .hero').after(el('section', { className: 'alert' }, el('b', { textContent: title }), el('p', { textContent: detail }), el('div', {}, go || null, later)));
}

/* ---------- Menus ---------- */
function openMenu(anchor, entries) {
  const m = $('#menu'), open = !m.classList.contains('hidden'); closeMenus();
  if (open) return; // un deuxième clic referme
  m.replaceChildren(); anchor.setAttribute('aria-expanded', 'true');
  for (const e of entries) {
    const b = el('button', { role: 'menuitem' }, icon(e.icon), e.label);
    b.onclick = () => { closeMenus(); e.run(); };
    m.append(b);
  }
  const r = anchor.getBoundingClientRect();
  m.classList.remove('hidden');
  const left = Math.min(r.left, document.body.clientWidth - m.offsetWidth - 8);
  Object.assign(m.style, { left: left + 'px', top: (r.bottom + 4) + 'px' });
  m.querySelector('button')?.focus();
}
function closeMenus() { for (const [box, by] of [['#menu', '#acct'], ['#gen', '#genBtn']]) { $(box).classList.add('hidden'); $(by).setAttribute('aria-expanded', 'false'); } }
document.addEventListener('click', e => { if (!e.target.closest('#menu, #gen, #acct, #genBtn')) closeMenus(); });
document.addEventListener('keydown', e => {
  if (e.key !== 'Escape') return;
  // Échap ferme d'abord ce qui est ouvert, puis la fenêtre (comportement du navigateur).
  const by = !$('#menu').classList.contains('hidden') ? $('#acct') : !$('#gen').classList.contains('hidden') ? $('#genBtn') : null;
  if (by) { e.preventDefault(); closeMenus(); by.focus(); }
  else if (suki.open && suki.advice) { e.preventDefault(); suki.advice.buttons[0][1](); }
});

/* ---------- État : association, verrouillé, hors ligne ---------- */
function gate(kind) {
  const g = $('#gate'); g.replaceChildren(); g.classList.remove('hidden'); $('#main').classList.add('hidden');
  document.body.classList.add('closed'); closeMenus();
  suki.notice = null; clearInterval(otpTimer); advise(null);
  g.append(withFace() ? el('div', { className: 'hello' }, AsukeySuki.face({ pair: 'curious', locked: 'asleep' }[kind] || 'calm', 62, true)) : el('img', { src: 'icon128.png', alt: '' }));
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
function showMode() {
  const searching = !!$('#q').value.trim(); // la recherche porte sur tout le coffre : aucune liste n'est choisie
  let on = null;
  for (const b of $('#modes').querySelectorAll('button')) { const is = !searching && b.dataset.mode === mode; b.setAttribute('aria-pressed', String(is)); if (is) on = b; }
  const capsule = $('#modes i'); capsule.style.width = (on ? on.offsetWidth : 0) + 'px'; if (on) capsule.style.transform = `translateX(${on.offsetLeft}px)`;
}
for (const b of $('#modes').querySelectorAll('button')) b.onclick = () => { mode = b.dataset.mode; localStorage.setItem('mode', mode); $('#q').value = ''; load(); };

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
  const words = { breached: t('issueBreached', 'Fuite'), reused: t('issueReused', 'Réutilisé'), weak: t('issueWeak', 'Faible') }; // comme dans la liste d'asukey
  for (const x of items) {
    const row = el('button', { className: 'row', role: 'option' }, tile(x.title), el('div', {}, el('b', { textContent: x.title }),
      el('div', { className: 's' }, el('small', { textContent: x.username || '—' }), words[x.issue] ? el('em', { textContent: words[x.issue] }) : null)));
    row.dataset.id = x.id;
    row.onclick = () => select(x.id);
    row.ondblclick = () => fill(x.id);
    list.append(row);
  }
  list.scrollTop = 0;
  select(items.some(x => x.id === selected) ? selected : items[0].id);
  $('#list .row.on')?.scrollIntoView({ block: 'nearest' });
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
  clearInterval(otpTimer);
  for (const r of document.querySelectorAll('.row')) { r.classList.toggle('on', r.dataset.id === id); r.ariaSelected = String(r.dataset.id === id); }
  const d = $('#detail');
  if (!id) { advise(null); d.replaceChildren(el('div', { className: 'none', textContent: t('popupPick', 'Sélectionne un identifiant') })); return; }
  const it = await msg('popup/item', { id });
  if (!it.ok || selected !== id) return;

  const fillBtn = el('button', { className: 'btn', textContent: t('popupFill', 'Remplir') });
  fillBtn.disabled = !it.match;
  fillBtn.title = it.match ? '' : t('popupOtherSite', 'Cet identifiant n\'est pas enregistré pour le site ouvert');
  fillBtn.onclick = () => fill(id);

  // Un clic sur un champ le copie ; « Copier » devient une coche, un message confirme.
  const fields = el('div', { className: 'fields' });
  const field = (label, value, f, extra) => {
    const b = el('button', { className: 'f', title: t('popupClickCopy', 'Cliquer pour copier') }, el('div', {}, el('small', { textContent: label }), value), extra, el('span', { className: 'cp' }, el('span', { textContent: t('popupCopy') }), icon('check')));
    b.onclick = async () => { if (await copy(id, f)) { b.classList.add('done'); setTimeout(() => b.classList.remove('done'), 1600); } };
    fields.append(b);
  };
  if (it.username) field(t('popupUsername', 'Nom d\'utilisateur'), el('span', { className: 'v', textContent: it.username }), 'username');
  if (it.hasPassword) {
    let str = null;
    if (it.strength) {
      const s = it.strength.score, bars = el('span', { ariaHidden: 'true' });
      for (let i = 1; i <= 4; i++) bars.append(el('i', { className: i <= Math.max(1, s) ? 'in' : '' }));
      str = el('div', { className: 'str' + (s <= 1 ? ' bad' : s === 2 ? ' warn' : ''), style: 'flex:none' }, it.strength.label, bars);
    }
    field(t('popupPassword', 'Mot de passe'), el('span', { className: 'v dots', textContent: '••••••••••' }), 'password', str);
  }
  if (it.totp) {
    const spaced = c => c.replace(/^(\d{3})(\d{3})$/, '$1 $2');
    const code = el('span', { className: 'v num', textContent: spaced(it.totp.code) }), left = el('span', { className: 'left', textContent: it.totp.left + ' s' });
    field(t('popupTotp', 'Code 2FA'), code, 'totp', left);
    // Le temps restant avance, et le code suivant arrive tout seul.
    let end = Date.now() + it.totp.left * 1000, asking = false;
    otpTimer = setInterval(async () => {
      const s = Math.ceil((end - Date.now()) / 1000);
      if (s > 0) { left.textContent = s + ' s'; return; }
      if (asking) return;
      asking = true; const next = await msg('popup/item', { id }); asking = false;
      if (selected !== id) return;
      if (!next.ok || !next.totp) { clearInterval(otpTimer); if (next.error === 'LOCKED') gate('locked'); return; }
      code.textContent = spaced(next.totp.code); left.textContent = next.totp.left + ' s'; end = Date.now() + next.totp.left * 1000;
    }, 500);
  }
  if (it.passkey) {
    const day = it.passkey.created > 0 ? new Date(it.passkey.created).toLocaleDateString(document.documentElement.lang, { day: 'numeric', month: 'short', year: 'numeric' }) : '';
    fields.append(el('div', { className: 'f key' }, el('div', {}, el('small', { textContent: t('popupPasskey', 'Clé d\'accès') }), el('span', { className: 'v', textContent: day ? t('popupCreated', 'créée le $1', day) : it.username || it.title })), icon('key')));
  }

  for (const u of it.urls || []) {
    let a;
    try {
      const url = new URL(/^[a-z]+:\/\//i.test(u) ? u : 'https://' + u);
      if (!/^https?:$/.test(url.protocol)) continue;
      const rest = url.pathname + url.search === '/' ? '' : url.pathname + url.search;
      a = el('a', { className: 'v', href: url.href, target: '_blank', rel: 'noopener noreferrer' }, url.protocol + '//', el('b', { textContent: url.host }), rest);
    } catch { continue; }
    fields.append(el('div', { className: 'f' }, el('div', {}, el('small', { textContent: t('popupWebsite', 'Site web') }), a)));
  }

  const vault = el('div', { className: 'vault' }, el('i', { style: `background:${/^#[0-9a-f]{6}$/i.test(it.vaultColor) ? it.vaultColor : '#0570eb'}` }), el('span', { textContent: it.vault }));
  d.replaceChildren(el('div', { className: 'scroll' },
    el('div', { className: 'hero' }, tile(it.title), el('div', {}, el('h1', { textContent: it.title, title: it.title }), vault), fillBtn),
    fields.childElementCount ? fields : null));
  advise(it);
}

async function copy(id, field) {
  const r = await msg('popup/copy', { id, field });
  if (!r.ok) { toast(t('popupCopyFailed', 'Copie impossible'), 'worried'); return false; }
  await navigator.clipboard.writeText(r.value).catch(() => {});
  if (field === 'password') toast(t('popupCopiedPassword', 'Mot de passe copié'), 'away');
  else toast(field === 'totp' ? t('popupCopiedTotp', 'Code 2FA copié') : t('popupCopiedUser', 'Identifiant copié'));
  return true;
}

async function fill(id) {
  const r = await msg('tab/fill', { id });
  if (r.ok) window.close(); else toast(r.error === 'NO_FIELD' ? t('popupNoField', 'Aucun champ de connexion sur cette page') : t('popupFillFailed', 'Remplissage impossible'), r.error === 'NO_FIELD' ? 'curious' : 'worried');
}

/* ---------- Barre du haut ---------- */
$('#acct').onclick = e => {
  e.stopPropagation();
  openMenu($('#acct'), [
    { icon: 'open', label: t('popupOpen'), run: () => msg('show', {}) },
    { icon: 'unlink', label: t('popupUnpair'), run: async () => { await msg('unpair', {}); start(); } },
  ]);
};
$('#add').onclick = async () => { await msg('show', {}); window.close(); };

function colorPw(s) {
  const c = $('#pw'); c.replaceChildren();
  for (const ch of s) c.append(/\d/.test(ch) ? el('i', { textContent: ch }) : /[^\p{L}\p{N}]/u.test(ch) ? el('u', { textContent: ch }) : document.createTextNode(ch));
}
let generated = '';
async function regen() { const r = await msg('generate', {}); if (r.ok) { generated = r.password; colorPw(generated); } }
$('#genBtn').onclick = async e => { e.stopPropagation(); const g = $('#gen'), open = g.classList.contains('hidden'); closeMenus(); if (open) { await regen(); g.classList.remove('hidden'); $('#genBtn').setAttribute('aria-expanded', 'true'); } };
$('#regen').onclick = regen;
$('#copyPw').onclick = async () => { await navigator.clipboard.writeText(generated).catch(() => {}); closeMenus(); toast(t('popupCopiedPassword', 'Mot de passe copié'), 'away'); };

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
function showNotice(title, yes, onYes, dismissKey) {
  const done = () => { suki.notice = null; drawSuki(); };
  suki.notice = { title, mood: 'curious', buttons: [
    [t('defaultPmNo', 'Plus tard'), async () => { done(); await chrome.storage.local.set({ [dismissKey]: true }); }],
    [yes, async () => { if (await onYes()) done(); }, true]] };
  drawSuki();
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
      if (await makeDefault()) { toast(t('defaultPmDone', 'asukey est maintenant le seul gestionnaire de mots de passe de ce navigateur.'), 'happy'); return true; }
      toast(t('defaultPmFailed', 'Changement refusé par le navigateur. Ce réglage est peut-être imposé.'), 'worried'); return false;
    }, 'defaultPmDismissed');
}

async function start() {
  suki.mode = (await chrome.storage.local.get('suki')).suki || 'always'; // dernier réglage connu, si asukey ne répond pas
  suki.later = (await chrome.storage.session.get('sukiLater')).sukiLater || [];
  status = await msg('status', {});
  if (status.suki) suki.mode = status.suki;
  document.body.classList.remove('closed');
  $('#gate').classList.add('hidden'); $('#main').classList.remove('hidden');
  if (!status.ok && status.error === 'UNPAIRED') {
    // Autorisé dans asukey pendant que cette fenêtre était fermée (0.4.0) : on récupère l'association.
    const c = await msg('pair/claim', {});
    if (c.ok) status = await msg('status', {});
  }
  if (!status.ok) { gate(status.error === 'UNPAIRED' ? 'pair' : 'offline'); return; }
  $('#acctName').textContent = status.user || 'asukey';
  if (!status.unlocked) { gate('locked'); return; }
  checkDefault();
  await load();
  $('#q').focus();
}
start();
