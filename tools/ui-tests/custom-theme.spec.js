// The "custom" theme (Settings › Display): the colours are picked on the settings page, saved under
// display.customTheme, and the panel paints itself with them. Picking another theme hides the colour pickers and the
// panel goes back to that theme's own colours.
const { test, expect } = require('@playwright/test');

const custom = { bg: '#f4f1e8', card: '#000000', cardOpacity: 10, text: '#1d1b16', muted: '#6b6457', line: '#c9c2b2' };

async function seed(page, cfg, where) {
  await page.goto('/panel/style.css');
  await page.evaluate((c) => localStorage.setItem('pb-demo-config', JSON.stringify(c)), cfg);
  await page.goto(where);
}

test('the colour pickers show only for the custom theme, and the picked colours are saved', async ({ page }) => {
  await seed(page, { display: { language: 'en', theme: 'default' }, pages: [] }, '/settings/#general');
  const row = page.locator('#customThemeRow');
  await expect(row).toBeHidden();

  await page.locator('[data-bind="display.theme"]').selectOption('custom');
  await expect(row).toBeVisible();
  // it starts from the default theme's colours, so picking it alone changes nothing on the panel
  await expect(page.locator('[data-bind="display.customTheme.bg"]')).toHaveValue('#06080b');

  await page.locator('[data-bind="display.customTheme.bg"]').fill('#f4f1e8');
  await page.locator('[data-bind="display.customTheme.cardOpacity"]').fill('20');
  await page.evaluate(() => {
    const original = window.fetch;
    window.__savedBodies = [];
    window.fetch = (url, options) => {
      if (String(url).includes('/api/settings') && options?.method === 'PUT') window.__savedBodies.push(options.body);
      return original(url, options);
    };
  });
  await page.locator('#save').click();
  await expect(page.locator('#toast')).toHaveText(/^Saved/);
  const saved = JSON.parse((await page.evaluate(() => window.__savedBodies))[0]);
  expect(saved.display.theme).toBe('custom');
  expect(saved.display.customTheme).toMatchObject({ bg: '#f4f1e8', cardOpacity: 20, text: '#eef2f6' });

  await page.locator('[data-bind="display.theme"]').selectOption('graphite');
  await expect(row).toBeHidden();
});

test('the panel paints itself with the custom colours, and a built-in theme takes them away again', async ({ page }) => {
  await seed(page, { display: { language: 'en', theme: 'custom', customTheme: custom } }, '/panel/');
  const body = page.locator('body');
  await expect(body).toHaveAttribute('data-theme', 'custom');
  await expect(body).toHaveCSS('background-color', 'rgb(244, 241, 232)');
  await expect(body).toHaveCSS('color', 'rgb(29, 27, 22)');
  const vars = () => page.evaluate(() => {
    const s = getComputedStyle(document.body);
    return { card: s.getPropertyValue('--card').trim(), scheme: s.colorScheme };
  });
  expect(await vars()).toEqual({ card: 'rgba(0, 0, 0, 0.1)', scheme: 'light' }); // a light background: light controls

  await page.evaluate(() => {
    const c = JSON.parse(localStorage.getItem('pb-demo-config'));
    c.display.theme = 'default';
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
  });
  await page.reload();
  await expect(body).toHaveAttribute('data-theme', 'default');
  await expect(body).toHaveCSS('background-color', 'rgb(7, 9, 12)'); // the default theme's background (#07090c, this fork's look)
});
