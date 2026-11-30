import { API, D, PANEL_HEADERS, api, gpusOf, h, haptic, toast, tp, tpv } from '../main.js';
import { W } from '../registry.js';
import { every, sparkLine } from './helpers.js';
import { gameInitials } from './steam-library.js';

// ---------------------------------------------------------------- this fork's gaming widgets (docs/FORK.md)
// Every request names its widget ("widget=pageId/widgetId"): the agent answers with that widget's own options (stores,
// apps, power plan, hosts) and checks that widget's permission before it starts or switches anything.

const widgetQuery = (page, w) => 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);

async function post(path) {
  const r = await fetch(API + path, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
  const j = await r.json().catch(() => ({}));
  return { ok: r.ok, body: j };
}

// ---------------------------------------------------------------- Game launcher
const STORE_LABEL = { steam: 'Steam', epic: 'Epic', riot: 'Riot', custom: '' };

W['game-launcher'] = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const wq = widgetQuery(page, w);
    const canLaunch = o.allowLaunch === true;
    const confirm = o.confirm !== false;
    const limit = Math.max(1, Math.min(60, Math.round(+o.limit || 12)));
    let data = null, failed = false, armed = null, armTimer = 0, lastKey = '';
    const count = h('span', 'sl-count');
    const grid = h('div', 'sl-grid gl-grid');
    box.append(h('div', 'w-title', o.title || tp('Games'), count), grid);

    const cover = (g) => {
      const wrap = h('div', 'sl-cover' + (g.store === 'steam' ? '' : ' gl-icon'), h('span', 'sl-initials', gameInitials(g.name)));
      if (g.icon) {
        const img = h('img');
        img.alt = '';
        img.decoding = 'async';
        img.loading = 'lazy';
        img.addEventListener('load', () => wrap.classList.add('has-art'), { once: true });
        img.addEventListener('error', () => img.remove(), { once: true });
        img.src = `${API}/games/icon?${wq}&id=${encodeURIComponent(g.id)}`;
        wrap.append(img);
      }
      return wrap;
    };
    const launch = async (g) => {
      haptic();
      try {
        const r = await post(`/games/launch?${wq}&id=${encodeURIComponent(g.id)}`);
        if (r.ok) toast(tpv('Starting {game}…', { game: g.name }), 'ok');
        else if (r.body.code === 'off') toast(tp('Starting games is off in this widget'), 'err');
        else toast(tpv('{game} could not be started', { game: g.name }), 'err');
      } catch (_) { toast(tp('Not available'), 'err'); }
    };
    const disarm = () => { clearTimeout(armTimer); if (armed) { armed = null; render(true); } };
    const tile = (g) => {
      const running = data?.running === g.id, isArmed = armed === g.id;
      const status = isArmed ? tp('Tap again to start') : running ? tp('Playing') : STORE_LABEL[g.store];
      const b = h('button', 'sl-tile' + (running ? ' running' : '') + (isArmed ? ' armed' : ''), cover(g),
        h('span', 'sl-name', g.name), status ? h('span', 'sl-status', status) : null);
      b.type = 'button';
      b.title = g.name;
      b.dataset.id = g.id;
      b.addEventListener('click', () => {
        if (!canLaunch) { toast(tp('Starting games is off in this widget')); return; }
        if (running) { toast(tpv('{game} is already running', { game: g.name })); return; }
        if (!confirm || armed === g.id) { disarm(); launch(g); return; }
        haptic();
        armed = g.id;
        clearTimeout(armTimer);
        armTimer = setTimeout(disarm, 4000);
        render(true);
      });
      return b;
    };
    const render = (force = false) => {
      const games = (data?.games || []).slice(0, limit);
      const key = JSON.stringify([games, data?.running, failed, armed]);
      if (!force && key === lastKey) return;
      lastKey = key;
      count.textContent = data?.games?.length ? ' ' + data.games.length : '';
      if (!data) { grid.replaceChildren(h('div', 'empty', failed ? tp('Not available') : tp('Waiting…'))); return; }
      if (!games.length) { grid.replaceChildren(h('div', 'empty', tp('No installed games found'))); return; }
      grid.replaceChildren(...games.map(tile));
    };
    const tick = every(30_000, async () => {
      try { data = await api(`/games?${wq}`, 'GET', 15_000); failed = false; } catch (_) { failed = true; }
      render();
      return !failed;
    }, 5000);
    return { update: () => { tick(); render(); }, destroy: () => clearTimeout(armTimer) };
  },
};

