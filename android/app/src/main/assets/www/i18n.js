// Shared i18n helpers for both the phone panel and the desktop settings editor.
//
// The translations live in one locale-<code>.js file per language next to this file. A page loads locale-en.js
// (the fallback for every missing key) with a plain <script> before this one; this file then loads only the active
// language. While the page is still being parsed that pack is written in as a parser-blocking script, so it runs
// before the page's own scripts and the first render is already translated. A language chosen later is fetched on
// demand: the old language stays on screen until the pack arrives, then the window gets a `phonebox-language`
// event and the page applies the language again (setLang now returns true).
(() => {
  'use strict';

  const LANGUAGES = Object.freeze([
    { code: 'en', name: 'English', nativeName: 'English', locale: 'en-GB' },
    { code: 'tr', name: 'Turkish', nativeName: 'Türkçe', locale: 'tr-TR' },
    { code: 'de', name: 'German', nativeName: 'Deutsch', locale: 'de-DE' },
    { code: 'fr', name: 'French', nativeName: 'Français', locale: 'fr-FR' },
    { code: 'es', name: 'Spanish', nativeName: 'Español', locale: 'es-ES' },
    { code: 'it', name: 'Italian', nativeName: 'Italiano', locale: 'it-IT' },
    { code: 'pt', name: 'Portuguese', nativeName: 'Português', locale: 'pt-PT' },
    { code: 'pt-BR', name: 'Portuguese (Brazil)', nativeName: 'Português (Brasil)', locale: 'pt-BR' },
    { code: 'nl', name: 'Dutch', nativeName: 'Nederlands', locale: 'nl-NL' },
    { code: 'pl', name: 'Polish', nativeName: 'Polski', locale: 'pl-PL' },
    { code: 'ru', name: 'Russian', nativeName: 'Русский', locale: 'ru-RU' },
    { code: 'el', name: 'Greek', nativeName: 'Ελληνικά', locale: 'el-GR' },
    { code: 'vi', name: 'Vietnamese', nativeName: 'Tiếng Việt', locale: 'vi-VN' },
    { code: 'zh', name: 'Chinese', nativeName: '中文 (简体)', locale: 'zh-CN' },
    { code: 'ja', name: 'Japanese', nativeName: '日本語', locale: 'ja-JP' },
    { code: 'ko', name: 'Korean', nativeName: '한국어', locale: 'ko-KR' },
    { code: 'id', name: 'Indonesian', nativeName: 'Bahasa Indonesia', locale: 'id-ID' },
    { code: 'th', name: 'Thai', nativeName: 'ไทย', locale: 'th-TH' },
    { code: 'uk', name: 'Ukrainian', nativeName: 'Українська', locale: 'uk-UA' },
    { code: 'hi', name: 'Hindi', nativeName: 'हिन्दी', locale: 'hi-IN' },
    { code: 'cs', name: 'Czech', nativeName: 'Čeština', locale: 'cs-CZ' },
    { code: 'ar', name: 'Arabic', nativeName: 'العربية', locale: 'ar', dir: 'rtl' },
    { code: 'zh-Hant', name: 'Traditional Chinese', nativeName: '中文（繁體）', locale: 'zh-TW' },
  ]);

  const BY_CODE = new Map(LANGUAGES.map((l) => [l.code, l]));
  const BY_CODE_LOWER = new Map(LANGUAGES.map((l) => [l.code.toLowerCase(), l.code]));

  const STRINGS = {};
  const CATALOG = {};
  const PANEL = {};
  const loaded = new Set();
  const failed = new Set();
  const pending = new Map();
  const LOADED_EVENT = 'phonebox-language';

  const self = typeof document !== 'undefined' ? document.currentScript : null;
  // locale packs sit next to this file: ../panel/ for the settings page, the page's own folder for the panel
  const BASE = self && self.src ? self.src.replace(/[^/]*$/, '') : '';

  /** Take in every pack that has run since the last call (each one adds itself to window.PhoneBoxLocaleData). */
  function drain() {
    if (typeof window === 'undefined') return;
    const data = window.PhoneBoxLocaleData;
    if (!data) return;
    delete window.PhoneBoxLocaleData;
    for (const [lang, pack] of Object.entries(data)) {
      if (!BY_CODE.has(lang) || !pack) continue;
      if (pack.strings) STRINGS[lang] = Object.assign(STRINGS[lang] || {}, pack.strings);
      if (pack.catalog) CATALOG[lang] = Object.assign(CATALOG[lang] || {}, pack.catalog);
      if (pack.panel) PANEL[lang] = Object.assign(PANEL[lang] || {}, pack.panel);
      loaded.add(lang);
    }
  }

  function packUrl(code) {
    return BASE + 'locale-' + encodeURIComponent(code) + '.js';
  }

  /** Fetch one language's pack. Resolves true once it is in, false if it could not be loaded (never rejects). */
  function loadOne(raw) {
    drain();
    const code = BY_CODE_LOWER.get(String(raw).toLowerCase());
    if (!code) return Promise.resolve(false);
    if (loaded.has(code)) return Promise.resolve(true);
    if (failed.has(code) || typeof document === 'undefined') return Promise.resolve(false);
    if (pending.has(code)) return pending.get(code);
    const done = new Promise((resolve) => {
      const s = document.createElement('script');
      s.src = packUrl(code);
      s.onload = () => {
        drain();
        pending.delete(code);
        if (!loaded.has(code)) failed.add(code);
        resolve(loaded.has(code));
      };
      s.onerror = () => {
        pending.delete(code);
        failed.add(code);
        if (typeof console !== 'undefined') console.warn('PhoneBox: could not load the ' + code + ' translations');
        resolve(false);
      };
      (document.head || document.documentElement).appendChild(s);
    });
    pending.set(code, done);
    return done;
  }

  /** Load the given languages (a code or a list; all of them when omitted). Resolves when every one has settled. */
  function load(codes) {
    const list = codes == null ? LANGUAGES.map((l) => l.code) : [].concat(codes);
    return Promise.all(list.map(loadOne)).then(() => undefined);
  }

  /** A language can be shown once its pack is in, or once it failed (its text then falls back to English). */
  function ready(code) {
    drain();
    return loaded.has(code) || failed.has(code);
  }

  let pref = 'auto';
  let active = 'en';

  try {
    const saved = localStorage.getItem('pb-lang');
    if (saved) pref = saved;
  } catch (_) {}

  function resolveLang(p) {
    const explicit = typeof p === 'string' && BY_CODE_LOWER.get(p.toLowerCase());
    if (explicit) return explicit;
    const navs = Array.isArray(navigator.languages) && navigator.languages.length
      ? navigator.languages
      : [navigator.language || 'en'];
    // The APK can have its own system language on Android 13+, independent of WebView's defaults.
    const native = Array.isArray(window.__phoneboxLanguages) ? window.__phoneboxLanguages : [];
    for (const raw of [...native, ...navs]) {
      if (!raw) continue;
      const lower = String(raw).toLowerCase().replace(/_/g, '-');
      // Check the full tag first: a hyphenated code like pt-BR has its own entry distinct from the
      // base-stripped pt (Portugal), so stripping to the base first would always match the wrong one.
      const exact = BY_CODE_LOWER.get(lower);
      if (exact) return exact;
      if (/^zh-(?:hant|tw|hk|mo)(?:-|$)/.test(lower)) return 'zh-Hant';
      const base = lower.split('-')[0];
      if (base === 'in') return 'id'; // Android's legacy Indonesian language code
      const match = BY_CODE_LOWER.get(base);
      if (match) return match;
    }
    return 'en';
  }

  function applyLanguageAttributes() {
    if (typeof document === 'undefined') return;
    document.documentElement.lang = active === 'zh' ? 'zh-Hans' : active;
    document.documentElement.dir = BY_CODE.get(active).dir || 'ltr';
  }

  /** Fetch a language that is not in yet and tell the page when it can switch, if it still wants that language. */
  function request(code) {
    loadOne(code).then(() => {
      if (resolveLang(pref) !== code || active === code || typeof window === 'undefined') return;
      try {
        window.dispatchEvent(new CustomEvent(LOADED_EVENT, { detail: { lang: code } }));
      } catch (_) {}
    });
  }

  /** Choose a language ('auto' or a code). Returns whether the language on screen changed. A language whose pack is
   *  not in yet keeps the current one until it arrives; the `phonebox-language` event then says to call this again. */
  function setLang(nextPref) {
    drain();
    pref = (typeof nextPref === 'string' && BY_CODE_LOWER.get(nextPref.toLowerCase())) || 'auto';
    const prev = active;
    const next = resolveLang(pref);
    if (ready(next)) active = next;
    else request(next);
    try { localStorage.setItem('pb-lang', pref); } catch (_) {}
    applyLanguageAttributes();
    return active !== prev;
  }

  function getLang() { return active; }
  function getPref() { return pref; }
  function getLocale() { return BY_CODE.get(active).locale; }

  function t(key, vars) {
    drain();
    const english = STRINGS.en || {};
    const dict = STRINGS[active] || english;
    let s = dict[key];
    if (s === undefined) s = english[key];
    if (s === undefined) return key;
    if (vars) {
      for (const [k, v] of Object.entries(vars)) {
        const text = v == null ? '' : String(v);
        s = s.split(`{${k}}`).join(text && BY_CODE.get(active).dir === 'rtl' ? '⁨' + text + '⁩' : text);
      }
    }
    return s;
  }

  /** Translate a catalog string (a widget or template name, description, option label or choice) by its
   *  English text. The catalog itself has no keys; anything missing stays English. */
  function tc(text) {
    if (!text) return text;
    drain();
    const dict = CATALOG[active];
    // own entries only: text such as "constructor" must not pick up Object's inherited members
    if (!dict || !Object.prototype.hasOwnProperty.call(dict, text)) return text;
    return dict[text];
  }

  /** Translate a panel literal by its English text (see the "panel" section of a pack); anything missing stays
   *  English. */
  function tp(text) {
    if (!text) return text;
    drain();
    const dict = PANEL[active];
    // own entries only: text such as "constructor" must not pick up Object's inherited members
    if (!dict || !Object.prototype.hasOwnProperty.call(dict, text)) return text;
    return dict[text];
  }

  function applyDom(root = document) {
    if (!root) return;
    for (const el of root.querySelectorAll('[data-i18n]')) {
      el.textContent = t(el.dataset.i18n);
    }
    // A paragraph that carries inline <b>, <i>, <code> or a <span id> cannot use data-i18n: textContent would drop the
    // markup. Those elements are marked data-i18n-html and their translation is the original markup (with the English
    // replaced), so the installed copy is written as HTML. The source is a static file in this bundle, not input.
    for (const el of root.querySelectorAll('[data-i18n-html]')) {
      const html = t(el.dataset.i18nHtml);
      if (html !== el.dataset.i18nHtml) el.innerHTML = html;
    }
    for (const el of root.querySelectorAll('[data-i18n-placeholder]')) {
      el.placeholder = t(el.dataset.i18nPlaceholder);
    }
    for (const el of root.querySelectorAll('[data-i18n-title]')) {
      el.title = t(el.dataset.i18nTitle);
    }
    for (const el of root.querySelectorAll('[data-i18n-aria]')) {
      el.setAttribute('aria-label', t(el.dataset.i18nAria));
    }
  }

  function populateSelect(sel, includeAuto = true) {
    if (!sel) return;
    const prev = sel.value;
    sel.replaceChildren();
    if (includeAuto) {
      const opt = document.createElement('option');
      opt.value = 'auto';
      opt.textContent = t('lang.auto');
      sel.appendChild(opt);
    }
    for (const lang of LANGUAGES) {
      const opt = document.createElement('option');
      opt.value = lang.code;
      opt.textContent = lang.nativeName;
      opt.lang = lang.code === 'zh' ? 'zh-Hans' : lang.code;
      opt.dir = lang.dir || 'ltr';
      sel.appendChild(opt);
    }
    if (prev && [...sel.options].some((o) => o.value === prev)) sel.value = prev;
  }

  drain();
  active = resolveLang(pref);
  if (!ready(active)) {
    const wanted = active;
    if (typeof document !== 'undefined' && document.readyState === 'loading' && BASE) {
      // Still parsing: write the pack in right after this script, so it runs before the page's own scripts. Its
      // data is taken in by the first call that needs it (drain).
      document.write('<script src="' + packUrl(wanted).replace(/"/g, '%22') + '"><\/script>');
    } else {
      // Loaded late (or without a document): show English and switch once the pack is in.
      active = 'en';
      request(wanted);
    }
  }
  applyLanguageAttributes();

  window.PhoneBoxI18n = Object.freeze({
    LANGUAGES,
    STRINGS,
    CATALOG,
    PANEL,
    LOADED_EVENT,
    resolveLang,
    setLang,
    getLang,
    getPref,
    getLocale,
    load,
    t,
    tc,
    tp,
    applyDom,
    populateSelect,
  });
})();
