// Journey recording (2026-12-04). Runs the shipped libraries in a real Chromium page: a click, a chosen option and a filled
// field become typed steps with the picker's selectors; a typed value and a password are never recorded; the application
// still receives every event unchanged.
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
const require = createRequire(import.meta.url);
const { chromium } = require('C:/Users/ajaan/AppData/Roaming/npm/node_modules/playwright');

const libs = ['sanitize.js', 'page-identity.js', 'automation.js', 'picker.js', 'recorder.js']
  .map(f => readFileSync(new URL(`../lib/${f}`, import.meta.url), 'utf8')).join('\n;\n');
let browser, page;
before(async () => { browser = await chromium.launch({ headless: true }); page = await browser.newPage(); });
after(async () => { await browser?.close(); });

async function load(body) {
  await page.route('https://app.example.test/**', r => r.fulfill({ status: 200, contentType: 'text/html; charset=utf-8',
    body: `<!doctype html><html lang="nb"><head><title>Barn – M2LB</title></head><body><main>${body}</main></body></html>` }));
  await page.goto('https://app.example.test/barn/sok');
  await page.evaluate(src => { (0, eval)(src); }, libs);
  // The same wiring content.js uses: capture-phase, passive observers that record what they see.
  await page.evaluate(() => {
    window.__steps = []; window.__appEvents = 0;
    document.addEventListener('click', () => { window.__appEvents++; });
    document.addEventListener('change', () => { window.__appEvents++; });
    const record = e => { const s = BirkNextCompanion.recorder.capture(document, window, e.target, e.type, BirkNextCompanion.picker); if (s) window.__steps.push(s); };
    document.addEventListener('click', record, { capture: true, passive: true });
    document.addEventListener('change', record, { capture: true, passive: true });
  });
}
const steps = () => page.evaluate(() => window.__steps);

test('a click on a button records a Click step with the picker selector, and the page still gets the click', async () => {
  await load('<h1>Søk etter barn</h1><button type="button" data-testid="sok-knapp"><span>Søk</span></button>');
  await page.click('[data-testid=sok-knapp] span');
  const [s] = await steps();
  assert.equal(s.kind, 'Click');
  assert.deepEqual(s.element.recommended, { kind: 'TestId', value: 'sok-knapp' });
  assert.equal(await page.evaluate(() => window.__appEvents), 1, 'observation only');
});

test('a filled field is recorded as filled, never with what was typed', async () => {
  await load('<label for="q">Navn eller fødselsnummer</label><input id="q" type="search">');
  await page.fill('#q', '12345678901');
  await page.dispatchEvent('#q', 'change');
  await page.click('#q'); // a click into a text field is not a step
  const all = await steps();
  assert.deepEqual(all.map(s => s.kind), ['Fill']);
  assert.ok(!JSON.stringify(all).includes('12345678901'), 'the typed value never appears');
  assert.equal(all[0].element.label, 'Navn eller fødselsnummer');
});

test('a password field is not recorded at all', async () => {
  await load('<label for="p">Passord</label><input id="p" type="password">');
  await page.fill('#p', 'hemmelig');
  await page.dispatchEvent('#p', 'change');
  assert.deepEqual(await steps(), []);
});

test('a chosen option records its list label', async () => {
  await load('<label for="k">Kommune</label><select id="k"><option>Velg</option><option>Oslo</option></select>');
  await page.selectOption('#k', { label: 'Oslo' });
  const [s] = await steps();
  assert.equal(s.kind, 'Select');
  assert.equal(s.optionText, 'Oslo');
});

test('a reached page records its route, title and main heading', async () => {
  await load('<h1>Søk etter barn</h1>');
  const s = await page.evaluate(() => BirkNextCompanion.recorder.page(document, '/barn/sok'));
  assert.deepEqual(s, { kind: 'Page', route: '/barn/sok', title: 'Barn – M2LB', heading: 'Søk etter barn' });
});

test('a click on plain text is not a step', async () => {
  await load('<p id="t">Bare tekst</p>');
  await page.click('#t');
  assert.deepEqual(await steps(), []);
});
