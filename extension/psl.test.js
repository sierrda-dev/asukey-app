// asukey — tests de la liste des suffixes publics de l'extension (0.1.6.1).
// node extension/psl.test.js : mêmes cas que le cœur (tests/Asukey.Tests/Vectors/psl.json), plus la règle « même site ».
'use strict';
const assert = require('node:assert');
const path = require('node:path');
const url = require('node:url');
require('./psl.js');
const PSL = globalThis.AsukeyPSL;

const { cases } = require(path.join(__dirname, '..', 'tests', 'Asukey.Tests', 'Vectors', 'psl.json'));
let n = 0;
for (const [host, expected] of cases) {
  if (host === null) continue;
  // Le navigateur donne toujours l'hôte en ASCII (URL.hostname) : on fait de même.
  const ascii = /^[\x00-\x7f]*$/.test(host) ? host : url.domainToASCII(host);
  if (!ascii) continue;
  const want = expected === null ? null : (/^[\x00-\x7f]*$/.test(expected) ? expected.toLowerCase() : url.domainToASCII(expected));
  assert.strictEqual(PSL.registrable(ascii), want, `domaine enregistrable de « ${host} »`);
  n++;
}
assert.ok(n > 80, 'assez de cas');
assert.ok(PSL.size > 9000, 'liste complète');

// Règle « même site » utilisée par background.js (connexion en deux pages, enregistrement).
assert.ok(PSL.sameSite('login.exemple.co.uk', 'www.exemple.co.uk'), 'même site en .co.uk');
assert.ok(!PSL.sameSite('a.co.uk', 'b.co.uk'), 'deux sites .co.uk différents');
assert.ok(!PSL.sameSite('tortues.myshopify.com', 'pirate.myshopify.com'), 'deux boutiques Shopify');
assert.ok(!PSL.sameSite('moi.github.io', 'autre.github.io'), 'deux pages GitHub');
assert.ok(PSL.sameSite('accounts.google.com', 'google.com'), 'sous-domaine');
assert.ok(PSL.sameSite('localhost', 'localhost') && !PSL.sameSite('localhost', '127.0.0.1'), 'adresses locales');
assert.ok(!PSL.sameSite('', ''), 'vide');
console.log(`psl.test.js : ok (${n} cas)`);