// ---------------------------------------------------------------- Game mode
W['game-mode'] = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const wq = widgetQuery(page, w);
    let data = null, busy = false, failed = false;
    const state = h('div', 'gm-state'), detail = h('div', 'gm-detail');
    const btn = h('button', 'gm-btn');
    btn.type = 'button';
    box.append(h('div', 'w-title', o.title || tp('Game mode')), btn, detail);
    // the name inside the button is shown only when the widget is too short for its title
    btn.append(h('span', 'gm-name', o.title || tp('Game mode')), state);
    const render = () => {
      const on = !!data?.on;
      box.classList.toggle('gm-on', on);
      btn.disabled = busy || !data;
      state.textContent = !data ? (failed ? tp('Not available') : tp('Waiting…')) : busy ? (on ? tp('Ending…') : tp('Starting…')) : on ? tp('ON') : tp('OFF');
      if (!data) { detail.textContent = ''; return; }
      const parts = [];
      if (on && data.closed?.length) parts.push(tpv('Closed: {apps}', { apps: data.closed.join(', ') }));
      if (on && data.plan) parts.push(data.plan);
      if (on && data.since) parts.push(tpv('for {n} min', { n: Math.max(0, Math.floor((Date.now() - data.since) / 60_000)) }));
      if (!on) parts.push(data.canControl ? tp('Tap to close apps and speed up the computer') : tp('Switching from the phone is off in this widget'));
      detail.textContent = parts.join(' · ');
    };
    btn.addEventListener('click', async () => {
      if (!data || busy) return;
      if (!data.canControl) { toast(tp('Switching from the phone is off in this widget')); return; }
      haptic();
      busy = true; render();
      try {
        const r = await post(`/gamemode?${wq}&on=${data.on ? 'false' : 'true'}`);
        if (r.ok) data = r.body;
        else toast(tp('Switching from the phone is off in this widget'), 'err');
      } catch (_) { toast(tp('Not available'), 'err'); }
      busy = false; render();
    });
    const tick = every(5000, async () => {
      try { data = await api(`/gamemode?${wq}`, 'GET', 5000); failed = false; } catch (_) { failed = true; }
      render();
      return !failed;
    }, 5000);
    return { update: () => { tick(); render(); } };
  },
};

// ---------------------------------------------------------------- Connection quality
W['ping-monitor'] = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const wq = widgetQuery(page, w);
    const warn = Math.max(10, Math.min(1000, +o.warn || 80));
    let data = null, failed = false;
    const list = h('div', 'pm-list');
    box.append(h('div', 'w-title', o.title || tp('Connection')), list);
    // a good ping reads in the text colour (its graph in grey); only a slow or lost answer is coloured. Hex, not
    // var(): the graph is a canvas.
    const colour = (ms) => (ms == null || ms >= warn ? '#dc3c3d' : ms >= warn / 2 ? '#fbb315' : '#e8ecf1');
    const lineColour = (ms) => (ms == null || ms >= warn ? '#dc3c3d' : ms >= warn / 2 ? '#fbb315' : '#8b95a3');
    const fmt = (v) => (v == null ? '—' : String(Math.round(v)));
    const row = (s) => {
      const canvas = h('canvas', 'pm-spark');
      const e = h('div', 'pm-row',
        h('div', 'pm-head', h('span', 'pm-name', s.name), h('b', 'pm-ms', s.ms == null ? tp('no answer') : `${fmt(s.ms)} ms`)),
        canvas,
        h('div', 'pm-figs',
          h('span', null, tpv('avg {n}', { n: fmt(s.avg) })),
          h('span', null, tpv('jitter {n}', { n: fmt(s.jitter) })),
          h('span', 'pm-loss' + (s.loss > 0 ? ' bad' : ''), tpv('loss {n}%', { n: s.loss % 1 ? s.loss.toFixed(1) : s.loss }))));
      e.querySelector('.pm-ms').style.color = colour(s.ms);
      // a lost answer is drawn at the top of the graph, so a gap stands out
      const hist = (s.history || []).map((v) => (v == null ? Math.max(warn * 1.5, s.max || 0) : v));
      requestAnimationFrame(() => sparkLine(canvas, hist, lineColour(s.avg)));
      return e;
    };
    const render = () => {
      if (!data) { list.replaceChildren(h('div', 'empty', failed ? tp('Not available') : tp('Waiting…'))); return; }
      if (!data.hosts?.length) { list.replaceChildren(h('div', 'empty', tp('Add the servers to ping in the widget settings'))); return; }
      list.replaceChildren(...data.hosts.map(row));
    };
    const tick = every(2000, async () => {
      try { data = await api(`/pinghosts?${wq}`, 'GET', 5000); failed = false; } catch (_) { failed = true; }
      render();
      return !failed;
    }, 5000);
    return { update: () => tick() };
  },
};

