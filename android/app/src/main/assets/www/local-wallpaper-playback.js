const FRAME_LIMIT = 100;
const FRAME_EDGE = 480;
// An explicit transparent poster replaces Android WebView's default play graphic.
const TRANSPARENT_POSTER = 'data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7';

function canvas(width, height) {
  const element = document.createElement('canvas');
  element.width = width;
  element.height = height;
  return element;
}

function capture(source, width, height, at) {
  const scale = Math.min(1, FRAME_EDGE / Math.max(width, height));
  const frame = canvas(Math.max(1, Math.round(width * scale)), Math.max(1, Math.round(height * scale)));
  frame.getContext('2d').drawImage(source, 0, 0, frame.width, frame.height);
  return { frame, at };
}

// Capture a bounded set of frames during the forward pass. Seeking compressed video backwards can stall WebView.
// Use the original timestamps, including unequal GIF frame delays, for the backward pass.
function reverse(frames, output, pause, alive, done) {
  const context = output.getContext('2d');
  const last = frames[frames.length - 1];
  output.width = last.frame.width;
  output.height = last.frame.height;
  context.drawImage(last.frame, 0, 0);
  output.hidden = false;
  const start = performance.now() + pause * 1000;
  let index = frames.length - 1;
  function draw(now) {
    if (!alive()) return;
    const at = last.at - Math.max(0, now - start);
    while (index > 0 && frames[index].at > at) index--;
    context.drawImage(frames[index].frame, 0, 0);
    if (at > 0) requestAnimationFrame(draw);
    else done();
  }
  requestAnimationFrame(draw);
}

function videoWallpaper(box, blob, options, alive, fail, ready) {
  const url = URL.createObjectURL(blob);
  const video = document.createElement('video');
  video.muted = true;
  video.playsInline = true;
  video.poster = TRANSPARENT_POSTER;
  video.style.opacity = '0';
  video.loop = !options.reverse;
  video.src = url;
  box.append(video);
  const backward = canvas(1, 1);
  backward.hidden = true;
  if (options.reverse) box.append(backward);
  let frames = [];
  let callback = 0;
  let nextFrame = 0;
  let lastCapture = -Infinity;
  const hasVideoFrames = typeof video.requestVideoFrameCallback === 'function';
  function revealFrame() {
    nextFrame = 0;
    if (!alive()) return;
    if (video.readyState < 2 || video.seeking || video.ended) {
      waitForFrame();
      return;
    }
    video.style.opacity = '1';
    backward.hidden = true;
    ready();
    if (options.reverse && !callback) callback = requestAnimationFrame(sample);
  }
  function waitForFrame() {
    if (nextFrame) return;
    nextFrame = hasVideoFrames ? video.requestVideoFrameCallback(revealFrame) : requestAnimationFrame(revealFrame);
  }
  function sample() {
    if (!alive() || video.ended) return;
    const now = video.currentTime * 1000;
    const duration = Number.isFinite(video.duration) ? video.duration : video.currentTime;
    const step = Math.max(55, duration * 1000 / (FRAME_LIMIT - 2));
    if (video.readyState >= 2 && now - lastCapture >= step) {
      if (frames.length === FRAME_LIMIT - 1) frames = frames.filter((_, index) => index % 2 === 0);
      frames.push(capture(video, video.videoWidth, video.videoHeight, now));
      lastCapture = now;
    }
    callback = requestAnimationFrame(sample);
  }
  const play = () => video.play().catch(() => { if (alive()) fail(); });
  video.onplaying = waitForFrame;
  video.onended = () => {
    if (!options.reverse || !alive()) return;
    cancelAnimationFrame(callback);
    callback = 0;
    frames.push(capture(video, video.videoWidth, video.videoHeight, video.currentTime * 1000));
    video.style.opacity = '0';
    reverse(frames, backward, options.pause, alive, () => {
      frames = [];
      lastCapture = -Infinity;
      video.currentTime = 0;
      play();
      waitForFrame();
    });
  };
  video.onerror = () => { if (alive()) fail(); };
  play();
  return () => {
    cancelAnimationFrame(callback);
    if (nextFrame) {
      if (hasVideoFrames) video.cancelVideoFrameCallback(nextFrame);
      else cancelAnimationFrame(nextFrame);
    }
    video.onplaying = video.onended = video.onerror = null;
    video.pause();
    video.removeAttribute('src');
    video.load();
    URL.revokeObjectURL(url);
  };
}

async function gifWallpaper(box, blob, options, alive, fail, ready) {
  const { parseGIF, decompressFrame } = await import('./vendor/gifuct/index.js');
  const gif = parseGIF(await blob.arrayBuffer());
  if (!alive()) return () => {};
  const { width, height } = gif.lsd;
  const frames = gif.frames.filter(frame => frame.image);
  if (!frames.length || width * height > 4000000) throw Error('GIF size');
  const forward = canvas(width, height);
  const shadow = canvas(width, height);
  const patch = canvas(1, 1);
  const backward = canvas(1, 1);
  backward.hidden = true;
  box.append(forward, backward);
  const ctx = forward.getContext('2d');
  let timer = 0;
  let previous = null;
  let captured = [];
  let at = 0;
  const step = Math.max(1, Math.ceil(frames.length / (FRAME_LIMIT - 1)));
  function play(index) {
    if (!alive()) return;
    try {
      if (index === 0) {
        ctx.clearRect(0, 0, width, height);
        forward.hidden = false;
        backward.hidden = true;
        at = 0;
        previous = null;
        captured = [];
      }
      if (previous?.disposalType === 2) {
        const { left, top, width: w, height: h } = previous.dims;
        ctx.clearRect(left, top, w, h);
      } else if (previous?.disposalType === 3) {
        ctx.clearRect(0, 0, width, height);
        ctx.drawImage(shadow, 0, 0);
      }
      const descriptor = frames[index].image.descriptor;
      if (descriptor.width * descriptor.height > 4000000) throw Error('GIF frame size');
      const frame = decompressFrame(frames[index], gif.gct, true);
      const { left, top, width: w, height: h } = frame.dims;
      if (frame.disposalType === 3) {
        const saved = shadow.getContext('2d');
        saved.clearRect(0, 0, width, height);
        saved.drawImage(forward, 0, 0);
      }
      patch.width = w;
      patch.height = h;
      patch.getContext('2d').putImageData(new ImageData(frame.patch, w, h), 0, 0);
      ctx.drawImage(patch, left, top);
      previous = frame;
      const final = index + 1 === frames.length;
      if (index % step === 0 || final) captured.push(capture(forward, width, height, at));
      const delay = Math.max(20, frame.delay || 100);
      at += delay;
      timer = setTimeout(() => {
        if (!alive()) return;
        if (final) {
          forward.hidden = true;
          reverse(captured, backward, options.pause, alive, () => play(0));
        }
        else play(index + 1);
      }, delay);
    } catch (_) { fail(); }
  }
  play(0);
  ready();
  return () => clearTimeout(timer);
}

export async function startWallpaper(box, blob, options, alive, fail, ready = () => {}) {
  if (blob.type.startsWith('video/')) return videoWallpaper(box, blob, options, alive, fail, ready);
  if (blob.type === 'image/gif' && options.reverse) return gifWallpaper(box, blob, options, alive, fail, ready);
  const url = URL.createObjectURL(blob);
  const img = document.createElement('img');
  img.alt = '';
  img.onload = () => { if (alive()) ready(); };
  img.onerror = () => { if (alive()) fail(); };
  img.src = url;
  box.append(img);
  return () => URL.revokeObjectURL(url);
}
