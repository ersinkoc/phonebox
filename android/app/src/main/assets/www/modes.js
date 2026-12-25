(() => {
  'use strict';
  const MODES = {
    HOME: [],
    STUDY: ['study','pomodoro','focus','clock','notes','tasks','todo','calendar','music','lecture','timer','agenda'],
    VISTARO: ['vistaro','premiere','editing','edit','obs','camera','audio','project','client','shoot','production','media'],
    PC: ['system','pc stats','cpu','ram','memory','disk','storage','battery','volume','network','process','monitor']
  };
  const KEY = 'pb-custom-mode';
  const bar = document.getElementById('pbModeBar');
  if (!bar) return;
  const status = bar.querySelector('.pb-mode-status');
  const buttons = [...bar.querySelectorAll('[data-mode]')];
  const dots = () => [...document.querySelectorAll('#dots .dot')];
  const titleOf = b => (b.querySelector('.dot-nm')?.textContent || b.getAttribute('aria-label') || '').toLowerCase();
  function select(mode, save = true) {
    const pages = dots();
    if (!pages.length) { status.textContent = 'Connect your PC to load pages'; return; }
    const words = MODES[mode] || [];
    let target = mode === 'HOME' ? pages[0] : pages.find(p => words.some(word => titleOf(p).includes(word)));
    buttons.forEach(b => {
      const active = b.dataset.mode === mode;
      b.classList.toggle('active', active);
      b.setAttribute('aria-pressed', String(active));
    });
    if (save) try { localStorage.setItem(KEY, mode); } catch (_) {}
    if (target) {
      target.click();
      status.textContent = mode === 'HOME' ? 'Home page' : 'Showing ' + mode.toLowerCase() + ' pages';
    } else {
      status.textContent = 'No matching page yet — name a PhoneBox page with a ' + mode.toLowerCase() + ' keyword';
    }
  }
  buttons.forEach(b => b.addEventListener('click', () => select(b.dataset.mode)));
  let last = '';
  let started = false;
  const observer = new MutationObserver(() => {
    if (!started && dots().length) { started = true; select(initial, false); }
    const active = document.querySelector('#dots .dot.on, #dots .dot[aria-current="page"]');
    if (active) last = titleOf(active);
  });
  observer.observe(document.getElementById('dots') || document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['class','aria-current'] });
  let initial = 'STUDY';
  try {
    const saved = localStorage.getItem(KEY);
    if (saved && Object.prototype.hasOwnProperty.call(MODES, saved)) initial = saved;
  } catch (_) {}
  const start = () => { if (dots().length) { started = true; select(initial, false); } };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => setTimeout(start, 500), { once: true });
  else setTimeout(start, 500);
  window.addEventListener('pb-layout-ready', () => {
    const selected = buttons.find(b => b.classList.contains('active'))?.dataset.mode || initial;
    select(selected, false);
  });
})();