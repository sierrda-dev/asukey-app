// 0.0.6 : remplissage des cartes et identités, génération de nom d'utilisateur, identifiant sur deux pages.
const { chromium } = require('playwright-core');
const http = require('http'), fs = require('fs'), path = require('path'), os = require('os'), { spawn } = require('child_process');
const TMP = path.join(os.tmpdir(), 'coffre-e2e-forms');
const { clickPanel } = require('./shadow');
const sleep = ms => new Promise(r => setTimeout(r, ms));
const results = []; const ok = (c, m) => { results.push(c); console.log((c ? 'ok   ' : 'ÉCHEC ') + m); };
const PW = 'Tortue-Volcan-Phare-Mistral-42';
const PAGES = {
  '/pay': `<form><input id=nom autocomplete=cc-name placeholder="Titulaire"><input id=num autocomplete=cc-number><input id=exp autocomplete=cc-exp placeholder="MM/AA"><input id=cvc autocomplete=cc-csc></form>`,
  '/ship': `<form><input id=fn autocomplete=given-name><input id=ln autocomplete=family-name><input id=em type=email autocomplete=email><input id=ad autocomplete=address-line1><input id=cp autocomplete=postal-code><input id=vi autocomplete=address-level2></form>`,
  '/signup': `<form><input id=u name=username autocomplete=username><input id=p type=password autocomplete=new-password></form>`,
  '/step1': `<form action=/step2><input id=u name=username autocomplete=username><button id=go>Suivant</button></form>`,
  '/sso': `<h1>Connexion</h1><a id=g href=/done class=btn><img alt=""> Continuer avec Google</a>`,
  '/done': `<h1>Bienvenue</h1>`,
  '/step2': `<form><input id=p type=password autocomplete=current-password></form>`,
};
(async () => {
  const srv = http.createServer((q, s) => { s.writeHead(200, { 'content-type': 'text/html; charset=utf-8' }); s.end('<!doctype html><meta charset=utf-8><body style="font-family:sans-serif;padding:40px">' + (PAGES[q.url.split('?')[0]] || '') + '<style>input{display:block;width:320px;height:32px;margin:10px 0}</style>'); }).listen(8767);
  const HOME = path.join(TMP, 'home'); fs.rmSync(TMP, { recursive: true, force: true }); fs.mkdirSync(HOME, { recursive: true });
  const CLI = [process.env.COFFRE_CLI || path.resolve(__dirname, '../../tests/Asukey.TestHost/bin/Debug/net10.0/asukey-test.dll')];
  const env = { ...process.env, HOME, DOTNET_NOLOGO: '1', COFFRE_BRIDGE_PORT: '47920' };
  const run = args => new Promise(res => { const p = spawn('dotnet', [...CLI, ...args, '--vault', HOME + '/t.vault', '--password-stdin'], { env }); let o = ''; p.stdout.on('data', d => o += d); p.stderr.on('data', d => o += d); p.on('close', c => res([c, o])); p.stdin.end(PW + '\n'); });
  await run(['init', '--first-name', 'Erc']);
  await run(['add', 'card', 'Visa perso', '--field', 'holder=ERC MARTIN', '--field', 'number=4111111111111111', '--field', 'expiry=3/29', '--field', 'cvc=123']);
  await run(['add', 'identity', 'Moi', '--field', 'firstName=Erc', '--field', 'lastName=Martin', '--field', 'email=erc@exemple.fr', '--field', 'address=12 rue des Lilas\n45000 Orléans\nFrance']);
  await run(['add', 'login', 'Exemple', '--field', 'username=erc2', '--field', 'password=Deux-Pages-9', '--field', 'url=http://localhost:8767']);
  const serve = spawn('dotnet', [...CLI, 'serve', '--no-ssh', '--vault', HOME + '/t.vault', '--password-stdin'], { env });
  serve.stdin.end(PW + '\n'); let out = ''; serve.stdout.on('data', d => out += d); serve.stderr.on('data', d => out += d);
  for (let i = 0; i < 100 && !/association : (\w{4}-\w{4})/.test(out); i++) await sleep(100);
  const code = /association : (\w{4}-\w{4})/.exec(out)[1];
  const EXT = path.resolve(__dirname, '../../extension');
  const ctx = await chromium.launchPersistentContext(path.join(TMP, 'chrome'), { executablePath: process.env.CHROME || '/usr/bin/google-chrome', headless: false,
    args: ['--no-sandbox', '--no-proxy-server', `--disable-extensions-except=${EXT}`, `--load-extension=${EXT}`, '--disable-features=DisableLoadExtensionCommandLineSwitch'] });
  const sw = ctx.serviceWorkers()[0] || await ctx.waitForEvent('serviceworker');
  const pop = await ctx.newPage(); await pop.goto(`chrome-extension://${sw.url().split('/')[2]}/popup.html`);
  await pop.click('.gate .link'); await pop.waitForSelector('.gate .codebox input'); /* 0.4.0 : code caché sous « J'ai un code d'association » */ await pop.fill('.gate .codebox input', code); await pop.click('.gate .codebox .btn'); await sleep(1200); await pop.close();
  const page = await ctx.newPage();
  const clickBadge = async sel => { await page.click(sel); await sleep(700); const r = await page.evaluate(s => { const p = document.querySelector(s).getBoundingClientRect(); return { x: p.right - 18, y: p.top + p.height / 2 }; }, sel); await page.mouse.click(r.x, r.y); await sleep(900); };
  // 0.4.0 : au clavier (liste sous le champ, ou fenêtre dont le premier élément a déjà le focus).
  const firstChoice = async () => { await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter'); await sleep(1000); };
  const val = s => page.evaluate(x => document.querySelector(x).value, s);

  await page.goto('http://localhost:8767/pay'); await clickBadge('#num'); await page.screenshot({ path: path.join(TMP, 'card-menu.png') }); await firstChoice();
  ok(await val('#num') === '4111111111111111' && await val('#exp') === '03/29' && await val('#cvc') === '123' && await val('#nom') === 'ERC MARTIN', 'carte remplie : ' + [await val('#nom'), await val('#exp')].join(' '));

  await page.goto('http://localhost:8767/ship'); await clickBadge('#fn'); await firstChoice();
  ok(await val('#fn') === 'Erc' && await val('#ln') === 'Martin' && await val('#em') === 'erc@exemple.fr' && await val('#ad') === '12 rue des Lilas' && await val('#cp') === '45000' && await val('#vi') === 'Orléans', 'identité et adresse remplies : ' + [await val('#ad'), await val('#cp'), await val('#vi')].join(', '));

  await page.goto('http://127.0.0.1:8767/signup'); await clickBadge('#u'); await page.screenshot({ path: path.join(TMP, 'signup.png') });
  await firstChoice(); // 0.4.0 : « Générer un nom d'utilisateur » dans la liste sous le champ
  ok(/^[a-zà-ÿ]+-[a-zà-ÿ]+\d{2}$/.test(await val('#u')), 'nom d\'utilisateur généré : ' + await val('#u'));

  await page.goto('http://localhost:8767/step1'); await clickBadge('#u'); await firstChoice();
  ok(await val('#u') === 'erc2', 'page 1 : nom d\'utilisateur rempli');
  await page.click('#go'); await page.waitForURL('**/step2*'); await page.click('#p'); await sleep(1500);
  await page.screenshot({ path: path.join(TMP, 'step2.png') });
  await page.mouse.click(page.viewportSize().width - 16 - 60, 16 + 16 + 26 + 8 + 50); await sleep(1000);
  ok(await val('#p') === 'Deux-Pages-9', 'page 2 : mot de passe proposé et rempli');

  // « Continuer avec Google » (0.2.0) : au retour sur le site, la bulle propose d'enregistrer le compte.
  await page.goto('http://127.0.0.1:8767/sso'); await page.click('#g'); await page.waitForURL('**/done');
  await page.waitForSelector('asukey-panel', { timeout: 8000 }).catch(() => {}); await sleep(400);
  await page.screenshot({ path: path.join(TMP, 'sso.png') });
  ok(await page.evaluate(() => !!document.querySelector('asukey-panel')), 'bulle « se connecte avec Google » au retour sur le site');
  await clickPanel(page); await sleep(1500);
  const [, via] = await run(['get', '127.0.0.1', '--field', 'signin']);
  ok(via.trim() === 'Google', 'compte enregistré avec « Se connecte avec Google » : ' + via.trim());

  // Menu contextuel et raccourci clavier (0.2.1) : simulés depuis le service worker, comme le ferait le navigateur.
  const send = (action, from) => sw.evaluate(async ([action, from]) => {
    const [tab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
    await chrome.tabs.sendMessage(tab.id, { coffre: 'action', action, from }, from === 'context' ? { frameId: 0 } : undefined).catch(() => {});
  }, [action, from]);
  await page.goto('http://127.0.0.1:8767/signup'); await page.bringToFront();
  await page.click('#p', { button: 'right' }); await page.keyboard.press('Escape');
  await send('generate', 'context'); await sleep(1500);
  ok((await val('#p')).length >= 16, 'menu contextuel « Générer un mot de passe » : champ rempli');
  await page.goto('http://localhost:8767/step2'); await page.bringToFront(); await page.focus('#p');
  await send('menu', 'key'); await page.waitForSelector('asukey-menu, asukey-panel', { timeout: 6000 }).catch(() => {}); await sleep(400);
  await page.screenshot({ path: path.join(TMP, 'shortcut.png') });
  ok(await page.evaluate(() => !!document.querySelector('asukey-menu, asukey-panel')), 'raccourci Ctrl+Maj+L : liste de remplissage ouverte'); // 0.4.0 : liste sous le champ

  await ctx.close(); serve.kill('SIGINT'); srv.close();
  console.log(`\n${results.filter(Boolean).length}/${results.length} vérifications réussies`);
  process.exit(results.every(Boolean) ? 0 : 1);
})().catch(e => { console.error(e); process.exit(1); });
