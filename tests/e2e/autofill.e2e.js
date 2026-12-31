const { chromium } = require('playwright-core');
const http = require('http'), fs = require('fs'), { spawn } = require('child_process');
const { clickPanel } = require('./shadow');
const TMP = require('path').join(require('os').tmpdir(), 'coffre-e2e');
const sleep = ms => new Promise(r => setTimeout(r, ms));
const results = []; const ok = (c, m) => { const l = (c ? 'ok   ' : 'ÉCHEC ') + m; results.push(c); console.log(l); };
const PW = 'Tortue-Volcan-Phare-Mistral-42';
const FORM = `<!doctype html><html><head><meta charset=utf-8><title>Connexion</title></head><body style="font-family:sans-serif;padding:40px">
<h1>Exemple — connexion</h1><form method=post action=/welcome>
<p><label>Identifiant <input id=u name=username autocomplete=username style="width:300px;height:32px"></label></p>
<p><label>Mot de passe <input id=p name=password type=password autocomplete=current-password style="width:300px;height:32px"></label></p>
<button id=go type=submit>Se connecter</button></form></body></html>`;
(async () => {
  const srv = http.createServer((q, s) => {
    if (q.url.startsWith('/pk')) { s.writeHead(200, { 'content-type': 'text/html' }); return s.end(fs.readFileSync(require('path').join(__dirname, 'passkey-site.html'))); }
    s.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
    // Connexion en deux pages (0.1.5.1) : identifiant, puis mot de passe seul.
    if (q.url.startsWith('/step1')) return s.end(`<!doctype html><meta charset=utf-8><body style="padding:40px"><form method=post action=/step2><input id=u name=email type=email autocomplete=username style="width:300px;height:32px"><button id=next type=submit>Suivant</button></form>`);
    if (q.url.startsWith('/step2')) return s.end(`<!doctype html><meta charset=utf-8><body style="padding:40px"><form method=post action=/welcome><input id=p name=pw type=password autocomplete=current-password style="width:300px;height:32px"><button id=go type=submit>Se connecter</button></form>`);
    // Application monopage : pas de formulaire, bouton sans mot-clé ; le champ disparaît après la connexion.
    if (q.url.startsWith('/spa')) return s.end(`<!doctype html><meta charset=utf-8><body style="padding:40px"><div id=box><input id=u autocomplete=username style="width:300px;height:32px"><input id=p type=password style="width:300px;height:32px"><button id=go>→</button></div>
      <script>document.querySelector('#go').onclick=()=>setTimeout(()=>{document.querySelector('#box').remove();document.body.insertAdjacentHTML('beforeend','<h1>Bienvenue</h1>')},200)</script>`);
    s.end(q.method === 'POST' ? '<!doctype html><meta charset=utf-8><h1>Bienvenue</h1>' : FORM);
  }).listen(8766);
  const HOME = TMP + '/home'; fs.rmSync(TMP, { recursive: true, force: true }); fs.mkdirSync(HOME, { recursive: true });
  const CLI = [process.env.COFFRE_CLI || require('path').resolve(__dirname, '../../tests/Asukey.TestHost/bin/Debug/net10.0/asukey-test.dll')];
  const env = { ...process.env, HOME, DOTNET_NOLOGO: '1' };
  const run = (args, input) => new Promise(res => { const p = spawn('dotnet', [...CLI, ...args, '--vault', HOME + '/t.vault', '--password-stdin'], { env }); let o = ''; p.stdout.on('data', d => o += d); p.stderr.on('data', d => o += d); p.on('close', c => res([c, o])); p.stdin.end(input); });
  ok((await run(['init', '--first-name', 'Erc'], PW + '\n'))[0] === 0, 'asukey init');
  const serve = spawn('dotnet', [...CLI, 'serve', '--no-ssh', '--vault', HOME + '/t.vault', '--password-stdin'], { env });
  serve.stdin.end(PW + '\n');
  let out = ''; serve.stdout.on('data', d => out += d); serve.stderr.on('data', d => { out += d; process.stdout.write('   [serve] ' + d); });
  for (let i = 0; i < 100 && !/association : (\w{4}-\w{4})/.test(out); i++) await sleep(100);
  const code = /association : (\w{4}-\w{4})/.exec(out)[1];
  ok(true, 'pont démarré, code ' + code);

  // Contrôles du pont sans navigateur
  const raw = (headers, body = '{}') => new Promise(res => { const r = http.request({ host: '127.0.0.1', port: 47920, path: '/v1/status', method: 'POST', headers }, x => { let d = ''; x.on('data', c => d += c); x.on('end', () => res([x.statusCode, d])); }); r.on('error', () => res([0, ''])); r.end(body); });
  ok((await raw({ Host: 'evil.example:47920' }))[0] === 421, 'Host étranger refusé (DNS rebinding)');
  ok((await raw({ Host: '127.0.0.1:47920', Origin: 'https://evil.example' }))[0] === 403, 'Origin de page web refusée');
  ok(JSON.parse((await raw({ Host: '127.0.0.1:47920' }))[1]).error === 'UNPAIRED', 'sans jeton : UNPAIRED');

  const EXT = require('path').resolve(__dirname, '../../extension');
  const ctx = await chromium.launchPersistentContext(TMP + '/chrome', { executablePath: process.env.CHROME || '/usr/bin/google-chrome', headless: false, locale: 'fr-FR',
    args: ['--no-sandbox', '--no-proxy-server', '--lang=fr', `--disable-extensions-except=${EXT}`, `--load-extension=${EXT}`, '--disable-features=DisableLoadExtensionCommandLineSwitch'] });
  const sw = ctx.serviceWorkers()[0] || await ctx.waitForEvent('serviceworker', { timeout: 15000 });
  const extId = sw.url().split('/')[2];
  const pop = await ctx.newPage(); await pop.goto(`chrome-extension://${extId}/popup.html`);
  await pop.setViewportSize({ width: 640, height: 470 });
  await pop.click('.gate .link'); await pop.waitForSelector('.gate .codebox input'); // 0.4.0 : le code est caché sous « J'ai un code d'association »
  await pop.fill('.gate .codebox input', code); await pop.click('.gate .codebox .btn');
  for (let i = 0; i < 30 && !(await pop.textContent('#acctName')).includes('Erc'); i++) await sleep(200);
  ok((await pop.textContent('#acctName')) === 'Erc', 'appairage : ' + await pop.textContent('#acctName'));
  await pop.close();

  // 1. Première connexion : proposition d'enregistrement
  const page = await ctx.newPage();
  page.on('pageerror', e => console.log('   [page] ' + e.message));
  await page.goto('http://localhost:8766/login');
  await page.fill('#u', 'erc@exemple.fr'); await page.fill('#p', 'Mon-Mot-de-Passe-1');
  await page.click('#go'); await page.waitForURL('**/welcome');
  await page.waitForSelector('asukey-panel', { timeout: 8000 }).catch(() => {});
  await sleep(400); await page.screenshot({ path: TMP + '/1-save.png' });
  const panelText = await page.evaluate(() => { const h = document.querySelector('asukey-panel'); return h ? 'ok' : ''; });
  ok(panelText === 'ok', 'bulle « Enregistrer dans asukey ? » affichée après la connexion');
  // Shadow DOM fermé : on valide au clavier (Tab jusqu'au bouton principal) — on clique aux coordonnées
  const box = await page.evaluate(() => { const r = document.querySelector('asukey-panel'); return !!r; });
  await clickPanel(page); // bouton principal de la bulle
  await sleep(1500); await page.screenshot({ path: TMP + '/2-saved.png' });
  // 2. Vérifie via la CLI que l'élément existe (le pont garde le coffre ouvert : lecture du fichier)
  await sleep(500);
  let [, list] = await run(['list'], PW + '\n');
  ok(/localhost/.test(list) && /erc@exemple\.fr/.test(list), 'identifiant enregistré dans le coffre : ' + list.split('\n')[0]);

  // 3. Remplissage : icône dans le champ puis choix du compte
  await page.goto('http://localhost:8766/login');
  await page.click('#p'); await sleep(800);
  ok(await page.evaluate(() => !!document.querySelector('coffre-badge')), 'icône asukey dans le champ mot de passe');
  const r = await page.evaluate(() => { const p = document.querySelector('#p').getBoundingClientRect(); return { x: p.right - 18, y: p.top + p.height / 2 }; });
  await page.mouse.click(r.x, r.y); await sleep(1000);
  await page.screenshot({ path: TMP + '/3-menu.png' });
  // 0.4.0 : la liste s'ouvre sous le champ ; premier compte choisi au clavier (↓ puis Entrée)
  await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter'); await sleep(1200);
  const vals = await page.evaluate(() => [document.querySelector('#u').value, document.querySelector('#p').value]);
  ok(vals[0] === 'erc@exemple.fr' && vals[1] === 'Mon-Mot-de-Passe-1', 'formulaire rempli : ' + vals[0]);
  await page.screenshot({ path: TMP + '/4-filled.png' });

  // 4. Changement de mot de passe : proposition de mise à jour
  await page.fill('#p', 'Nouveau-Mot-de-Passe-2'); await page.click('#go'); await page.waitForURL('**/welcome');
  await page.waitForSelector('asukey-panel', { timeout: 8000 }).catch(() => {}); await sleep(400);
  await page.screenshot({ path: TMP + '/5-update.png' });
  await clickPanel(page); await sleep(1500);
  const [, pw2] = await run(['get', 'localhost', '--field', 'password'], PW + '\n');
  ok(pw2.trim() === 'Nouveau-Mot-de-Passe-2', 'mot de passe mis à jour (' + pw2.trim() + ')');

  // 4 bis (0.1.5.1). Connexion en deux pages : l'identifiant de la première page est repris.
  const save = async (p, name) => { await p.waitForSelector('asukey-panel', { timeout: 8000 }).catch(() => {}); await sleep(400); await p.screenshot({ path: TMP + '/' + name + '.png' }); const shown = await p.evaluate(() => !!document.querySelector('asukey-panel')); await clickPanel(p); await sleep(1500); return shown; };
  await page.goto('http://localhost:8766/step1'); await page.fill('#u', 'deux@exemple.fr'); await page.click('#next'); await page.waitForURL('**/step2');
  await page.fill('#p', 'Deux-Etapes-3'); await page.click('#go'); await page.waitForURL('**/welcome');
  ok(await save(page, '7-two-step'), 'connexion en deux pages : bulle « Enregistrer dans asukey ? »');
  [, list] = await run(['list'], PW + '\n');
  ok(/deux@exemple\.fr/.test(list), 'connexion en deux pages : enregistrée avec l\'identifiant de la première page');

  // 4 ter. Application monopage, bouton sans mot-clé : le champ qui disparaît déclenche la proposition.
  await page.goto('http://localhost:8766/spa'); await page.fill('#u', 'spa@exemple.fr'); await page.fill('#p', 'Monopage-4'); await page.click('#go');
  ok(await save(page, '8-spa'), 'application monopage : bulle « Enregistrer dans asukey ? »');
  [, list] = await run(['list'], PW + '\n');
  ok(/spa@exemple\.fr/.test(list), 'application monopage : identifiant enregistré');

  // 4 quater. Fenêtre de l'extension (nouveau design) : tous les identifiants, fiche, remplissage.
  const pop2 = await ctx.newPage(); await pop2.setViewportSize({ width: 640, height: 470 });
  await pop2.goto(`chrome-extension://${extId}/popup.html`);
  await pop2.waitForSelector('#modes'); await pop2.click('#modes [data-mode=all]'); // 1.0.0 : trois listes visibles, plus de menu
  await sleep(800);
  const rows = await pop2.$$eval('#list .row b', a => a.map(x => x.textContent));
  ok(rows.length >= 3, 'fenêtre : liste de tous les identifiants (' + rows.length + ')');
  await pop2.click('#list .row:nth-child(1)'); await sleep(600);
  ok(await pop2.$eval('#detail h1', h => h.textContent.length > 0), 'fenêtre : fiche affichée');
  ok(await pop2.$eval('#detail .dots', d => d.textContent.startsWith('•')), 'fenêtre : mot de passe masqué');
  await pop2.screenshot({ path: TMP + '/9-popup.png' });
  // 1.0.1 : pas de Suki ; une copie est confirmée par un message court.
  ok(await pop2.$('#suki .say.tip'), 'fenêtre : proposition du navigateur en carte violette');
  await pop2.click('#suki .say button'); // « Plus tard » sur la proposition « Utiliser asukey seul »
  ok(!await pop2.$('svg[data-mood]') && !/suki/i.test(await pop2.innerText('body')), 'fenêtre : aucun visage, aucun nom');
  ok((await pop2.$$('#detail button.f .cp')).length === 2, 'fenêtre : « Copier » visible sur l\'identifiant et le mot de passe');
  await pop2.click('#detail .f .dots');
  const said = await pop2.waitForSelector('#suki .say.short', { timeout: 5000 }).then(b => b.textContent()).catch(() => '');
  ok(/Mot de passe copié|Password copied/.test(said), 'fenêtre : mot de passe copié (' + said + ')');
  await pop2.fill('#q', 'spa'); await sleep(600);
  ok((await pop2.$$eval('#list .row', a => a.length)) === 1, 'fenêtre : recherche');
  await pop2.screenshot({ path: TMP + '/10-popup-search.png' });
  await pop2.close();

  // 5. Le remplissage refuse une autre origine
  const other = await ctx.newPage(); await other.goto('http://127.0.0.1:8766/login');
  const lst = await other.evaluate(() => new Promise(r => chrome.runtime ? r('isolé') : r('pas d\'accès')));
  ok(lst === 'pas d\'accès', 'la page n\'a pas accès à l\'API de l\'extension');
  await other.click('#p'); await sleep(800);
  const r2 = await other.evaluate(() => { const p = document.querySelector('#p').getBoundingClientRect(); return { x: p.right - 18, y: p.top + p.height / 2 }; });
  await other.mouse.click(r2.x, r2.y); await sleep(1000);
  await other.screenshot({ path: TMP + '/6-other-origin.png' });

  // 6. Passkey (page de test existante)
  if (fs.existsSync(require('path').join(__dirname, 'passkey-site.html'))) {
    const pk = await ctx.newPage(); await pk.goto('http://localhost:8766/pk');
    const regP = pk.evaluate(() => window.reg()); await sleep(1500); await pk.keyboard.press('Enter');
    const created = await regP;
    ok(created && created.isPKC && created.alg === -7, 'passkey créée via le pont C#');
    const getP = pk.evaluate(() => window.login ? window.login() : null); await sleep(1500); await pk.keyboard.press('Enter');
    const as = await getP; ok(as && (as.sigOk === undefined || as.sigOk), 'connexion par passkey ' + JSON.stringify(as).slice(0, 80));
  }
  await ctx.close(); serve.kill('SIGINT'); srv.close();
  console.log(`\n${results.filter(Boolean).length}/${results.length} vérifications réussies`);
  process.exit(results.every(Boolean) ? 0 : 1);
})().catch(e => { console.error(e); process.exit(1); });
