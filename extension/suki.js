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
  /** Variables posées sur un élément intérieur (jamais sur :host, que la page peut modifier). */
  const vars = sel => `${sel}{${LIGHT}}@media (prefers-color-scheme:dark){${sel}{${DARK}}}`;
  // Suki n'est pas dans la 1.0.1 : aucun visage, le logo d'asukey à la place. Les conseils et les messages restent.
  const shown = false;
  globalThis.AsukeySuki = Object.freeze({ face, vars, shown });
})();
