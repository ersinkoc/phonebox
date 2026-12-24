import { curPage, pages, frameSwipe, noteFrameTouch } from '../main.js';

// Keep each panel's navigation in memory through portrait/landscape remounts.
const views = new Map();
export function spotifyPanel(box, page, widget) {
  box.classList.add('bare-html', 'url-html', 'spotify-panel');
  const frame = document.createElement('iframe');
  frame.title = 'Spotify';
  frame.className = 'spotify-dashboard';
  const key = JSON.stringify([page?.id, widget?.id]);
  frame.src = './spotify.html';
  const active = () => !document.hidden && box.isConnected && pages[curPage] === page;
  const message = e => {
    if (e.source !== frame.contentWindow || e.origin !== location.origin || !active()) return;
    if (e.data?.spotify === 'touch') noteFrameTouch();
    if (e.data?.spotify === 'swipe' && Math.abs(e.data.dir) === 1) frameSwipe(Number(e.data.dir));
  };
  const update = () => {
    if (frame.contentWindow) frame.contentWindow.spotifyVisible = active();
  };
  frame.addEventListener('load', () => {
    update();
    const saved = views.get(key);
    views.delete(key);
    frame.contentWindow.restoreSpotify?.(saved ? JSON.parse(saved) : null);
    frame.contentWindow.postMessage({type:'phonebox-wallpaper-ink', ink:document.body.dataset.wallInk || 'white'}, location.origin);
  });
  window.addEventListener('message', message);
  box.append(frame);
  return { update, destroy() {
    window.removeEventListener('message', message);
    const state = frame.contentWindow?.spotifyState?.();
    if (state) {
      // Avoid retaining a destroyed frame through objects from its document.
      const snapshot = JSON.stringify(state);
      views.set(key, snapshot);
      setTimeout(() => { if (views.get(key) === snapshot) views.delete(key); }, 15000);
    }
    frame.remove();
  }};
}
