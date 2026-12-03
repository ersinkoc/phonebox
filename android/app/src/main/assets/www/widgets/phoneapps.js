import { h, bridge, haptic, toast, t, LOCALE, PANEL_HEADERS } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';

// ---------------------------------------------------------------- this device's apps
// The native bridge supplies launchable apps and WebViewAssetLoader serves their cached icons
// (see PhoneApps.kt), so this widget does not depend on the agent or a network connection.
const ICON_BASE = '/phoneicons/';

W.phoneapps = {
  needs: ['tick'],
  create(box, { o }) {
    box.classList.add('w-apps');
    const confirm = o.confirm === true; // A launcher opens on one tap unless confirmation is enabled.
    const sortLocale = LOCALE || undefined;
    let apps = null, q = '', busy = null, armed = null, armTimer = 0, lastKey = '', destroyed = false;
    const iconUrls = new Set();
    const releaseIcons = () => { iconUrls.forEach((url) => URL.revokeObjectURL(url)); iconUrls.clear(); };

    const head = h('div', 'w-title', o.title || t('phoneapps.title'), h('span', 'ap-count'));
    const search = h('input', 'ap-search');
    search.type = 'search';
    search.placeholder = t('phoneapps.search');
    search.setAttribute('aria-label', t('phoneapps.search'));
    search.autocomplete = 'off';
    search.spellcheck = false;
    search.addEventListener('input', () => { q = search.value.trim().toLowerCase(); render(true); });
    const grid = h('div', 'ap-grid');
    box.append(head, ...(o.search === false ? [] : [search]), grid);

    const available = () => !!(bridge && bridge.phoneApps && bridge.launchApp);

    const load = () => {
      if (!available()) return false;
      try {
        const list = JSON.parse(bridge.phoneApps() || '[]');
        apps = Array.isArray(list) ? list.filter((a) => a && a.id) : [];
        return true;
      } catch (_) {
        return false;
      }
    };

    const disarm = () => { clearTimeout(armTimer); if (armed) { armed = null; render(true); } };

    const open = (a) => {
      haptic();
      busy = a.id;
      render(true);
      let ok = false;
      try { ok = bridge.launchApp(a.id) === true; } catch (_) { ok = false; }
      if (!ok) toast(t('phoneapps.failed', { name: a.name }), 'err');
      busy = null;
      render(true);
    };

    const tile = (a) => {
      const img = h('img', 'ap-ico');
      img.loading = 'lazy';
      img.decoding = 'async';
      img.alt = '';
      // Fetch with the panel header: a widget's iframe must not probe installed apps through image load/error.
      const version = a.iconVersion == null || a.iconVersion === '' ? '' : `?v=${encodeURIComponent(a.iconVersion)}`;
      let iconUrl = null;
      const release = () => { if (iconUrl) { URL.revokeObjectURL(iconUrl); iconUrls.delete(iconUrl); iconUrl = null; } };
      const fallback = () => {
        release();
        img.replaceWith(h('span', 'ap-ico ap-letter', (a.name || '?').slice(0, 1).toUpperCase()));
      };
      img.addEventListener('load', release, { once: true });
      img.addEventListener('error', fallback, { once: true });
      fetch(`${ICON_BASE}${a.id}.png${version}`, { headers: PANEL_HEADERS })
        .then((r) => { if (!r.ok) throw new Error('App icon unavailable'); return r.blob(); })
        .then((blob) => {
          // A search or refresh may have replaced this tile while its icon was loading.
          if (destroyed || !img.isConnected) return;
          iconUrl = URL.createObjectURL(blob);
          iconUrls.add(iconUrl);
          img.src = iconUrl;
        })
        .catch(fallback);
      const isArmed = armed === a.id;
      const b = h('button', 'ap-tile' + (busy === a.id ? ' busy' : '') + (isArmed ? ' armed' : ''),
        img, h('span', 'ap-name', isArmed ? t('phoneapps.confirm') : a.name));
      b.title = a.name;
      b.addEventListener('click', () => {
        if (!confirm || armed === a.id) { clearTimeout(armTimer); armed = null; open(a); return; }
        haptic();
        armed = a.id;
        clearTimeout(armTimer);
        armTimer = setTimeout(disarm, 4000);
        render(true);
      });
      return b;
    };

    const render = (force = false) => {
      if (!available()) {
        if (lastKey !== 'no-bridge' || force) {
          lastKey = 'no-bridge';
          head.querySelector('.ap-count').textContent = '';
          grid.replaceChildren(h('div', 'empty', t('phoneapps.needsApp')));
        }
        return;
      }
      if (!apps) load();
      const all = apps || [];
      const items = all.filter((a) => !q || String(a.name).toLowerCase().includes(q))
        .sort((x, y) => String(x.name).localeCompare(String(y.name), sortLocale, { sensitivity: 'base' }));
      // Equal counts can still hide replaced apps, changed names or updated icons.
      const key = JSON.stringify([all.map((a) => [a.id, a.name, a.iconVersion ?? '']), q, busy, armed]);
      if (!force && key === lastKey) return;
      lastKey = key;
      releaseIcons();
      head.querySelector('.ap-count').textContent = all.length ? ` ${q ? items.length + '/' : ''}${all.length}` : '';
      if (!all.length) { grid.replaceChildren(h('div', 'empty', t('phoneapps.noApps'))); return; }
      if (!items.length) { grid.replaceChildren(h('div', 'empty', `${t('phoneapps.noMatch')} "${search.value.trim()}"`)); return; }
      grid.replaceChildren(...items.map(tile));
    };

    // Re-read periodically so app changes appear without reloading the panel.
    const tick = every(10 * 60_000, () => { load(); render(); return true; }, 30_000);
    render(true);
    return {
      update: () => { if (!destroyed) { tick(); render(); } },
      destroy: () => { destroyed = true; clearTimeout(armTimer); releaseIcons(); },
    };
  },
};
