const { test, expect } = require('@playwright/test');

// This fork's gaming widgets against the web demo (tools/pages/demo.js answers /api/games, /gamemode, /pinghosts and
// /frames with made-up data, and like the agent only for a widget on an enabled page).
const config = (widgets) => ({ night: { enabled: false }, shortcuts: [], pages: [{ id: 'test', title: 'Test', enabled: true, widgets }] });

async function open(page, widgets) {
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, config(widgets));
  await page.reload();
}

const watch = (page) => { const errors = []; page.on('pageerror', (e) => errors.push(String(e))); return errors; };
const toast = (page, text) => page.locator('#toast').filter({ hasText: text });

test('the game launcher shows the games of the chosen stores and starts one only when allowed', async ({ page }) => {
  const errors = watch(page);
  await open(page, [{ id: 'gl', type: 'game-launcher', x: 0, y: 0, w: 12, h: 6, options: { confirm: false } }]);
  const tiles = page.locator('.w-game-launcher .sl-tile');
  await expect(tiles.filter({ hasText: 'Rocket League' })).toHaveCount(1);
  await expect(tiles.filter({ hasText: 'VALORANT' }).locator('.sl-status')).toHaveText('Riot');
  await expect(tiles.filter({ hasText: 'Harbor Lights' })).toHaveClass(/running/);
  await expect(tiles.filter({ hasText: 'Starfall Tactics' }).locator('.sl-cover')).toHaveClass(/has-art/); // the Steam cover
  await tiles.filter({ hasText: 'Starfall Tactics' }).click();
  await expect(toast(page, 'Starting games is off in this widget')).toBeVisible();
  expect(errors).toEqual([]);

  await open(page, [{ id: 'gl', type: 'game-launcher', x: 0, y: 0, w: 12, h: 6, options: { allowLaunch: true, stores: ['epic'] } }]);
  await expect(tiles).toHaveCount(1);
  await tiles.first().click();
  await expect(tiles.first().locator('.sl-status')).toHaveText('Tap again to start'); // "ask first" is on by default
  await tiles.first().click();
  await expect(toast(page, 'Starting Rocket League…')).toBeVisible();
});

test('game mode switches only with the widget permission, and says what it closed', async ({ page }) => {
  const errors = watch(page);
  await open(page, [{ id: 'gm', type: 'game-mode', x: 0, y: 0, w: 4, h: 3, options: {} }]);
  const btn = page.locator('.w-game-mode .gm-btn');
  await expect(btn.locator('.gm-state')).toHaveText('OFF');
  await expect(page.locator('.w-game-mode .gm-detail')).toHaveText('Switching from the phone is off in this widget');
  await btn.click();
  await expect(toast(page, 'Switching from the phone is off in this widget')).toBeVisible();

  await open(page, [{ id: 'gm', type: 'game-mode', x: 0, y: 0, w: 4, h: 3, options: { allowControl: true } }]);
  await expect(btn.locator('.gm-state')).toHaveText('OFF');
  await btn.click();
  await expect(btn.locator('.gm-state')).toHaveText('ON');
  await expect(page.locator('.w-game-mode')).toHaveClass(/gm-on/);
  await expect(page.locator('.w-game-mode .gm-detail')).toContainText('Closed: Docker Desktop, ollama · High performance');
  await btn.click();
  await expect(btn.locator('.gm-state')).toHaveText('OFF');
  expect(errors).toEqual([]);
});

test('connection quality lists each server with its ping, jitter and loss', async ({ page }) => {
  const errors = watch(page);
  await open(page, [{ id: 'pm', type: 'ping-monitor', x: 0, y: 0, w: 4, h: 4, options: { hosts: ['Game=game.example.com', 'Router=192.168.0.1'] } }]);
  const rows = page.locator('.w-ping-monitor .pm-row');
  await expect(rows).toHaveCount(2);
  await expect(rows.locator('.pm-name')).toHaveText(['Game', 'Router']);
  await expect(rows.first().locator('.pm-ms')).toHaveText(/^\d+ ms$/);
  await expect(rows.first().locator('.pm-figs')).toContainText('jitter');
  await expect(rows.nth(1).locator('.pm-loss')).toHaveClass(/bad/); // the demo's second host drops a few answers
  expect(errors).toEqual([]);
});

test('game performance shows the FPS with the computer load next to it', async ({ page }) => {
  const errors = watch(page);
  await open(page, [{ id: 'gf', type: 'game-fps', x: 0, y: 0, w: 4, h: 3, options: {} }]);
  await expect(page.locator('.w-game-fps .gf-game')).toHaveText('Hades II');
  await expect(page.locator('.w-game-fps .gf-big b')).toHaveText(/^1[34]\d$/);
  await expect(page.locator('.w-game-fps .gf-figs')).toContainText('1% low 96');
  await expect(page.locator('.w-game-fps .gf-sys .chip').first()).toContainText('CPU');
  expect(errors).toEqual([]);
});

test('the gaming widgets speak the panel language', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); },
    { ...config([{ id: 'gm', type: 'game-mode', x: 0, y: 0, w: 4, h: 3, options: {} }]), display: { language: 'pt-BR' } });
  await page.reload();
  await expect(page.locator('.w-game-mode .w-title')).toHaveText('Modo jogo');
  await expect(page.locator('.w-game-mode .gm-state')).toHaveText('DESLIGADO');
});
