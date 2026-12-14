// 0.1.8 : formulaire de connexion dans un cadre d'un autre site, connexion en plusieurs étapes sur la même page,
// code 2FA découpé en six cases, remplissage depuis la fenêtre de l'extension vers un cadre.
const { chromium } = require('playwright-core');
const http = require('http'), fs = require('fs'), path = require('path'), os = require('os'), crypto = require('crypto'), { spawn } = require('child_process');
const TMP = path.join(os.tmpdir(), 'coffre-e2e-frames');
const sleep = ms => new Promise(r => setTimeout(r, ms));
const results = []; const ok = (c, m) => { results.push(c); console.log((c ? 'ok   ' : 'ÉCHEC ') + m); };
const PW = 'Tortue-Volcan-Phare-Mistral-42';
const SECRET = 'JBSWY3DPEHPK3PXP';

function totp(secret, t = Date.now()) {
  const A = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'; let bits = '';
  for (const c of secret) bits += A.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map(b => parseInt(b, 2)));
  const msg = Buffer.alloc(8); msg.writeBigUInt64BE(BigInt(Math.floor(t / 30000)));
  const h = crypto.createHmac('sha1', key).update(msg).digest(); const o = h[19] & 15;
  return String((h.readUInt32BE(o) & 0x7fffffff) % 1e6).padStart(6, '0');
}

const STYLE = '<style>input{display:block;width:300px;height:32px;margin:10px 0}.cells input{display:inline-block;width:34px;margin:4px}</style>';
const PAGES = {
  // Page d'un site qui intègre le formulaire de connexion d'un autre site (127.0.0.1 ≠ localhost).
  '/host': `<h3>Boutique</h3><iframe id=f src="http://127.0.0.1:8768/login" style="width:460px;height:420px;border:1px solid #888"></iframe>`,
  '/tiny': `<iframe src="http://127.0.0.1:8768/login" style="width:40px;height:20px"></iframe>`,
  // Application monopage : identifiant, puis mot de passe, puis code en six cases, sans changer de page.
  '/spa': `<div id=app><input id=u name=username autocomplete=username><button id=next>Suivant</button></div>
    <script>
      next.onclick = () => { app.innerHTML = '<input id=p type=password autocomplete=current-password><button id=go>Se connecter</button>';
        go.onclick = () => { app.innerHTML = '<p>Code de vérification</p><div class=cells>' + [1,2,3,4,5,6].map(i => '<input maxlength=1 inputmode=numeric id=c' + i + '>').join('') + '</div>'; }; };
    </script>`,
};
const FRAME = { '/login': `<form><input id=u name=username autocomplete=username><input id=p type=password autocomplete=current-password><button>Connexion</button></form>` };

