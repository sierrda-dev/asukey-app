// asukey — Suki, la mascotte serrure (1.0.1), et les couleurs des pilules : mêmes dessins et mêmes valeurs que
// l'application (Views/SukiFace.cs, Theme.Pill*). Chargé avant content.js, autofill.js et popup.js. Aucun accès au coffre.
(() => {
  'use strict';
  const NS = 'http://www.w3.org/2000/svg';
  // La serrure d'asukey avec deux yeux, dans un dessin de 34 × 46,5 : seule la forme des yeux change selon l'humeur.
  const eyes = draw => [draw(11.6, -1), draw(22.4, 1)].join('');
  const tall = (half, dx = 0) => eyes(x => `M${x + dx} ${15 - half}V${15 + half}`);
  const SMILE = eyes(x => `M${x - 2.9} 16.3Q${x} 11.2 ${x + 2.9} 16.3`);
  const MOODS = { // [tracé, épaisseur]
    calm: [tall(1.32), 4.1], curious: [tall(2.15), 4.1], focused: [tall(0.01), 4.1], away: [tall(1.32, 3.6), 4.1],
    worried: [eyes((x, side) => `M${x - 2.5} ${15 - 1.75 * side}L${x + 2.5} ${15 + 1.75 * side}`), 2.4],
    happy: [SMILE, 2.4], asleep: [eyes(x => `M${x - 2.7} 15.5h5.4`), 2.4],
  };
  /** Suki, à <width> px de large : couleur du texte dans une pilule, de la pilule quand elle est posée sur la page (bare). */
  function face(mood = 'calm', width = 26, bare = false) {
    const make = (n, a, ...kids) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); e.append(...kids); return e; };
    const [skin, ink] = bare ? ['var(--pill)', 'var(--pillInk)'] : ['var(--pillInk)', 'var(--pill)'];
    const [d, thick] = MOODS[mood] || MOODS.calm;
    const svg = make('svg', { viewBox: '0 0 34 46.5', width, height: Math.round(width * 46.5 / 34), 'aria-hidden': 'true', 'data-mood': mood },
      make('path', { d: 'M8.69 29.6A16.8 16.8 0 0 0 25.31 29.6L28.6 43.6a2.4 2.4 0 0 1-2.4 2.9H7.8a2.4 2.4 0 0 1-2.4-2.9z' }),
      make('circle', { cx: 17, cy: 15, r: 15 }), make('path', { d, 'stroke-width': thick, 'stroke-linecap': 'round' }));
    // Par le style, pas par un attribut : les variables n'y sont pas lues.
    svg.style.fill = skin; Object.assign(svg.lastChild.style, { fill: 'none', stroke: ink });
    return svg;
  }
  // Pilule noire en clair, blanche en sombre. Le filet la garde visible sur une page de la même couleur.
  const LIGHT = '--pill:#000;--pillInk:#fff;--pillInk2:rgba(255,255,255,.76);--pillRule:rgba(255,255,255,.2);--pillHover:rgba(255,255,255,.15);--pillMain:#dbdbdb;--pillLink:#8cc0ff;--pillDanger:#ff9a90;--pillRing:rgba(255,255,255,.24)';
  const DARK = '--pill:#fff;--pillInk:#1a1b1f;--pillInk2:rgba(26,27,31,.76);--pillRule:rgba(20,30,60,.16);--pillHover:rgba(20,30,60,.09);--pillMain:#3a3b3f;--pillLink:#0560cc;--pillDanger:#b3261a;--pillRing:rgba(0,0,0,.16)';
  // Menus en liste (1.0.1, Views/ActionList.cs) : plaque blanche en clair, grise en sombre, icônes de couleur.
  const MENU_LIGHT = ';--plate:#fff;--plateLine:#d9dde6;--plateInk:#1b1b1b;--plateInk2:#5f6066;--plateHover:rgba(0,0,0,.055);--plateRule:#e4e6eb;--plateShadow:0 12px 32px rgba(20,30,60,.18);--hue0:#0570eb;--hue1:#6a45f5;--hue2:#12924a;--hue3:#b86a00';
  const MENU_DARK = ';--plate:#2c2d31;--plateLine:#45474e;--plateInk:#fff;--plateInk2:#c6c6c9;--plateHover:rgba(255,255,255,.08);--plateRule:#45474e;--plateShadow:0 12px 32px rgba(0,0,0,.5);--hue0:#76b0f4;--hue1:#b3a2ff;--hue2:#6ccb5f;--hue3:#ffb457';
  /** Variables posées sur un élément intérieur (jamais sur :host, que la page peut modifier). */
  const vars = sel => `${sel}{${LIGHT}${MENU_LIGHT}}@media (prefers-color-scheme:dark){${sel}{${DARK}${MENU_DARK}}}`;

  /** Tuile d'un identifiant : deux lettres et une teinte pâle propres à son nom, les mêmes que dans l'application (Ui.QuietTile). */
  function tile(title) {
    let name = String(title || '').trim();
    if (/^www\./i.test(name)) name = name.slice(4);
    const letters = [...name].filter(c => /[\p{L}\p{Nd}]/u.test(c)).slice(0, 2).join('') || name.slice(0, 1) || '?';
    let h = 0; const low = name.toLowerCase();
    for (let i = 0; i < low.length; i++) h = (h * 31 + low.charCodeAt(i)) | 0;
    const hue = Math.abs(h % 360), c = (1 - Math.abs(2 * .48 - 1)) * .55, x = c * (1 - Math.abs(hue / 60 % 2 - 1)), m = .48 - c / 2;
    const rgb = [[c, x, 0], [x, c, 0], [0, c, x], [0, x, c], [x, 0, c], [c, 0, x]][Math.floor(hue / 60)].map(v => (v + m) * 255);
    const mix = (a, b, k) => `rgb(${a.map((v, i) => Math.round(v + (b[i] - v) * k)).join(' ')})`;
    const dark = matchMedia('(prefers-color-scheme: dark)').matches;
    return { text: letters[0].toUpperCase() + letters.slice(1),
      background: dark ? mix([53, 55, 62], rgb, .35) : mix([255, 255, 255], rgb, .17), color: dark ? mix(rgb, [255, 255, 255], .6) : mix(rgb, [0, 0, 0], .35) };
  }
  // Suki n'est pas dans la 1.0.1 : aucun visage, le logo d'asukey à la place. Les conseils et les messages restent.
  const shown = false;
  globalThis.AsukeySuki = Object.freeze({ face, vars, tile, shown });
})();