// ---------------------------------------------------------------- Game performance
const FPS_STATES = {
  nopresentmon: () => tp('Install PresentMon to see the FPS (see docs/FORK.md)'),
  access: () => tp('PresentMon needs permission: add your user to "Performance Log Users" (see docs/FORK.md)'),
  failed: () => tp('PresentMon stopped; it will be tried again'),
  idle: () => tp('No game is drawing right now'),
};

W['game-fps'] = {
  needs: ['tick', 'state'],
  create(box, { page, w }) {
    const wq = widgetQuery(page, w);
    let data = null, failed = false;
    const game = h('span', 'gf-game'), big = h('div', 'gf-big'), figs = h('div', 'gf-figs');
    const canvas = h('canvas', 'gf-spark'), sys = h('div', 'chips gf-sys');
    box.append(h('div', 's-head', h('span', 's-label', 'FPS'), game), big, figs, canvas, sys);
    const fmt = (v) => (v == null ? '—' : String(Math.round(v)));
    // a smooth game reads in the text colour; only a low frame rate is coloured (amber under 60, red under 30)
    const fpsColour = (v) => (v == null ? '#8b95a3' : v >= 60 ? '#e8ecf1' : v >= 30 ? '#fbb315' : '#dc3c3d');
    const renderFrames = () => {
      if (!data) {
        big.replaceChildren(h('div', 'empty', failed ? tp('Not available') : tp('Waiting…')));
        figs.replaceChildren();
        game.textContent = '';
        return;
      }
      game.textContent = data.game || '';
      if (data.fps == null) {
        big.replaceChildren(h('div', 'empty', (FPS_STATES[data.state] || FPS_STATES.idle)()));
        figs.replaceChildren();
        return;
      }
      const n = h('b', null, fmt(data.fps));
      n.style.color = fpsColour(data.fps);
      big.replaceChildren(n, h('small', null, 'FPS'));
      figs.replaceChildren(
        h('span', null, tpv('1% low {n}', { n: fmt(data.low1) })),
        h('span', null, `${data.frameMs != null ? data.frameMs.toFixed(1) : '—'} ms`));
      requestAnimationFrame(() => sparkLine(canvas, data.history, fpsColour(data.fps)));
    };
    const renderSystem = () => {
      const pc = D.state?.pc, g = gpusOf(D.state)[0];
      const chips = [
        pc?.cpu != null ? `CPU ${Math.round(pc.cpu)}%` + (pc.cpuTemp != null ? ` · ${Math.round(pc.cpuTemp)}°C` : '') : null,
        g?.util != null ? `GPU ${Math.round(g.util)}%` + (g.temp != null ? ` · ${Math.round(g.temp)}°C` : '') : null,
      ].filter(Boolean);
      sys.replaceChildren(...chips.map((c) => h('span', 'chip', c)));
    };
    const tick = every(1000, async () => {
      try { data = await api(`/frames?${wq}`, 'GET', 3000); failed = false; } catch (_) { failed = true; }
      renderFrames();
      return !failed;
    }, 5000);
    return { update: (kind) => { if (kind === 'state') renderSystem(); else tick(); } };
  },
};