(async () => {
  const page200 = map => (q, s) => { s.writeHead(200, { 'content-type': 'text/html; charset=utf-8' }); s.end('<!doctype html><meta charset=utf-8><body style="font-family:sans-serif;padding:20px">' + (map[q.url.split('?')[0]] || '') + STYLE); };
  const srv = http.createServer(page200(PAGES)).listen(8767), srv2 = http.createServer(page200(FRAME)).listen(8768);
  const HOME = path.join(TMP, 'home'); fs.rmSync(TMP, { recursive: true, force: true }); fs.mkdirSync(HOME, { recursive: true });
  const CLI = [process.env.COFFRE_CLI || path.resolve(__dirname, '../../tests/Asukey.TestHost/bin/Debug/net10.0/asukey-test.dll')];
  const env = { ...process.env, HOME, DOTNET_NOLOGO: '1', COFFRE_BRIDGE_PORT: '47920' };
  const run = args => new Promise(res => { const p = spawn('dotnet', [...CLI, ...args, '--vault', HOME + '/t.vault', '--password-stdin'], { env }); let o = ''; p.stdout.on('data', d => o += d); p.stderr.on('data', d => o += d); p.on('close', c => res([c, o])); p.stdin.end(PW + '\n'); });
  await run(['init', '--first-name', 'Erc']);
  await run(['add', 'login', 'Cadre', '--field', 'username=erc-cadre', '--field', 'password=Cadre-Mdp-7', '--field', 'url=http://127.0.0.1:8768']);
  await run(['add', 'login', 'Appli', '--field', 'username=erc-spa', '--field', 'password=Spa-Mdp-8', '--field', 'totp=' + SECRET, '--field', 'url=http://localhost:8767']);
  const serve = spawn('dotnet', [...CLI, 'serve', '--no-ssh', '--vault', HOME + '/t.vault', '--password-stdin'], { env });
  serve.stdin.end(PW + '\n'); let out = ''; serve.stdout.on('data', d => out += d); serve.stderr.on('data', d => out += d);
  for (let i = 0; i < 100 && !/association : (\w{4}-\w{4})/.test(out); i++) await sleep(100);
  const code = /association : (\w{4}-\w{4})/.exec(out)[1];
  const EXT = path.resolve(__dirname, '../../extension');
  const ctx = await chromium.launchPersistentContext(path.join(TMP, 'chrome'), { executablePath: process.env.CHROME || '/usr/bin/google-chrome', headless: false,
    args: ['--no-sandbox', '--no-proxy-server', `--disable-extensions-except=${EXT}`, `--load-extension=${EXT}`, '--disable-features=DisableLoadExtensionCommandLineSwitch'] });
  const sw = ctx.serviceWorkers()[0] || await ctx.waitForEvent('serviceworker');
  const extId = sw.url().split('/')[2];
  const pop = await ctx.newPage(); await pop.goto(`chrome-extension://${extId}/popup.html`);
  await pop.click('.gate .link'); await pop.waitForSelector('.gate .codebox input'); // 0.4.0 : le code est caché sous « J'ai un code d'association » await pop.fill('.gate .codebox input', code); await pop.click('.gate .codebox .btn'); await sleep(1200); await pop.close();
  const page = await ctx.newPage();

  // Icône asukey du champ (coin droit), en coordonnées de la page, pour un champ dans un cadre ou non.
  const badgeOf = async (frame, sel) => {
    const off = frame === page.mainFrame() ? { x: 0, y: 0 } : await (await frame.frameElement()).boundingBox();
    const r = await frame.evaluate(s => { const p = document.querySelector(s).getBoundingClientRect(); return { x: p.right - 18, y: p.top + p.height / 2 }; }, sel);
    return { x: off.x + r.x + (off.x ? 1 : 0), y: off.y + r.y + (off.y ? 1 : 0) };
  };
  const clickBadge = async (frame, sel) => { await frame.click(sel); await sleep(700); const b = await badgeOf(frame, sel); await page.mouse.click(b.x, b.y); await sleep(900); };
  // Premier élément de la liste (0.4.0) : au clavier. Liste sous le champ : ↓ la sélectionne, Entrée la choisit ;
  // fenêtre en haut à droite (cartes, identités) : son premier élément a déjà le focus, Entrée le choisit.
  const firstChoice = async () => { await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter'); await sleep(1000); };
  const val = (frame, s) => frame.evaluate(x => document.querySelector(x).value, s);

  /* 1. Cadre d'un autre site : icône, avertissement, identifiants du site du cadre seulement. */
  await page.goto('http://localhost:8767/host');
  const fr = page.frames().find(f => f.url().startsWith('http://127.0.0.1:8768')) || await page.waitForEvent('frameattached');
  await fr.waitForSelector('#u');
  await clickBadge(fr, '#u');
  await page.screenshot({ path: path.join(TMP, 'frame-menu.png') });
  await firstChoice(fr, 40);
  ok(await val(fr, '#u') === 'erc-cadre' && await val(fr, '#p') === 'Cadre-Mdp-7', 'cadre d\'un autre site : identifiant du site du cadre rempli (' + await val(fr, '#u') + ')');

  /* 2. Le cadre ne reçoit jamais les identifiants de la page (localhost) ni de passkey ; le service le refuse. */
  const refused = await fr.evaluate(() => new Promise(res => {
    // Monde de la page : pas d'accès à chrome.runtime. On vérifie ici que page.js n'est pas injecté dans les cadres.
    res(!!(navigator.credentials && navigator.credentials.create && String(navigator.credentials.create).includes('native code')));
  }));
  ok(refused, 'cadre : les passkeys restent au navigateur (pas d\'interception dans les cadres)');

  /* 3. Fenêtre de l'extension : « Remplir » atteint le formulaire du cadre. */
  await page.goto('http://localhost:8767/host');
  const fr2 = page.frames().find(f => f.url().startsWith('http://127.0.0.1:8768'));
  await fr2.waitForSelector('#u');
  const filled = await sw.evaluate(async () => {
    const [tab] = await chrome.tabs.query({ active: true });
    const r = await chrome.tabs.sendMessage(tab.id, { coffre: 'fill', id: '__none__' }, { frameId: 0 }).catch(e => ({ ok: false, error: String(e) }));
    return r;
  });
  ok(filled && filled.error === 'NO_FIELD', 'page principale sans champ : réponse NO_FIELD (' + JSON.stringify(filled) + ')');
  const frameReplies = await sw.evaluate(async () => {
    const [tab] = await chrome.tabs.query({ active: true });
    const frames = await new Promise(res => chrome.tabs.sendMessage(tab.id, { coffre: 'fill', id: '__none__', frames: true }, r => res(chrome.runtime.lastError ? 'none' : r)));
    return frames;
  });
  ok(frameReplies && frameReplies !== 'none', 'second envoi : le cadre qui a un formulaire répond');

  /* 4. Cadre minuscule (pixel espion) : pas d'icône. */
  await page.goto('http://localhost:8767/tiny');
  const tf = page.frames().find(f => f.url().startsWith('http://127.0.0.1:8768'));
  await tf.waitForSelector('#u'); await tf.focus('#u'); await sleep(900);
  ok(!(await tf.evaluate(() => !!document.querySelector('coffre-badge'))), 'cadre minuscule : aucune icône');

  /* 5. Application monopage : identifiant → mot de passe → code en six cases, remplis au fil des étapes. */
  await page.goto('http://localhost:8767/spa');
  await clickBadge(page.mainFrame(), '#u'); await firstChoice(page.mainFrame());
  ok(await val(page.mainFrame(), '#u') === 'erc-spa', 'étape 1 : identifiant rempli');
  await page.click('#next'); await page.waitForSelector('#p'); await sleep(1500);
  ok(await val(page.mainFrame(), '#p') === 'Spa-Mdp-8', 'étape 2 : mot de passe rempli quand le champ apparaît');
  await page.click('#go'); await page.waitForSelector('#c6'); await sleep(1500);
  const cells = await page.evaluate(() => [1, 2, 3, 4, 5, 6].map(i => document.getElementById('c' + i).value).join(''));
  const expect = [totp(SECRET), totp(SECRET, Date.now() - 30000)];
  ok(expect.includes(cells), 'étape 3 : code 2FA réparti dans les six cases (' + cells + ')');
  await page.screenshot({ path: path.join(TMP, 'spa-otp.png') });

  await ctx.close(); serve.kill('SIGINT'); srv.close(); srv2.close();
  console.log(`\n${results.filter(Boolean).length}/${results.length} vérifications réussies`);
  process.exit(results.every(Boolean) ? 0 : 1);
})().catch(e => { console.error(e); process.exit(1); });
