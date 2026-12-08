// PhoneBox browser extension, in the page: copies the page's own video into JPEG pictures for a Camera widget. Only the
// video's picture, never the rest of the page; the video keeps playing here, with its sound. Pictures go out only while
// a Camera widget wants this camera (the agent says so on every answer); otherwise the script just asks once a second.
// A video the site protects (DRM) or serves from another site without permission can't be copied: then it stops.
'use strict';

(() => {
  if (window.__phoneBoxGrab) return; // injected again for a new start: the first copy handles it
  const ASK_MS = 1000, MAX_WIDTH = 1280;
  let camera = null, timer = 0, video = null, wanted = false, busy = false, lastAsk = 0;
  // one number per start: a picture or an answer that belongs to an earlier start (stopped or started again since) is
  // dropped, so nothing goes out after Stop and an old answer never decides for the new camera
  let run = 0;
  const canvas = document.createElement('canvas');
  const ctx = canvas.getContext('2d');

  // the biggest video on the page, a playing one first; looked up again when the site replaces it
  function find() {
    let best = null, size = 0;
    for (const v of document.querySelectorAll('video')) {
      if (v.readyState < 2 || !v.videoWidth) continue;
      const r = v.getBoundingClientRect();
      const s = Math.max(1, r.width * r.height) * (v.paused ? 1 : 4);
      if (s > size) { size = s; best = v; }
    }
    return best;
  }

  function picture() {
    if (!video || !video.isConnected || video.readyState < 2) video = find();
    if (!video) return Promise.resolve(null);
    const scale = Math.min(1, MAX_WIDTH / video.videoWidth);
    canvas.width = Math.round(video.videoWidth * scale);
    canvas.height = Math.round(video.videoHeight * scale);
    ctx.drawImage(video, 0, 0, canvas.width, canvas.height);
    return new Promise((done, fail) => {
      try {
        // throws when the picture can't be read (DRM, or another site's video without permission)
        canvas.toBlob((b) => {
          if (!b) return done(null);
          const r = new FileReader();
          r.onload = () => done(r.result);
          r.onerror = () => done(null);
          r.readAsDataURL(b);
        }, 'image/jpeg', 0.75);
      } catch (e) { fail(e); }
    });
  }

  function end(reason) {
    run++;
    clearInterval(timer);
    timer = 0; camera = null; wanted = false;
    chrome.runtime.sendMessage({ cmd: 'ended', reason }).catch(() => {});
  }

  async function beat() {
    if (!camera || busy) return;
    const now = Date.now();
    if (!wanted && now - lastAsk < ASK_MS) return;
    const mine = run;
    busy = true; lastAsk = now;
    try {
      const data = wanted ? await picture() : null;
      if (mine !== run) return; // stopped while the picture was taken: it isn't sent
      const answer = await chrome.runtime.sendMessage({ cmd: 'frame', camera, data });
      if (mine !== run) return;
      wanted = !!answer?.wanted;
      if (answer?.problem === 'missing' || answer?.problem === 'off') end(answer.problem);
    } catch (e) {
      if (mine !== run) return;
      if (e?.name === 'SecurityError') end('protected');
      else if (!chrome.runtime?.id) end('reloaded'); // the extension was reloaded or removed
    } finally {
      busy = false;
    }
  }

  window.__phoneBoxGrab = true;
  chrome.runtime.onMessage.addListener((msg, _sender, reply) => {
    if (msg.cmd === 'ping') { reply({ on: !!camera }); return; }
    if (msg.cmd === 'stop') { run++; clearInterval(timer); timer = 0; camera = null; wanted = false; reply({ ok: true }); return; }
    if (msg.cmd === 'start') {
      run++;
      clearInterval(timer);
      camera = msg.camera; video = find(); wanted = false; lastAsk = 0;
      // the page's timers keep their pace in a background tab while its video plays with sound
      timer = setInterval(beat, Math.round(1000 / Math.min(10, Math.max(1, msg.fps || 5))));
      beat();
      reply({ ok: true });
    }
  });
})();
