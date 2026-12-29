// Display brightness: a monitor that follows the light of the room, as the phone's sensor sees it (discussion 2703).
// Few writes on purpose: many monitors take a moment for each one, and some keep every level in their own memory.

const START = 8;          // a smaller difference is left alone
const NEAR = 2;           // close enough: monitors round their level
const STEADY_MS = 15000;  // the light has to stay different this long: a shadow over the phone changes nothing
const GAP_MS = 10000;     // between two steps
const STEP = 15;
const AWAY = 15;          // after someone set the level: how far the light has to move it before it is followed again
const PAUSE_MS = 5000;    // the panel looks about once a second while the page is on the screen
const LATE_MS = 20000;    // an answer asked for before our own step can still bring the old level

/** The level for a room of this many lux, between lo and hi. The eye's scale: 1 lux 10 %, 30 lux half, 1000 all of the way. */
export function roomLevel(lux, lo, hi) {
  const a = Math.max(0, Math.min(100, Math.min(lo, hi))), b = Math.max(0, Math.min(100, Math.max(lo, hi)));
  return Math.round(a + (b - a) * Math.max(0, Math.min(1, Math.log10(Math.max(0, lux) + 1) / 3)));
}

/** One monitor. next() takes the level wanted, the level it has and the time in ms; the answer is the level to set now, or null. */
export function roomFollower() {
  // known: the level the monitor should have if nobody else touched it; from: the one before our last step; unsure: a
  // step whose answer failed, which the monitor may have taken all the same
  let known = null, from = null, unsure = null, sentAt = -Infinity, seenAt = -Infinity, since = null, way = 0, moving = false, held = null;
  const rest = () => { since = null; moving = false; way = 0; };
  return {
    next(target, level, now) {
      if (now - seenAt > PAUSE_MS) rest(); // not looked at for a while: the light has to prove itself again
      seenAt = now;
      if (known === null) known = level;
      if (unsure !== null && Math.abs(level - unsure) <= NEAR) known = level;
      if (Math.abs(level - known) > NEAR + 1) {
        if (level === from && now - sentAt < LATE_MS) return null;
        // set by hand, by the monitor's buttons or by another phone: that level stays until the light really changes
        known = level; held = target; rest();
      }
      if (held !== null) {
        if (Math.abs(target - held) < AWAY) return null;
        held = null;
      }
      const off = target - level;
      if (Math.abs(off) <= NEAR || (!moving && Math.abs(off) < START)) { rest(); return null; }
      if (Math.sign(off) !== way) { rest(); way = Math.sign(off); }
      if (!moving) {
        if (since === null) since = now;
        if (now - since < STEADY_MS) return null;
        moving = true;
      }
      if (now - sentAt < GAP_MS) return null;
      sentAt = now; from = level; unsure = null;
      return known = level + Math.max(-STEP, Math.min(STEP, off));
    },
    /** The room can't be judged now (the flashlight, the night screen): the light has to prove itself again afterwards. */
    pause: rest,
    /** The computer did not confirm the step. */
    failed() { if (from !== null) { unsure = known; known = from; } },
  };
}
