// The panel and the settings page load English and the active language only (i18n.js); another language is fetched
// when it is picked, and the page switches to it once its pack is in.
const { test, expect } = require('@playwright/test');
const fs = require('fs');
const path = require('path');

const WWW = path.join(__dirname, '..', '..', 'android', 'app', 'src', 'main', 'assets', 'www');

/** The strings of one language pack, read the way check-release.py reads it. */
function packStrings(code) {
  const text = fs.readFileSync(path.join(WWW, `locale-${code}.js`), 'utf8');
  const start = text.indexOf('{', text.indexOf('{', text.indexOf('Object.assign')) + 1);
  return JSON.parse(text.slice(start, text.lastIndexOf('}') + 1))[code].strings;
}

function recordPacks(page) {
  const packs = [];
  page.on('request', (r) => {
    const m = /\/locale-([\w-]+)\.js(?:$|\?)/.exec(r.url());
    if (m) packs.push(m[1]);
  });
  return packs;
}

async function panelIn(page, language) {
  await page.goto('/panel/');
  await page.evaluate((language) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      display: { language },
      pages: [{ id: 'one', title: 'One', widgets: [] }],
    }));
  }, language);
}

test('the panel loads only English and the saved language at start-up', async ({ page }) => {
  await panelIn(page, 'de');
  await page.reload(); // the first start saves the language; this one starts in it
  const packs = recordPacks(page);
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('lang', 'de');
  await expect.poll(() => page.evaluate(() => window.PhoneBoxI18n.getLang())).toBe('de');
  expect([...new Set(packs)].sort()).toEqual(['de', 'en']);
  expect(await page.evaluate(() => Object.keys(window.PhoneBoxI18n.STRINGS).sort())).toEqual(['de', 'en']);
});

test('a language that is not loaded yet is fetched, and the page switches once it is in', async ({ page }) => {
  await panelIn(page, 'en');
  await page.reload();
  const packs = recordPacks(page);
  const result = await page.evaluate(async () => {
    const I = window.PhoneBoxI18n;
    const arrived = new Promise((resolve) => window.addEventListener(I.LOADED_EVENT, (e) => resolve(e.detail.lang), { once: true }));
    const changed = I.setLang('ko');
    const before = I.getLang();
    const lang = await arrived;
    return { changed, before, lang, after: I.setLang('ko'), now: I.getLang(), text: I.t('s.cancel') };
  });
  expect(result.changed).toBe(false); // the old language stays until the pack is in
  expect(result.before).toBe('en');
  expect(result.lang).toBe('ko');
  expect(result.after).toBe(true);
  expect(result.now).toBe('ko');
  expect(result.text).toBe(packStrings('ko')['s.cancel']);
  expect(packs).toEqual(['ko']);
});

test('a pack that cannot be loaded falls back to English instead of blocking the switch', async ({ page }) => {
  await panelIn(page, 'en');
  await page.reload();
  await page.route('**/locale-th.js', (route) => route.abort());
  const result = await page.evaluate(async () => {
    const I = window.PhoneBoxI18n;
    const arrived = new Promise((resolve) => window.addEventListener(I.LOADED_EVENT, (e) => resolve(e.detail.lang), { once: true }));
    I.setLang('th');
    const lang = await arrived;
    I.setLang('th');
    return { lang, now: I.getLang(), dir: document.documentElement.lang, text: I.t('s.cancel') };
  });
  expect(result).toEqual({ lang: 'th', now: 'th', dir: 'th', text: packStrings('en')['s.cancel'] });
});

test('load() brings in every language for comparisons', async ({ page }) => {
  await panelIn(page, 'en');
  await page.reload();
  const codes = await page.evaluate(async () => {
    const I = window.PhoneBoxI18n;
    await I.load();
    return { strings: Object.keys(I.STRINGS).length, languages: I.LANGUAGES.length };
  });
  expect(codes.strings).toBe(codes.languages);
});

test('the settings page fetches a language picked in the selector and translates every section', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(async () => {
    localStorage.clear();
    const config = await (await fetch('/api/settings')).json();
    config.display.language = 'en';
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  });
  await page.goto('/settings/#general');
  await expect(page.locator('#langSel')).toHaveValue('en');
  const packs = recordPacks(page);
  await page.locator('#displayLangSel').selectOption('ja');
  const ja = packStrings('ja');
  await expect(page.locator('#modalClose')).toHaveText(ja['s.cancel']);
  await expect(page.locator('html')).toHaveAttribute('lang', 'ja');
  await expect(page.locator('#langSel')).toHaveValue('ja');
  expect(packs).toContain('ja');
});
