// asukey — Suki, la mascotte pilule (1.0.0), et les couleurs des pilules : mêmes dessins et mêmes valeurs que
// l'application (Views/Suki.cs, Theme.Pill*). Chargé avant content.js, autofill.js et popup.js. Aucun accès au coffre.
(() => {
  'use strict';
  const NS = 'http://www.w3.org/2000/svg';
  // Visage dans un dessin de 96 × 56 : [tracé, épaisseur]. Traits ronds, deux yeux et une bouche.
  const eye = (x, y, half, thick) => [`M${x} ${y - half}V${y + half}`, thick];
  const eyes = (dx, dy, half, thick) => [eye(36 + dx, 25 + dy, half, thick), eye(60 + dx, 25 + dy, half, thick)];
  const curve = (x, y, half, ends, bend, thick) => [`M${x - half} ${y + ends}Q${x} ${y + bend} ${x + half} ${y + ends}`, thick];
  const MOODS = {
    calm: [...eyes(0, 0, 4.5, 8), curve(48, 38, 4, 0, 3.5, 2.8)],
    curious: [...eyes(-8, 1, 4.5, 8), curve(40, 39, 4, 0, 3.5, 2.8)],
    worried: [...eyes(0, -1, 6, 9), curve(48, 39, 3.5, 1.5, -2, 2.8)],
    focused: [...eyes(5, 1, 1.8, 8), curve(53, 39, 3, 0, 0, 2.8)],
    away: [...eyes(12, -5, 4.5, 8), ['M60 35h.01', 5.5]],
    happy: [curve(36, 25, 5.5, 2.5, -6, 4), curve(60, 25, 5.5, 2.5, -6, 4), curve(48, 38, 5.5, -1, 5.5, 3)],
    asleep: [curve(36, 28, 5, -1, 4, 3.6), curve(60, 28, 5, -1, 4, 3.6)],
  };
  /** Visage de Suki, dans la couleur du texte autour. Décor : le texte à côté dit tout. */
  function face(mood = 'calm', width = 84) {
    const svg = document.createElementNS(NS, 'svg');
    const set = (n, a) => { for (const k in a) n.setAttribute(k, a[k]); return n; };
    set(svg, { viewBox: '0 0 96 56', width, height: Math.round(width * 56 / 96), fill: 'none', stroke: 'currentColor', 'stroke-linecap': 'round', 'aria-hidden': 'true', 'data-mood': mood });
    for (const [d, w] of MOODS[mood] || MOODS.calm) svg.appendChild(set(document.createElementNS(NS, 'path'), { d, 'stroke-width': w }));
    return svg;
  }
  // Pilule noire en clair, blanche en sombre. Le filet la garde visible sur une page de la même couleur.
  const LIGHT = '--pill:#000;--pillInk:#fff;--pillInk2:rgba(255,255,255,.76);--pillRule:rgba(255,255,255,.2);--pillHover:rgba(255,255,255,.15);--pillMain:#dbdbdb;--pillLink:#8cc0ff;--pillDanger:#ff9a90;--pillRing:rgba(255,255,255,.24)';
  const DARK = '--pill:#fff;--pillInk:#1a1b1f;--pillInk2:rgba(26,27,31,.76);--pillRule:rgba(20,30,60,.16);--pillHover:rgba(20,30,60,.09);--pillMain:#3a3b3f;--pillLink:#0560cc;--pillDanger:#b3261a;--pillRing:rgba(0,0,0,.16)';
  /** Variables posées sur un élément intérieur (jamais sur :host, que la page peut modifier). */
  const vars = sel => `${sel}{${LIGHT}}@media (prefers-color-scheme:dark){${sel}{${DARK}}}`;
  globalThis.AsukeySuki = Object.freeze({ face, vars });
})();
