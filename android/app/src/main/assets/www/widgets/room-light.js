// Display brightness: a monitor that follows the light of the room, as the phone's sensor sees it (discussion 2703).
// Few writes on purpose: many monitors take a moment for each one, and some keep every level in their own memory.

const START = 8;          // a smaller difference is left alone
const NEAR = 2;           // close enough: monitors round their level
const STEADY_MS = 15000;  // the light has to stay different this long: a shadow over the phone changes nothing
const GAP_MS = 10000;     // between two steps
const STEP = 15;
const AWAY = 15;          // after someone set the level: how far the light has to move it before it is followed again
const LATE_MS = 20000;    // an answer asked for before our own step can still bring the old level

/** The level for a room of this many lux, between lo and hi. The eye's scale: 1 lux 10 %, 30 lux half, 1000 all of the way. */
export function roomLevel(lux, lo, hi) {
  const a = Math.max(0, Math.min(100, Math.min(lo, hi))), b = Math.max(0, Math.min(100, Math.max(lo, hi)));
  return Math.round(a + (b - a) * Math.max(0, Math.min(1, Math.log10(Math.max(0, lux) + 1) / 3)));
}

/** One monitor. next() takes the level wanted, the level it has and the time in ms; the answer is the level to set now, or null. */
export function roomFollower() {
  let last = null, from = null, sentAt = -Infinity, since = null, moving = false, held = null;
  return {
    next(target, level, now) {
      if (last !== null && Math.abs(level - last) > NEAR + 1) {
        if (level === from && now - sentAt < LATE_MS) return null;
        // set by hand, by the monitor's buttons or by another phone: that level stays until the light really changes
        held = target; moving = false; since = null;
      }
      last = level;
      if (held !== null) {
        if (Math.abs(target - held) < AWAY) return null;
        held = null;
      }
      const off = target - level;
      if (Math.abs(off) <= NEAR || (!moving && Math.abs(off) < START)) { moving = false; since = null; return null; }
      if (!moving) {
        if (since === null) since = now;
        if (now - since < STEADY_MS) return null;
        moving = true;
      }
      if (now - sentAt < GAP_MS) return null;
      sentAt = now; from = level;
      return last = level + Math.max(-STEP, Math.min(STEP, off));
    },
    /** The step did not reach the monitor. */
    failed() { last = null; },
  };
}
