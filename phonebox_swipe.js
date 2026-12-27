// The Android pager cannot see a gesture once it starts in an embedded page.
(() => {
  let start = null;
  let suppressClickUntil = 0;
  document.addEventListener('pointerdown', event => {
    if (event.pointerType !== 'touch' || !event.isPrimary ||
        event.target.closest('input, select, textarea, [contenteditable]')) return;
    start = { id: event.pointerId, x: event.clientX, y: event.clientY };
  }, { passive: true });
  document.addEventListener('pointercancel', event => {
    if (start?.id === event.pointerId) start = null;
  }, { passive: true });
  document.addEventListener('pointerup', event => {
    if (start?.id !== event.pointerId) return;
    const horizontal = event.clientX - start.x;
    const vertical = event.clientY - start.y;
    start = null;
    if (Math.abs(horizontal) < Math.max(42, window.innerWidth * .12) ||
        Math.abs(horizontal) < Math.abs(vertical) * 1.5) return;
    suppressClickUntil = performance.now() + 350;
    const direction = horizontal < 0 ? 'next' : 'prev';
    fetch('navigate/' + direction, { method: 'POST', headers: { 'X-PhoneBox': 'library' } })
      .catch(() => {});
  }, { passive: true });
  document.addEventListener('click', event => {
    if (event.detail !== 0 && performance.now() < suppressClickUntil) {
      event.preventDefault();
      event.stopImmediatePropagation();
    }
  }, true);
})();
