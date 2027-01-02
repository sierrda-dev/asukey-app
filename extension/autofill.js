// asukey — remplissage automatique : icône dans les champs de connexion, remplissage sur choix explicite,
// proposition d'enregistrement après l'envoi d'un formulaire. Rien n'est rempli sans un clic de l'utilisateur.
(() => {
  'use strict';
  if (!globalThis.__coffreUI) return;
  const { panel, close, toast, call, markup, sukiOn } = globalThis.__coffreUI;
  const { face, vars, tile } = globalThis.AsukeySuki;
  const t = (k, fr, ...subs) => { try { return chrome.i18n.getMessage(k, subs) || fr.replace(/\$(\d)/g, (_, n) => subs[n - 1] ?? ''); } catch { return fr.replace(/\$(\d)/g, (_, n) => subs[n - 1] ?? ''); } };
  const HOST = location.hostname;
  // Formulaires intégrés (iframes, 0.1.8) : connexion ou paiement dans un cadre. Les cadres minuscules sont ignorés.
  const TOP = window.top === window;
  const tooSmall = () => !TOP && (innerWidth < 150 || innerHeight < 60);
  let status = null, logins = null, lastFilled = null, enabled = true, frameNote = null, lookalike = null, lookWarned = false;
  /** Cadre d'un autre site que la page : on l'indique dans chaque fenêtre d'asukey. */
  async function frameText() {
    if (TOP) return '';
    if (frameNote === null) {
      const f = await call('frame/info', {});
      frameNote = f && f.ok && !f.sameSite ? t('frameNote', 'Formulaire intégré de $1 dans la page $2.', f.host, f.top || '?') : '';
    }
    return frameNote;
  }
  const withNote = (note, text) => [note, text].filter(Boolean).join(' ');

  /* ---------- Détection des champs ---------- */
  const visible = el => { const r = el.getBoundingClientRect(); return r.width > 30 && r.height > 12 && getComputedStyle(el).visibility !== 'hidden'; };
  const isPassword = el => el instanceof HTMLInputElement && el.type === 'password' && !otpGroup(el);
  const OTP_WORDS = /(^|[^a-z])(otp|totp|2fa|mfa|one.?time|verification.?code|auth.?code|security.?code|code.?de.?v|code.?d.?authentification|code.?de.?s[ée]curit|token)/i;
  const otpAttrs = el => el.name + ' ' + el.id + ' ' + (el.getAttribute('aria-label') || '') + ' ' + (el.placeholder || '');
  /** Code découpé en cases d'un chiffre (4 à 8 cases voisines) : la liste des cases, sinon null (0.1.8). */
  function otpGroup(el) {
    if (!(el instanceof HTMLInputElement) || el.maxLength !== 1 || !['text', 'tel', 'number', 'password', ''].includes(el.type)) return null;
    let box = el.parentElement;
    for (let i = 0; i < 3 && box; i++, box = box.parentElement) {
      const cells = [...box.querySelectorAll('input')].filter(x => x.maxLength === 1 && !x.disabled && x.type !== 'hidden' && x.type !== 'checkbox' && x.type !== 'radio');
      if (cells.length >= 4 && cells.length <= 8 && cells.includes(el)) return cells;
      if (cells.length > 8) return null;
    }
    return null;
  }
  const isOtp = el => el instanceof HTMLInputElement && (el.autocomplete === 'one-time-code' || OTP_WORDS.test(otpAttrs(el)) || !!otpGroup(el)
    || (el.inputMode === 'numeric' && el.maxLength >= 6 && el.maxLength <= 8 && /code|pin/i.test(otpAttrs(el)) && !/cvc|cvv|card|carte|postal|zip/i.test(otpAttrs(el))));
  const isUser = el => el instanceof HTMLInputElement && ['text', 'email', 'tel', ''].includes(el.type) && !isOtp(el)
    && (/username|email/.test(el.autocomplete) || /user|login|mail|identifiant|account|compte|e-?mail/i.test(el.name + ' ' + el.id + ' ' + (el.placeholder || '')));
  const isNewPassword = el => el.autocomplete === 'new-password' || /new|nouveau|confirm|register|signup|inscription/i.test(el.name + ' ' + el.id)
    || (el.form && el.form.querySelectorAll('input[type=password]').length >= 2);
  const scope = el => el.form || el.closest('form, [role=form], main, body') || document.body;
  const fieldsIn = root => {
    const inputs = [...root.querySelectorAll('input')].filter(i => !i.disabled && !i.readOnly && visible(i));
    const pw = inputs.filter(isPassword);
    let user = inputs.find(i => /username|email/.test(i.autocomplete)) || null;
    if (!user && pw.length) { const before = inputs.slice(0, inputs.indexOf(pw[0])).filter(i => ['text', 'email', 'tel'].includes(i.type)); user = before[before.length - 1] || null; }
    if (!user) user = inputs.find(isUser) || null;
    return { user, pw, otp: inputs.find(isOtp) || null };
  };

  let muteUntil = 0; // focus donné par asukey en remplissant : pas de liste automatique
  function setValue(el, v) {
    muteUntil = Date.now() + 800; dismissed.add(el);
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
    el.focus(); setter.call(el, v);
    el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true }));
  }
  /** Code 2FA : un champ, ou un chiffre par case (0.1.8). */
  function setOtp(el, code) {
    const cells = otpGroup(el);
    if (!cells) return setValue(el, code);
    [...String(code)].slice(0, cells.length).forEach((c, i) => {
      setValue(cells[i], c);
      cells[i].dispatchEvent(new KeyboardEvent('keyup', { key: c, bubbles: true }));
    });
  }

  /* ---------- Icônes dans les champs et liste sous le champ (0.4.0) ----------
   * Chaque champ de connexion visible porte l'icône d'asukey (6 champs au plus par page). La liste s'ouvre sous le
   * champ : toute seule quand il prend le focus (identifiants du site, mot de passe à créer, asukey verrouillé), ou
   * d'un clic sur l'icône. Flèches et Entrée la parcourent, Échap la ferme. Rien n'est rempli sans un choix réel. */
  const LOGO = '<svg viewBox="16 8 32 48" width="100%" height="100%" aria-hidden="true"><defs><linearGradient id="v" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8A6BFF"/><stop offset="1" stop-color="#5B3BEF"/></linearGradient><linearGradient id="bv" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#2A8BFF"/><stop offset="1" stop-color="#6A45F5"/></linearGradient></defs><path fill="url(#v)" d="M25 33h14l4.6 19.6a2.4 2.4 0 0 1 -2.4 2.9H22.8a2.4 2.4 0 0 1 -2.4 -2.9z"/><circle cx="32" cy="24" r="15" fill="url(#bv)"/></svg>';
  const GLYPH = {
    key: '<path d="m15.5 7.5 2.3 2.3a1 1 0 0 0 1.4 0l2.1-2.1a1 1 0 0 0 0-1.4L19 4"/><path d="m21 2-9.6 9.6"/><circle cx="7.5" cy="15.5" r="5.5"/>',
    user: '<circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0 1 16 0"/>',
    lock: '<rect x="4.5" y="10.5" width="15" height="10" rx="2.5"/><path d="M8 10.5V7.5a4 4 0 0 1 8 0v3"/>',
    open: '<path d="M15 3h6v6"/><path d="M10 14 21 3"/><path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"/>',
    x: '<path d="M18 6 6 18"/><path d="m6 6 12 12"/>',
    mail: '<rect x="2" y="4" width="20" height="16" rx="2"/><path d="m22 7-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7"/>',
  };
  const E = (tag, cls, text) => { const n = document.createElement(tag); if (cls) n.className = cls; if (text != null) n.textContent = text; return n; };
  /** La page peut cacher l'interface d'asukey (opacité, visibilité) pour faire cliquer à l'aveugle : refusé. */
  const shown = host => { try { const s = getComputedStyle(host); return s.opacity === '1' && s.visibility !== 'hidden' && s.display !== 'none'; } catch { return false; } };
  const icons = new Map(); // champ → { host, b }
  let iconsOn = false, statusAt = 0;
  function wantsIcon(el) {
    if (!(el instanceof HTMLInputElement) || el.disabled || el.readOnly || !['text', 'email', 'tel', 'password', 'number', ''].includes(el.type)) return false;
    if (!visible(el) || el.getBoundingClientRect().width < 80) return false;
    if (isPassword(el) || isOtp(el)) return true;
    if (formKind(el)) return el === document.activeElement; // carte, identité : seulement le champ en cours
    if (!isUser(el)) return false;
    return fieldsIn(scope(el)).pw.length > 0 || !!(logins && logins.length);
  }
  function makeIcon(el) {
    const host = document.createElement('coffre-badge'); // nom gardé : les tests de bout en bout le cherchent
    const root = host.attachShadow({ mode: 'closed' });
    markup(root, `<style>:host{all:initial}button{position:fixed;z-index:2147483646;width:22px;height:22px;border:0;border-radius:8px;padding:2px 4px;margin:0;cursor:pointer;background:transparent;display:block;box-sizing:border-box;line-height:0}
      button:hover{background:rgba(5,112,235,.12)}button:focus-visible{outline:2px solid #0570EB;outline-offset:1px}button.locked{filter:grayscale(1);opacity:.6}button[hidden]{display:none}</style>
      <button type="button" tabindex="-1" aria-label="asukey">${LOGO}</button>`);
    const b = root.querySelector('button');
    b.addEventListener('mousedown', e => e.preventDefault()); // garde le focus dans le champ
    b.addEventListener('click', e => {
      if (!e.isTrusted || !shown(host)) return;
      dismissed.delete(el); el.focus(); openMenu(el, false);
    });
    (document.body || document.documentElement).appendChild(host);
    return { host, b };
  }
  function placeIcons() {
    const unlocked = !!(status && status.unlocked);
    for (const [el, ic] of icons) {
      const r = el.isConnected ? el.getBoundingClientRect() : null;
      const off = !r || !r.width || r.bottom < 0 || r.top > innerHeight || r.right < 0 || r.left > innerWidth;
      ic.b.hidden = off;
      if (off) continue;
      const size = Math.round(Math.min(22, Math.max(16, r.height - 8)));
      Object.assign(ic.b.style, { width: size + 'px', height: size + 'px', left: (r.right - size - 6) + 'px', top: (r.top + (r.height - size) / 2) + 'px' });
      ic.b.classList.toggle('locked', !unlocked);
      ic.b.title = unlocked ? t('badgeTitle', 'Remplir avec asukey') : t('badgeLocked', 'asukey est verrouillé : clique pour déverrouiller');
    }
    if (menuFor) placeMenu();
  }
  function scanIcons() {
    const keep = new Set();
    if (iconsOn && !tooSmall()) for (const el of document.querySelectorAll('input')) {
      if (keep.size >= 6) break;
      if (wantsIcon(el)) keep.add(el);
    }
    for (const [el, ic] of icons) if (!keep.has(el)) { ic.host.remove(); icons.delete(el); }
    for (const el of keep) if (!icons.has(el)) icons.set(el, makeIcon(el));
    placeIcons();
  }
  let scanTimer = 0, placeFrame = 0;
  /** Champs ajoutés ou retirés : on revoit les icônes (au plus deux fois par seconde). */
  function scheduleScan() {
    if (scanTimer || tooSmall()) return;
    scanTimer = setTimeout(async () => {
      scanTimer = 0;
      if (status === null) {
        const f = fieldsIn(document.body);
        if (!f.pw.length && !f.user && !f.otp) return; // pas de formulaire de connexion : asukey n'est pas interrogé
        await refresh();
      }
      scanIcons();
    }, 500);
  }
  const replace = () => { if (!placeFrame) placeFrame = requestAnimationFrame(() => { placeFrame = 0; placeIcons(); }); };
  addEventListener('scroll', replace, true); addEventListener('resize', replace);

  /* Liste sous le champ */
  let menu = null, menuFor = null, menuView = null, menuSel = -1, unlockToken = null, autoLocked = false;
  const dismissed = new WeakSet(); // Échap : plus d'ouverture automatique sur ce champ pendant cette visite
  function closeMenu() { if (menu) menu.host.remove(); menu = null; menuFor = null; menuView = null; menuSel = -1; unlockToken = null; }
  function showMenu(el, view) {
    if (!menu || menuFor !== el) {
      closeMenu();
      const host = document.createElement('asukey-menu');
      const root = host.attachShadow({ mode: 'closed' });
      // 1.0.1 : menu en liste de l'application (Views/ActionList.cs), plaque claire ou grise, tuiles et icônes de couleur.
      markup(root, `<style>:host{all:initial}${vars('.m')}
        .m{position:fixed;z-index:2147483647;box-sizing:border-box;max-height:340px;overflow:auto;padding:6px;border-radius:12px;border:1px solid var(--plateLine);font:14px/1.4 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;
          background:var(--plate);color:var(--plateInk);box-shadow:var(--plateShadow);animation:in .2s cubic-bezier(.1,.9,.2,1);text-align:left;scrollbar-width:thin;scrollbar-color:var(--plateLine) transparent}
        @keyframes in{from{opacity:0;transform:translateY(-6px)}}
        .h{display:flex;align-items:center;gap:9px;padding:6px 14px 7px 13px;font-size:13px;color:var(--plateInk2)}
        .h .lg{width:12px;height:18px;flex:none;line-height:0}.h .tt{flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
        .h.say .tt{font-size:15px;font-weight:600;color:var(--plateInk);white-space:normal}
        .h.say.worried{background:var(--badBg);border:1px solid var(--badLine);border-radius:8px;padding:8px 10px;margin:2px 2px 8px}
        .h.say.worried .tt{color:var(--bad)}
        .tag2fa{display:inline-flex;align-items:center;justify-content:center;height:20px;font-size:10px;font-weight:700;padding:0 6px;border-radius:6px;line-height:1;background:var(--accentSoft);color:var(--hue0);flex:none;margin-left:auto}
        .h.talk{gap:12px;padding:4px 12px 8px 12px;color:inherit;--pillInk:var(--plateInk);--pill:var(--plate)}.h.talk .lg{width:26px;height:36px;cursor:pointer}.h.talk .tt{white-space:normal;font-weight:600;font-size:15px}
        .h .tx{flex:1;white-space:normal}.d{margin:1px 0 0;font-size:13px;overflow-wrap:anywhere}.m>.d{margin:0 14px 10px;color:var(--plateInk2)}
        .o{display:flex;gap:12px;align-items:center;width:100%;min-height:48px;text-align:left;border:0;border-radius:8px;padding:6px 12px 6px 8px;margin:0;background:transparent;color:inherit;font:inherit;cursor:pointer;box-sizing:border-box}
        .o:hover,.o.sel{background:var(--plateHover)}
        .o.primary{background:var(--accent);color:#fff;border-radius:8px}.o.primary:hover,.o.primary.sel{background:var(--accentHover)}
        .av{width:36px;height:36px;border-radius:8px;display:grid;place-items:center;font-size:14px;font-weight:600;flex:none}
        .ic{width:36px;height:36px;display:grid;place-items:center;flex:none;color:var(--plateInk2)}
        .o[data-v=cancel] .ic{color:var(--plateInk2)}.o.primary .ic{color:inherit}
        .tx{min-width:0;flex:1}.tx b{display:block;font-weight:600;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
        .tx small{display:block;color:var(--plateInk2);font-size:13px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.o.primary small{color:inherit;opacity:.76}.o[data-v=gen] small,.o.primary small{white-space:normal}
        .sep{height:1px;background:var(--plateRule);margin:6px 13px}
        .spin{width:12px;height:12px;border:2px solid currentColor;border-right-color:transparent;border-radius:50%;animation:r .8s linear infinite;flex:none}
        @keyframes r{to{transform:rotate(360deg)}}
        @media (prefers-reduced-motion:reduce){.m{animation:none}.spin{animation-duration:3s}}
        @media (forced-colors:active){.m,.o.sel{border:1px solid ButtonText}}</style><div class="m" role="listbox" aria-label="asukey"></div>`);
      const box = root.querySelector('.m');
      box.addEventListener('mousedown', e => e.preventDefault()); // le focus reste dans le champ
      box.addEventListener('click', e => {
        const o = e.target instanceof Element && e.target.closest('[data-v]');
        if (!o || !e.isTrusted || !shown(host)) return; // clics simulés par la page ignorés
        pick(o.dataset.v);
      });
      (document.body || document.documentElement).appendChild(host);
      menu = { host, box }; menuFor = el;
    }
    menuView = view; menuSel = -1;
    draw(view);
    placeMenu();
  }
  function row(value, label, sub, { name, glyph, primary, badge } = {}) {
    const o = E('button', 'o' + (primary ? ' primary' : '')); o.type = 'button'; o.dataset.v = value; o.setAttribute('role', 'option'); o.tabIndex = -1;
    if (glyph) { const ic = E('span', 'ic'); markup(ic, `<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${GLYPH[glyph]}</svg>`); o.appendChild(ic); }
    else { const { text, ...colors } = tile(name || label), av = E('span', 'av', text); Object.assign(av.style, colors); o.appendChild(av); }
    const tx = E('span', 'tx'); tx.appendChild(E('b', '', label)); if (sub) tx.appendChild(E('small', '', sub));
    o.appendChild(tx);
    if (badge) o.appendChild(E('span', 'tag2fa', badge));
    return o;
  }
  function draw(v) {
    const box = menu.box;
    box.replaceChildren();
    // Suki ne se montre que lorsqu'elle a quelque chose à dire (verrouillé, site inconnu) ; sinon, l'en-tête reste discret.
    const talk = !!v.mood && sukiOn();
    const h = E('div', talk ? 'h talk' : v.mood ? ('h say' + (v.mood === 'worried' ? ' worried' : '')) : 'h'), lg = E('span', 'lg');
    if (talk) { lg.appendChild(face(v.mood, 26)); lg.addEventListener('click', e => { if (e.isTrusted) { dismissed.add(menuFor); closeMenu(); } }); } else markup(lg, LOGO);
    const tx = E('span', 'tx'); tx.appendChild(E('span', 'tt', v.title));
    const text = withNote(v.note, v.text);
    if (text && talk) tx.appendChild(E('p', 'd', text));
    h.append(lg, talk ? tx : tx.firstChild);
    if (v.busy) h.appendChild(E('span', 'spin'));
    box.appendChild(h);
    if (text && !talk) box.appendChild(E('p', 'd', text));
    for (const it of v.items || []) box.appendChild(row(it.value, it.label, it.sub, { name: it.name, badge: it.totp ? t('autofillBadge2fa', '2FA') : '' }));
    if ((v.items || []).length && (v.actions || []).length) box.appendChild(E('div', 'sep'));
    for (const a of v.actions || []) box.appendChild(row(a.value, a.label, a.sub, { glyph: a.glyph, primary: a.primary }));
  }
  function placeMenu() {
    if (!menu || !menuFor) return;
    const r = menuFor.isConnected ? menuFor.getBoundingClientRect() : null;
    if (!r || !r.width) { closeMenu(); return; }
    const box = menu.box;
    const w = Math.min(Math.max(r.width, 320), 400, innerWidth - 16);
    const left = Math.max(8, Math.min(r.left, innerWidth - w - 8));
    box.style.width = w + 'px';
    const h = box.offsetHeight || 200;
    const below = r.bottom + 6 + h <= innerHeight || r.top - 6 - h < 0;
    Object.assign(box.style, { left: left + 'px', top: (below ? r.bottom + 6 : r.top - 6 - h) + 'px' });
  }
  function select(i) {
    const opts = menu ? [...menu.box.querySelectorAll('[data-v]')] : [];
    if (!opts.length) return;
    menuSel = (i + opts.length) % opts.length;
    opts.forEach((o, k) => { o.classList.toggle('sel', k === menuSel); o.setAttribute('aria-selected', String(k === menuSel)); });
    opts[menuSel].scrollIntoView({ block: 'nearest' });
  }
  // Clavier dans le champ : ↓ ↑ pour choisir, Entrée pour valider (sans envoyer le formulaire), Échap pour fermer.
  document.addEventListener('keydown', e => {
    if (!e.isTrusted || !menu || e.target !== menuFor) return;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); select(menuSel + (e.key === 'ArrowDown' ? 1 : -1) + (menuSel < 0 && e.key === 'ArrowUp' ? 1 : 0)); }
    else if (e.key === 'Escape') { e.preventDefault(); dismissed.add(menuFor); closeMenu(); }
    else if (e.key === 'Enter' && menuSel >= 0) {
      const o = menu.box.querySelectorAll('[data-v]')[menuSel];
      e.preventDefault(); e.stopImmediatePropagation();
      if (o) pick(o.dataset.v);
    } else if (e.key === 'Tab') closeMenu();
  }, true);
  // Saisie dans le champ : la liste se resserre sur ce qui est tapé (nom d'utilisateur ou titre).
  document.addEventListener('input', e => {
    if (!e.isTrusted || !menu || e.target !== menuFor || !menuView || menuView.kind !== 'list') return;
    if (isPassword(menuFor)) { if (!isNewPassword(menuFor)) closeMenu(); return; }
    const v = listView(menuFor, true);
    if (!v.items.length && !v.actions.length) { closeMenu(); return; }
    v.note = menuView.note; showMenu(menuFor, v);
  }, true);

  function listView(el, filtered = false) {
    const creating = isPassword(el) && isNewPassword(el);
    const signup = isUser(el) && fieldsIn(scope(el)).pw.some(isNewPassword);
    const q = filtered && isUser(el) ? el.value.trim().toLowerCase() : '';
    const items = (logins || []).filter(l => !q || (l.username || '').toLowerCase().includes(q) || (l.title || '').toLowerCase().includes(q))
      .map(l => ({ label: l.username || l.title, sub: l.title + (l.vault ? ' · ' + l.vault : ''), name: l.title, value: 'fill:' + l.id, totp: !!l.totp }));
    const actions = [];
    if (creating) actions.push({ label: t('generate', 'Générer un mot de passe'), sub: t('generateSub', 'Selon les règles du site, enregistré après l\'inscription'), value: 'gen', glyph: 'key', primary: !items.length });
    if (signup) actions.push({ label: t('genUser', 'Générer un nom d\'utilisateur'), value: 'user', glyph: 'user' });
    // Alias e-mail (0.4.1) : nouvelle adresse chez le service réglé dans asukey (SimpleLogin, addy.io, Fastmail).
    if (signup && status && status.alias) actions.push({ label: t('genAlias', 'Créer un alias e-mail'), sub: status.aliasService || '', value: 'alias', glyph: 'mail' });
    if (!creating && !items.length && isPassword(el)) actions.push({ label: t('generate', 'Générer un mot de passe'), value: 'gen', glyph: 'key' });
    return {
      kind: 'list', items, actions, auto: !!items.length || creating || signup,
      title: items.length ? t('menuFor', 'asukey · $1', HOST) : t('noLogin', 'Aucun identifiant pour $1', HOST).replace('$1', HOST),
      text: items.length || creating || signup ? '' : t('noLoginText', 'asukey proposera d\'enregistrer l\'identifiant après ta connexion.'),
    };
  }

  async function openMenu(el, auto) {
    if (!auto || status === null || Date.now() - statusAt > 3000) await refresh();
    if (!status.ok) {
      if (!auto) toast(status.error === 'UNPAIRED' ? t('notPaired', 'Associe ce navigateur dans asukey') : t('notRunning', 'asukey n\'est pas lancé'));
      return;
    }
    const note = await frameText();
    if (!status.unlocked) {
      if (auto && autoLocked) return; // une seule proposition automatique par page
      autoLocked = true;
      showMenu(el, { kind: 'locked', mood: 'asleep', note, title: t('locked', 'asukey est verrouillé'), text: t('unlockToFill', 'Déverrouille asukey pour remplir ce formulaire.'),
        actions: [{ label: t('unlock', 'Déverrouiller'), sub: t('unlockSub', 'Windows Hello ou mot de passe maître'), value: 'unlock', glyph: 'lock', primary: true }] });
      return;
    }
    if (isOtp(el)) { if (!auto) { closeMenu(); fillOtp(el); } return; }
    const kind = formKind(el);
    if (kind) { if (!auto) { closeMenu(); fillForm(el, kind); } return; }
    const v = listView(el, auto);
    if (auto && !v.auto) return;
    if (!v.items.length) { const look = await lookalikeText(); if (look) { v.title = t('lookTitle', 'Attention : site inconnu'); v.text = look; v.mood = 'worried'; } }
    v.note = note;
    if (document.activeElement !== el && auto) return; // le champ a perdu le focus pendant la requête
    showMenu(el, v);
  }

  /** Déverrouillage depuis le champ : asukey lance Windows Hello (ou attend le mot de passe maître), puis rend la main au navigateur. */
  async function unlockFrom(el) {
    const token = {};
    showMenu(el, { kind: 'wait', mood: 'focused', busy: true, note: menuView && menuView.note, title: t('unlocking', 'Déverrouillage dans asukey…'),
      text: t('unlockingText', 'Valide Windows Hello ou saisis ton mot de passe maître dans asukey. Tes identifiants s\'afficheront ici.'),
      actions: [{ label: t('cancel', 'Annuler'), value: 'cancel', glyph: 'x' }] });
    unlockToken = token;
    const r = await call('unlock', {});
    if (!r.ok && r.error !== 'LOCKED') { closeMenu(); toast(t('notRunning', 'asukey n\'est pas lancé'), 'asleep'); return; }
    for (const end = Date.now() + 120000; Date.now() < end;) {
      await new Promise(res => setTimeout(res, 700));
      if (unlockToken !== token) return; // liste fermée ou annulée
      const s = await call('status', {});
      if (s.ok && s.unlocked) {
        await refresh(); placeIcons();
        if (unlockToken !== token || !el.isConnected) return;
        unlockToken = null;
        el.focus();
        const v = listView(el);
        v.note = await frameText();
        showMenu(el, v);
        return;
      }
    }
    if (unlockToken === token) closeMenu();
  }

  function pick(value) {
    const el = menuFor;
    if (!el) return;
    if (value === 'unlock') { unlockFrom(el); return; }
    closeMenu();
    if (value.startsWith('fill:')) fill(el, value.slice(5));
    else if (value === 'gen') generate(el);
    else if (value === 'user') call('username', {}).then(r => { if (r.ok) setValue(el, r.username); });
    else if (value === 'alias') newAlias(el);
  }

  /** Alias e-mail (0.4.1) : créé par asukey chez le service, puis écrit dans le champ. L'erreur est affichée par asukey. */
  function newAlias(el) {
    toast(t('aliasCreating', 'Création de l\'alias…'));
    call('alias/new', {}).then(r => {
      if (r.ok && r.email) { setValue(el, r.email); toast(t('aliasCreated', 'Alias créé : $1', r.email)); }
      else toast(r.error === 'LOCKED' ? t('locked', 'asukey est verrouillé') : t('aliasFailed', 'Alias non créé : voir asukey'));
    });
  }

  /* ---------- Menu et remplissage ---------- */
  async function refresh() {
    status = await call('status', {}); statusAt = Date.now();
    enabled = !!(status.ok && status.autofill !== false);
    iconsOn = enabled;
    const list = status.ok && status.unlocked ? await call('login/list', {}) : null;
    logins = list ? (list.logins || []) : null;
    lookalike = list && list.lookalike && list.lookalike.site ? list.lookalike : null;
    scanIcons();
  }

  /* ---------- Site trompeur (0.4.0) ----------
   * Aucun identifiant du coffre pour cette page, mais son adresse imite celle d'un site enregistré (lettres
   * trompeuses, faute de frappe, nom repris dans une autre adresse) : on le dit avant toute saisie, une fois par page.
   * « C'est le bon site » est retenu pour ce nom de domaine sur ce navigateur. */
  const TRUST_KEY = 'trustedLookalikes';
  async function trusted() {
    try { const v = (await chrome.storage.local.get(TRUST_KEY))[TRUST_KEY]; return Array.isArray(v) && v.includes(HOST); } catch { return false; }
  }
  async function trust() {
    try {
      const v = (await chrome.storage.local.get(TRUST_KEY))[TRUST_KEY];
      const list = (Array.isArray(v) ? v : []).filter(h => h !== HOST).slice(-199);
      await chrome.storage.local.set({ [TRUST_KEY]: [...list, HOST] });
    } catch { /* stockage indisponible : l'alerte reviendra */ }
  }
  /** Texte de l'alerte, ou '' si la page n'imite rien (ou a été déclarée sûre). */
  async function lookalikeText() {
    if (!lookalike || await trusted()) return '';
    return t('lookText', 'Cette page ($1) n\'est pas $2, mais son adresse lui ressemble. Si tu pensais être sur $3, ne saisis pas ton mot de passe ici.', HOST, lookalike.site, lookalike.title || lookalike.site);
  }
  async function warnLookalike() {
    if (lookWarned || !lookalike) return;
    const text = await lookalikeText();
    if (!text) return;
    lookWarned = true;
    const site = lookalike.site;
    const v = await panel({ mood: 'worried', title: t('lookTitle', 'Attention : site inconnu'), text,
      actions: [{ label: t('lookTrust', 'C\'est le bon site'), value: 'trust' }, { label: t('lookGo', 'Aller sur $1', site), kind: 'primary', value: 'go' }] });
    if (v === 'trust') { await trust(); lookalike = null; }
    else if (v === 'go' && /^[a-z0-9.-]+$/i.test(site)) location.assign('https://' + site + '/');
  }

  async function fill(el, id) {
    const r = await call('login/fill', { id });
    if (!r.ok) { toast(t('fillFailed', 'Remplissage impossible'), 'worried'); return; }
    const f = fieldsIn(scope(el));
    if (f.user && r.username) setValue(f.user, r.username);
    const pw = isPassword(el) ? el : f.pw[0];
    if (pw && r.password) setValue(pw, r.password);
    lastFilled = id;
    if (f.otp && r.totp) setOtp(f.otp, r.totp);
    else if (!pw && f.user) f.user.focus();
    // Connexion en plusieurs étapes (0.1.8) : l'élément choisi sert à l'étape suivante, sur la même page (application
    // monopage : le champ apparaît, il est rempli) ou sur la page suivante (proposition à confirmer).
    const need = !pw ? 'password' : r.totp && !f.otp ? 'otp' : null;
    step = need ? { id, need, until: Date.now() + 120000 } : null;
    if (need) chrome.runtime.sendMessage({ path: 'continue/put', body: { id, kind: need } }, () => void chrome.runtime.lastError);
  }

  /* ---------- Étape suivante sur la même page (0.1.8) ---------- */
  let step = null, stepTimer = 0;
  function watchStep() {
    if (!step || stepTimer) return;
    stepTimer = setTimeout(async () => {
      stepTimer = 0;
      if (!step) return;
      if (Date.now() > step.until) { step = null; return; }
      const f = fieldsIn(document.body);
      const s = step;
      if (s.need === 'password' && f.pw.length && !f.pw.some(isNewPassword)) {
        step = null; chrome.runtime.sendMessage({ path: 'continue/take', body: { kind: 'password' } }, () => void chrome.runtime.lastError);
        await fill(f.pw[0], s.id);
      } else if (s.need === 'otp' && f.otp) {
        step = null; chrome.runtime.sendMessage({ path: 'continue/take', body: { kind: 'otp' } }, () => void chrome.runtime.lastError);
        const r = await call('login/fill', { id: s.id });
        if (r.ok && r.totp) setOtp(f.otp, r.totp);
      }
    }, 400);
  }

  async function fillOtp(el) {
    const id = lastFilled || (logins && logins.length === 1 ? logins[0].id : null);
    const withOtp = (logins || []).filter(l => l.totp);
    const pick = id && withOtp.some(l => l.id === id) ? id : withOtp.length === 1 ? withOtp[0].id : null;
    if (!pick && withOtp.length > 1) {
      const v = await panel({ title: t('otpTitle', 'Code de vérification'), list: withOtp.map(l => ({ label: l.username || l.title, sub: l.title, name: l.title, value: l.id })), actions: [{ label: t('cancel', 'Annuler'), value: 'cancel' }] });
      if (!withOtp.some(l => l.id === v)) return;
      return fillOtp.call(null, el, lastFilled = v);
    }
    if (!pick) { toast(t('noOtp', 'Aucun code 2FA pour ce site'), 'curious'); return; }
    const r = await call('login/fill', { id: pick });
    if (r.ok && r.totp) setOtp(el, r.totp); else toast(t('noOtp', 'Aucun code 2FA pour ce site'), 'curious');
  }

  async function generate(el) {
    const f = fieldsIn(scope(el));
    const targets = (f.pw.length ? f.pw : [el]).filter(isPassword);
    // Exigences du champ (0.4.0) : attribut passwordrules et longueurs ; asukey y ajoute les règles connues du site.
    const field = targets.find(p => p.getAttribute('passwordrules')) || targets[0] || el;
    const len = n => (Number.isInteger(n) && n > 0 && n <= 4096 ? n : 0);
    const r = await call('generate', { rules: String(field.getAttribute('passwordrules') || '').slice(0, 2000), minLength: len(field.minLength), maxLength: len(field.maxLength) });
    if (!r.ok) return;
    for (const p of targets) setValue(p, r.password);
    toast(r.rules ? t('generatedRules', 'Mot de passe généré selon les règles du site. Il sera proposé à l\'enregistrement.') : t('generated', 'Mot de passe généré. Il sera proposé à l\'enregistrement.'), 'away');
  }

  /* ---------- Cartes bancaires et identités (0.0.6) ---------- */
  const attrs = el => (el.autocomplete + ' ' + el.name + ' ' + el.id + ' ' + (el.getAttribute('aria-label') || '') + ' ' + (el.placeholder || '')).toLowerCase();
  const CARD = /cc-|card|carte|cvc|cvv|cryptogram|expir|holder|titulaire/;
  const IDENT = /given-name|family-name|first.?name|last.?name|prenom|prénom|surname|street|address|adresse|postal|zip|code.?postal|city|ville|country|pays|\btel\b|phone|telephone|téléphone|bday|birth|naissance/;
  function formKind(el) {
    if (!(el instanceof HTMLInputElement || el instanceof HTMLSelectElement) || isPassword(el)) return null;
    const a = attrs(el);
    if (CARD.test(a) && !/login|user/.test(a)) return 'card';
    if (IDENT.test(a) && !isOtp(el)) return 'identity';
    return null;
  }

  function setAny(el, v) {
    if (v == null || v === '') return;
    if (el instanceof HTMLSelectElement) {
      const want = String(v).toLowerCase();
      const opt = [...el.options].find(o => o.value.toLowerCase() === want || o.text.trim().toLowerCase() === want
        || o.value.replace(/^0/, '') === want.replace(/^0/, '') || o.value.slice(-2) === want.slice(-2) && want.length === 2);
      if (!opt) return;
      el.value = opt.value; el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true }));
    } else setValue(el, String(v));
  }

  function splitAddress(text) {
    const lines = String(text || '').split(/\r?\n/).map(l => l.trim()).filter(Boolean);
    const out = { line1: lines[0] || '', line2: '', postal: '', city: '', country: '' };
    for (const l of lines.slice(1)) {
      const m = /\b(\d{4,5})\s+(.+)/.exec(l);
      if (m && !out.postal) { out.postal = m[1]; out.city = m[2]; }
      else if (!out.postal && !out.line2) out.line2 = l;
      else out.country = l;
    }
    return out;
  }

  function fillCard(root, f) {
    const exp = /^(\d{1,2})\s*\/\s*(\d{2,4})$/.exec(f.expiry || '');
    const mm = exp ? exp[1].padStart(2, '0') : '', yy = exp ? exp[2].slice(-2) : '';
    for (const el of root.querySelectorAll('input, select')) {
      if (el.disabled || el.readOnly || !visible(el)) continue;
      const a = attrs(el);
      if (/cc-number|card.?num|numero.?carte|numéro|cardnumber/.test(a)) setAny(el, f.number);
      else if (/cc-name|holder|titulaire|name.?on.?card|nom.?sur/.test(a)) setAny(el, f.holder);
      else if (/cc-csc|cvc|cvv|cryptogram|security.?code/.test(a)) setAny(el, f.cvc);
      else if (/cc-exp-month|exp.?month|mois/.test(a)) setAny(el, mm);
      else if (/cc-exp-year|exp.?year|annee|année/.test(a)) setAny(el, el instanceof HTMLSelectElement || (el.maxLength > 0 && el.maxLength <= 2) ? yy : '20' + yy);
      else if (/cc-exp|expir|mm.?\/.?aa|mm.?\/.?yy/.test(a)) setAny(el, el.maxLength === 4 ? mm + yy : mm + '/' + yy);
    }
  }

  function fillIdentity(root, f) {
    const ad = splitAddress(f.address);
    for (const el of root.querySelectorAll('input, select')) {
      if (el.disabled || el.readOnly || !visible(el) || isPassword(el)) continue;
      const a = attrs(el);
      if (/given-name|first.?name|prenom|prénom/.test(a)) setAny(el, f.firstName);
      else if (/family-name|last.?name|surname|\bnom\b/.test(a)) setAny(el, f.lastName);
      else if (/(^| )name( |$)|full.?name|nom.?complet/.test(a)) setAny(el, [f.firstName, f.lastName].filter(Boolean).join(' '));
      else if (/email|e-mail|courriel/.test(a)) setAny(el, f.email);
      else if (/\btel\b|phone|telephone|téléphone|mobile/.test(a)) setAny(el, f.phone);
      else if (/postal|zip|code.?postal/.test(a)) setAny(el, ad.postal);
      else if (/address-level2|city|ville/.test(a)) setAny(el, ad.city);
      else if (/country|pays/.test(a)) setAny(el, ad.country);
      else if (/address-line2|complement|complément/.test(a)) setAny(el, ad.line2);
      else if (/street|address-line1|adresse|address/.test(a)) setAny(el, ad.line1);
      else if (/bday|birth|naissance/.test(a)) setAny(el, f.birthDate);
    }
  }

  async function fillForm(el, kind) {
    const r = await call('fill/list', { kind });
    if (!r.ok) { toast(t('fillFailed', 'Remplissage impossible'), 'worried'); return; }
    if (!r.items.length) { toast(kind === 'card' ? t('noCard', 'Aucune carte bancaire dans asukey') : t('noIdentity', 'Aucune identité dans asukey')); return; }
    const v = await panel({
      title: kind === 'card' ? t('cardTitle', 'Remplir avec une carte') : t('identityTitle', 'Remplir avec une identité'),
      text: await frameText(),
      list: r.items.map(i => ({ label: i.title, sub: i.sub, value: i.id })),
      actions: [{ label: t('cancel', 'Annuler'), value: 'cancel' }]
    });
    if (!r.items.some(i => i.id === v)) return;
    const g = await call('fill/get', { id: v });
    if (!g.ok) { toast(t('fillFailed', 'Remplissage impossible'), 'worried'); return; }
    const root = el.form || scope(el);
    if (kind === 'card') fillCard(root, g.fields); else fillIdentity(root, g.fields);
  }

  /* ---------- Identifiant sur deux pages (0.0.6) ---------- */
  const continueOffered = new Set();
  /** Vrai si la fenêtre « Continuer la connexion ? » s'est affichée. */
  async function offerContinue(el, kind = 'password') {
    if (continueOffered.has(kind)) return false;
    const c = await new Promise(res => chrome.runtime.sendMessage({ path: 'continue/take', body: { kind } }, x => res(chrome.runtime.lastError ? null : x)));
    if (!c || !c.id) return;
    continueOffered.add(kind);
    const login = (logins || []).find(l => l.id === c.id);
    if (!login) return;
    const otp = kind === 'otp';
    const v = await panel({ title: otp ? t('otpContinueTitle', 'Remplir le code de vérification ?') : t('continueTitle', 'Continuer la connexion ?'), text: withNote(await frameText(), login.username || login.title),
      actions: [{ label: t('cancel', 'Annuler'), value: 'cancel' }, { label: otp ? t('fillOtp', 'Remplir le code') : t('fillPassword', 'Remplir le mot de passe'), kind: 'primary', value: 'go' }] });
    if (v !== 'go') return true;
    if (!otp) { await fill(el, c.id); return true; }
    lastFilled = c.id;
    const r = await call('login/fill', { id: c.id });
    if (r.ok && r.totp) setOtp(el, r.totp); else toast(t('noOtp', 'Aucun code 2FA pour ce site'), 'curious');
    return true;
  }

  document.addEventListener('focusin', async e => {
    const el = e.target;
    if (!(el instanceof HTMLInputElement || el instanceof HTMLSelectElement) || !e.isTrusted) return;
    if (menuFor && menuFor !== el && !unlockToken) closeMenu();
    const kind = formKind(el);
    if (!(isPassword(el) || isUser(el) || isOtp(el) || kind) || tooSmall()) return;
    if (status === null || !status.ok || Date.now() - statusAt > 5000) await refresh(); else scanIcons();
    if (!enabled || !status.ok || document.activeElement !== el || Date.now() < muteUntil) return;
    if (status.unlocked && (isPassword(el) || isUser(el)) && lookalike && !lookWarned) { warnLookalike(); return; }
    if (isPassword(el) && !fieldsIn(scope(el)).user && status.unlocked && await offerContinue(el)) return;
    if (isOtp(el) && status.unlocked && !lastFilled) { offerContinue(el, 'otp'); return; }
    // Liste sous le champ dès le focus (0.4.0), sauf si l'utilisateur l'a fermée ou l'a désactivée dans asukey.
    if (status.inlineMenu !== false && !dismissed.has(el) && (isPassword(el) || isUser(el))) openMenu(el, true);
  }, true);
  document.addEventListener('focusout', () => setTimeout(() => {
    if (menuFor && !unlockToken && document.activeElement !== menuFor && document.hasFocus()) closeMenu();
    if (!(document.activeElement instanceof HTMLInputElement) || !icons.has(document.activeElement)) scanIcons();
  }, 150), true);

  /* ---------- Capture des identifiants saisis (0.1.5.1) ----------
   * Les valeurs tapées sont suivies pendant la saisie, puis transmises (mémoire de session du navigateur, 3 minutes
   * au plus) quand la connexion part : envoi du formulaire, bouton de connexion, Entrée, champ de mot de passe qui
   * disparaît (application monopage) ou page quittée. La bulle « Enregistrer dans asukey ? » s'affiche ensuite, sur la
   * même page ou sur la suivante. Connexion en deux étapes : l'identifiant de la première page est retenu. */
  let captured = '', capturedHere = false;
  let typed = { username: '', password: '', field: null };

  function current(root) {
    const f = fieldsIn(root);
    const pw = f.pw.map(p => p.value).filter(Boolean);
    return { username: f.user ? f.user.value.trim() : '', password: pw.length ? pw[pw.length - 1] : '' }; // formulaire de changement : le nouveau
  }

  function capture(root, later = true) {
    let { username, password } = current(root);
    if (!password && typed.password && (!typed.field || !typed.field.isConnected || root.contains(typed.field))) { password = typed.password; username = username || typed.username; }
    if (!password) {
      // Première étape d'une connexion en deux pages : seulement l'identifiant.
      if (username) chrome.runtime.sendMessage({ path: 'user/put', body: { username } }, () => void chrome.runtime.lastError);
      return;
    }
    const sig = username + '\u0000' + password;
    if (sig === captured) return;
    captured = sig;
    chrome.runtime.sendMessage({ path: 'pending/put', body: { username, password } }, () => void chrome.runtime.lastError);
    if (later) setTimeout(checkPending, 2000); // application monopage : pas de rechargement
    capturedHere = true;
  }

  // Suivi de la saisie (événements réels uniquement).
  document.addEventListener('input', e => {
    const el = e.target;
    if (!e.isTrusted || !(el instanceof HTMLInputElement)) return;
    if (isPassword(el)) { const f = fieldsIn(scope(el)); typed = { username: f.user ? f.user.value.trim() : typed.username, password: el.value, field: el }; }
    else if (isUser(el) || /username|email/.test(el.autocomplete)) typed.username = el.value.trim();
  }, true);

  const LOGIN_WORDS = /log|sign|connex|connect|identif|auth|acc[eé]d|entrer|valid|continu|submit|enregistr|save|next|suivant|ok\b|go\b|cr[eé]er|register|inscri|modifier|changer|update/i;
  document.addEventListener('submit', e => { if (e.isTrusted && e.target instanceof HTMLFormElement) capture(e.target); }, true);
  document.addEventListener('click', e => {
    if (!e.isTrusted) return;
    const b = e.target instanceof Element && e.target.closest('button, input[type=submit], input[type=button], [role=button], a');
    if (!b) return;
    const label = (b.textContent || b.value || '') + ' ' + (b.id || '') + ' ' + (b.getAttribute('aria-label') || '') + ' ' + (b.className || '');
    if ((b.type === 'submit' && b.form) || LOGIN_WORDS.test(label)) capture(scope(b));
  }, true);
  document.addEventListener('keydown', e => { if (e.isTrusted && e.key === 'Enter' && e.target instanceof HTMLInputElement) capture(scope(e.target)); }, true);

  // « Continuer avec Google / Apple / Microsoft… » (0.2.0) : on retient le service, la bulle viendra au retour sur le site.
  const SSO = [
    ['Google', /google/i, /(^|\.)accounts\.google\.com$/],
    ['Apple', /apple/i, /(^|\.)appleid\.apple\.com$/],
    ['Microsoft', /microsoft|outlook|live\b/i, /(^|\.)(login\.microsoftonline\.com|login\.live\.com)$/],
    ['Facebook', /facebook/i, /(^|\.)facebook\.com$/],
    ['GitHub', /github/i, /(^|\.)github\.com$/],
  ];
  const SSO_WORDS = /continu|sign|log|connect|connex|inscri|s'identifier|with|avec|using|via/i;
  function ssoOf(el) {
    const href = el.href || el.getAttribute('data-href') || el.getAttribute('formaction') || '';
    let host = '';
    try { host = href ? new URL(href, location.href).hostname : ''; } catch { host = ''; }
    const label = ((el.textContent || '') + ' ' + (el.getAttribute('aria-label') || '') + ' ' + (el.title || '') + ' ' + (el.className || '') + ' ' + (el.id || '')).slice(0, 400);
    for (const [name, word, hostRe] of SSO) {
      if (host && hostRe.test(host)) return name;
      if (word.test(label) && SSO_WORDS.test(label)) return name;
    }
    return '';
  }
  if (TOP) document.addEventListener('click', e => {
    if (!e.isTrusted) return;
    const el = e.target instanceof Element && e.target.closest('button, a, [role=button], input[type=submit], input[type=button]');
    if (!el || SSO.some(([, , hostRe]) => hostRe.test(location.hostname))) return; // pas sur la page du service lui-même
    const provider = ssoOf(el);
    if (provider) chrome.runtime.sendMessage({ path: 'sso/put', body: { provider } }, () => void chrome.runtime.lastError);
  }, true);
  // Page quittée (connexion par script puis redirection) : la bulle s'affichera sur la page suivante.
  addEventListener('pagehide', () => { if (typed.password) capture(document.body, false); });
  // Application monopage : le champ de mot de passe rempli disparaît après la connexion.
  new MutationObserver(() => {
    watchStep();
    scheduleScan();
    if (typed.password && typed.field && (!typed.field.isConnected || !visible(typed.field))) {
      const keep = typed; capture(document.body); typed = { username: keep.username, password: '', field: null };
    }
  }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['style', 'class', 'hidden'] });

  const ask = (path, body) => new Promise(res => chrome.runtime.sendMessage({ path, body }, x => res(chrome.runtime.lastError ? null : x)));

  let checking = false;
  async function checkPending() {
    // Cadre intégré : seulement s'il a lui-même capté une connexion (sinon chaque publicité interrogerait asukey).
    if (checking || (!TOP && !capturedHere)) return; checking = true;
    try {
      const r = await ask('pending/check');
      if (!r) return;
      if (!r.ok) {
        // Pas associé ou asukey fermé : on le dit une fois, sinon l'identifiant serait perdu sans explication.
        if (r.error === 'UNPAIRED') toast(t('saveNotPaired', 'Associe l\'extension à asukey pour enregistrer tes identifiants.'));
        else if (r.error === 'OFFLINE') toast(t('saveNotRunning', 'asukey n\'est pas lancé. Identifiant non enregistré.'));
        return;
      }
      if (r.state !== 'new' && r.state !== 'update' && r.state !== 'locked') return;
      if (status === null) await refresh();
      if (status && status.savePrompt === false) { ask('pending/drop'); return; }
      const locked = r.state === 'locked';
      const via = r.sso ? t('ssoVia', 'Se connecte avec $1', r.sso) + ' · ' : '';
      const look = r.state === 'new' && r.lookalike && r.lookalike.site && !(await trusted())
        ? t('lookSave', 'Attention : cette page n\'est pas $1, mais son adresse lui ressemble.', r.lookalike.site) + ' ' : '';
      const v = await panel({
        mood: look ? 'worried' : 'curious',
        title: r.sso && r.state === 'update' ? t('ssoUpdateTitle', 'Noter le service de connexion ?') : r.state === 'update' ? t('updateTitle', 'Mettre à jour le mot de passe ?') : t('saveTitle', 'Enregistrer dans asukey ?'),
        text: look + via + (r.username ? r.username + ' · ' : '') + (r.state === 'update' ? r.title : r.host) + (locked ? ' — ' + t('saveLockedHint', 'asukey va s\'ouvrir pour être déverrouillé.') : ''),
        actions: [{ label: t('notNow', 'Pas maintenant'), value: 'drop' },
          { label: locked ? t('unlockAndSave', 'Déverrouiller et enregistrer') : r.state === 'update' ? t('update', 'Mettre à jour') : t('save', 'Enregistrer'), kind: 'primary', value: 'save' },
          // « Jamais pour ce site » (0.4.0) : retenu dans asukey (Réglages › Navigateur), même verrouillé.
          ...(r.state === 'update' || r.sso ? [] : [{ label: t('neverSite', 'Jamais pour ce site'), kind: 'link', value: 'never' }])],
        bubble: true
      });
      if (v === 'closed') return; // une autre bulle a pris la place : la demande reste en attente
      if (v === 'never') {
        await ask('pending/drop');
        const n = await ask('never/save');
        toast(n && n.ok ? t('neverSaved', 'asukey ne proposera plus d\'enregistrer sur ce site.') : t('saveFailed', 'Enregistrement impossible'));
        return;
      }
      if (v !== 'save') { ask('pending/drop'); return; }
      if (locked) {
        // 0.4.0 : asukey lance directement Windows Hello (ou attend le mot de passe maître), puis rend la main au
        // navigateur ; l'enregistrement se fait tout seul ensuite (2 minutes au plus).
        ask('unlock');
        toast(t('waitUnlock', 'Déverrouille asukey pour enregistrer l\'identifiant.'));
        let ready = false;
        for (let i = 0; i < 80 && !ready; i++) {
          await new Promise(res => setTimeout(res, 1500));
          const c = await ask('pending/check');
          if (!c || !c.ok || c.state === 'none' || c.state === 'same') return;
          ready = c.state === 'new' || c.state === 'update';
        }
        if (!ready) { toast(t('saveFailed', 'Enregistrement impossible')); return; }
      }
      const s = (await ask('pending/save')) || {};
      toast(s.ok ? t('saved', 'Enregistré dans asukey') : s.error === 'LOCKED' ? t('locked', 'asukey est verrouillé') : t('saveFailed', 'Enregistrement impossible'), s.ok ? 'happy' : s.error === 'LOCKED' ? 'asleep' : 'worried');
    } finally { checking = false; }
  }

  // Menu contextuel et raccourci clavier (0.2.1) : le champ visé est celui du clic droit, sinon celui qui a le focus,
  // sinon le premier champ de connexion de la page.
  let lastContext = null;
  document.addEventListener('contextmenu', e => { if (e.isTrusted && e.target instanceof HTMLInputElement) lastContext = e.target; }, true);
  function target(from) {
    if (from === 'context' && lastContext && lastContext.isConnected) return lastContext;
    const a = document.activeElement;
    if (a instanceof HTMLInputElement && (isUser(a) || isPassword(a) || isOtp(a) || formKind(a))) return a;
    const f = fieldsIn(document.body);
    return f.user || f.pw[0] || null;
  }
  chrome.runtime.onMessage.addListener((m, sender) => {
    if (sender.id !== chrome.runtime.id || !m || m.coffre !== 'action') return;
    if (m.from === 'key') {
      if (!document.hasFocus()) return; // un seul cadre répond : celui qui a le focus
      if (document.activeElement instanceof HTMLIFrameElement) return; // c'est le cadre intégré qui répondra
    }
    const el = target(m.from);
    if (!el) { if (m.from === 'key' && TOP) toast(t('popupNoField', 'Aucun champ de connexion sur cette page')); return; }
    el.focus();
    if (m.action === 'generate') generate(el);
    else if (m.action === 'user') call('username', {}).then(r => { if (r.ok) setValue(el, r.username); });
    else { dismissed.delete(el); openMenu(el, false); }
  });

  // Remplissage demandé depuis la fenêtre de l'extension.
  chrome.runtime.onMessage.addListener((m, sender, reply) => {
    if (sender.id !== chrome.runtime.id || !m || m.coffre !== 'fill') return;
    // Page principale puis cadres intégrés (0.1.8) : seul un cadre avec un champ visible répond au second envoi.
    if (m.frames && TOP) return;
    const f = fieldsIn(document.body);
    const target = f.pw[0] || f.user;
    if (!target || tooSmall()) { if (!m.frames) reply({ ok: false, error: 'NO_FIELD' }); return; }
    fill(target, m.id).then(() => reply({ ok: true }));
    return true;
  });

  if (document.readyState === 'complete') checkPending(); else addEventListener('load', checkPending, { once: true });
  scheduleScan();
  addEventListener('pagehide', closeMenu);
  // Icône de la barre d'outils (0.4.0) : nombre d'identifiants du site, redemandé quand la page revient au premier plan.
  const badgeNow = () => { if (TOP && document.visibilityState === 'visible') chrome.runtime.sendMessage({ path: 'badge/refresh' }, () => void chrome.runtime.lastError); };
  badgeNow(); addEventListener('focus', badgeNow); document.addEventListener('visibilitychange', badgeNow);

  // Autre gestionnaire de mots de passe (0.4.1) : 1Password, Bitwarden… ajoutent leurs propres éléments aux champs de
  // connexion. On note seulement sa présence (sans le nommer), pour le bandeau de la fenêtre d'asukey.
  const OTHER_MANAGERS = [
    ['1Password', 'com-1password-button, com-1password-menu, [data-com-onepassword-filled]'],
    ['Bitwarden', 'bit-inline-menu-button, #bit-notification-bar-iframe, [data-bwautofill]'],
    ['LastPass', '[data-lastpass-icon-root], [data-lastpass-root]'],
    ['Dashlane', '[data-dashlanecreated], [data-dashlane-rid]'],
    ['Proton Pass', 'protonpass-root, protonpass-control'],
    ['NordPass', '[data-np-checked], [data-np-autofill-field-type]'],
    ['KeePassXC', 'kpxc-banner, .kpxc-username-icon, .kpxc-totp-icon'],
    ['Keeper', 'keeper-lock, [data-keeper-lock-id]'],
  ];
  let otherSeen = false;
  const findOther = () => {
    if (otherSeen || !TOP) return;
    for (const [, sel] of OTHER_MANAGERS) {
      let hit = null; try { hit = document.querySelector(sel); } catch { /* sélecteur refusé : ignoré */ }
      if (hit) { otherSeen = true; chrome.runtime.sendMessage({ path: 'others/seen' }, () => void chrome.runtime.lastError); return; }
    }
  };
  if (TOP) { setTimeout(findOther, 2500); addEventListener('focusin', () => setTimeout(findOther, 800)); }
  void close;
})();
