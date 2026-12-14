// Bulles asukey (Shadow DOM fermé) : le protocole DevTools voit à travers (pierce), la page non.
// clickPanel clique un vrai clic souris (isTrusted) au centre du bouton trouvé : plus de coordonnées en dur.
'use strict';

async function findBox(page, pred) {
  const s = await page.context().newCDPSession(page);
  try {
    const { root } = await s.send('DOM.getDocument', { depth: -1, pierce: true });
    let found = null;
    const walk = (n, inPanel) => {
      if (found) return;
      const here = inPanel || n.localName === 'asukey-panel';
      if (here && n.localName === 'button') {
        const a = {}; for (let i = 0; i < (n.attributes || []).length; i += 2) a[n.attributes[i]] = n.attributes[i + 1];
        if (pred(a)) { found = n; return; }
      }
      for (const c of [...(n.shadowRoots || []), ...(n.children || [])]) walk(c, here);
    };
    walk(root, false);
    if (!found) return null;
    const { model } = await s.send('DOM.getBoxModel', { nodeId: found.nodeId });
    const q = model.border;
    return { x: (q[0] + q[4]) / 2, y: (q[1] + q[5]) / 2 };
  } finally { await s.detach().catch(() => {}); }
}

/** Clique le bouton d'une bulle asukey : value = data-v (« save », « update »…) ou, par défaut, le bouton principal. */
async function clickPanel(page, value) {
  for (let i = 0; i < 40; i++) {
    const box = await findBox(page, a => value ? a['data-v'] === value : / primary\b/.test(' ' + (a.class || '')));
    if (box) { await page.mouse.click(box.x, box.y); return true; }
    await new Promise(r => setTimeout(r, 200));
  }
  return false;
}

module.exports = { clickPanel };
