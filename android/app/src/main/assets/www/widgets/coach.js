import { api, curPage, h, haptic, icon, idle, pages, t, toast } from '../main.js';
import { W } from '../registry.js';

// ---------------------------------------------------------------- Call coach
// While a call plays on the computer: what the others just said, next to the topics to cover. The
// agent hears the computer's own output (Coach.cs), never a microphone, and only after the start button, which says that
// everyone in the call knows. The phone gets text only. It asks for that text while the widget is in sight; out of sight
// for 45 seconds the agent ends the session, so it never listens on without its red light being shown.

const clock = (s) => (s >= 3600 ? Math.floor(s / 3600) + ':' : '') + String(Math.floor(s / 60) % 60).padStart(s >= 3600 ? 2 : 1, '0') + ':' + String(s % 60).padStart(2, '0');

W.coach = {
  needs: ['tick'],
  create(box, { page, w }) {
    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    let alive = true, data = null, failed = false, timer = 0, was = null, key = '';
    const visible = () => !idle() && !document.body.classList.contains('night') && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    const button = (cls, label, run) => { const b = h('button', cls, label); b.type = 'button'; b.onclick = () => { haptic(); run(b); }; return b; };
    const post = async (action, more = '') => {
      try { await api(`/coach/${action}?${wq}${more}`, 'POST', 8000); if (action === 'stop') { data = null; render(true); } }
      catch (e) { if (alive) toast(t(action !== 'start' ? 'w.offline' : e.status === 409 ? 'w.coach.busy' : 'w.coach.err.sound'), 'err'); }
      return load();
    };

    // ---- before the call: what it hears, where that goes, and what to tell the others
    const where = h('div', 'co-where');
    const start = button('co-start', t('w.coach.start'), async (b) => { b.disabled = true; await post('start', '&told=true'); render(true); }); // the button follows what the agent said last
    const why = h('div', 'co-why');
    const ready = h('div', 'co-ready', h('div', 'co-name', icon('headphones'), h('span', '', t('w.coach.hears'))), h('div', 'co-tell', t('w.coach.tell')), where, start, why);

    // ---- during the call: the newest words largest, the ones before them dimmed above
    const time = h('span', 'co-time'), to = h('span', 'co-to');
    const head = h('div', 'co-head', h('i', 'co-dot'), h('span', 'co-live', t('w.coach.listening')), time, to, button('co-stop', t('w.coach.stop'), () => post('stop')));
    const said = h('div', 'co-said');
    const topics = h('div', 'co-topics');
    const main = h('div', 'co-main', h('div', 'co-label', t('w.coach.said')), said);
    const wrong = h('div', 'co-err');
    const call = h('div', 'co-call', head, wrong, h('div', 'co-body', main, topics));

    // ---- after the call: the topics; the words are gone
    const left = h('div', 'co-topics');
    const ended = h('div', 'co-ended', h('div', 'co-name', h('span', '', t('w.coach.ended'))), left, button('co-start', t('w.coach.done'), () => { was = null; render(true); }));
    box.append(ready, call, ended);

    const row = (topic, i, tap) => {
      const b = button('co-topic' + (topic.done ? ' done' : ''), '', () => { if (tap) { topic.done = !topic.done; render(true); post('tick', `&topic=${i}&on=${topic.done}`); } });
      b.append(h('i', 'co-mark', topic.done ? icon('check') : null), h('span', '', topic.text));
      b.setAttribute('aria-pressed', String(!!topic.done));
      b.disabled = !tap;
      return b;
    };
    const place = (d) => (d.online ? t('w.coach.online', { host: d.online }) : t('w.coach.local'));

    const render = (force) => {
      if (!alive) return;
      const live = data?.state === 'listening' || data?.state === 'starting';
      if (live) { was = { topics: data.topics }; time.textContent = clock(data.seconds || 0); }
      const shown = JSON.stringify([failed, was && !live, data && { ...data, seconds: 0 }]);
      if (!force && shown === key) return;
      key = shown;
      const over = !live && !!was && !failed;
      call.hidden = !live;
      ended.hidden = !over;
      ready.hidden = live || over;
      if (live) {
        to.textContent = place(data); // stays during an error: where the sound goes is named the whole time
        wrong.textContent = failed ? t('w.offline') : data.error ? t('w.coach.err.' + data.error) : '';
        said.replaceChildren(...(data.said.length ? data.said.map((l) => h('p', '', l.text)) : [h('p', 'none', t('w.coach.waiting'))]));
        topics.replaceChildren(...data.topics.map((x, i) => row(x, i, true)));
        said.scrollTop = said.scrollHeight; // after the topics, which take room from it on a small card
      } else {
        said.replaceChildren(); // the words leave the screen's elements too, not only its sight
      }
      if (over) left.replaceChildren(...was.topics.map((x, i) => row(x, i, false)));
      else if (!live) {
        const state = failed || !data ? '' : data.state;
        where.textContent = data ? place(data) : '';
        where.classList.toggle('out', !!data?.online);
        start.disabled = state !== 'ready';
        why.textContent = window.__pbViewOnly ? t('bp.viewOnly') : failed ? t('w.offline') : { off: t('w.coach.off'), setup: t('w.coach.setup'), online: t('w.coach.blocked'), busy: t('w.coach.busy') }[state] || '';
        ready.classList.toggle('blocked', !!why.textContent);
      }
    };

    let turn = 0, heardAt = 0;
    const load = async () => {
      const mine = ++turn;
      let d = null, bad = false, denied = false;
      try { d = await api('/coach?' + wq, 'GET', 5000); } catch (e) { bad = true; denied = e.status === 401 || e.status === 403; }
      if (!alive || mine !== turn) return; // an answer older than a tap must not undo it
      failed = bad;
      if (!bad) { data = d; heardAt = Date.now(); }
      // no longer allowed (now view only), or so long without an answer that the agent has ended the session: the words go
      else if (denied || Date.now() - heardAt > 45000) data = was = null;
      render();
    };
    const loop = async () => {
      clearTimeout(timer);
      if (!alive) return;
      if (visible()) await load();
      if (alive) { clearTimeout(timer); timer = setTimeout(loop, call.hidden ? 5000 : 1000); }
    };
    render(true);
    loop();
    return { destroy() { alive = false; clearTimeout(timer); } };
  },
};
