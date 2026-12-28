// "Hold to activate" for the emergency buttons (#2686). It lives here, with no imports, so it can be
// tested on its own: the buttons in controls.js only draw what this decides.

// How long a hold must last before the button acts. A tap is well under this.
export const EMERGENCY_HOLD_MS = 600;

/**
 * Tracks one press. `now` is the clock the caller reads (performance.now() in the panel).
 * start() begins a press; release() says whether it was held long enough to act, and a press that
 * was let go early, or cancelled, acts never. A second start() while one is running is ignored.
 */
export function holdPress(now, holdMs = EMERGENCY_HOLD_MS) {
  let from = null; // null until a press begins: 0 is a real clock reading, so it cannot mark "none"
  return {
    /** True when this call began the press. False when one was already running. */
    start() {
      if (from != null) return false;
      from = now();
      return true;
    },
    /** True when the press has been held for holdMs. False when it was let go too soon, or never began. */
    release() {
      if (from == null) return false;
      const held = now() - from >= holdMs;
      from = null;
      return held;
    },
    /** Drops the press without acting, as a cancelled touch does. */
    cancel() { from = null; },
    /** Whether a press is in progress. */
    get pending() { return from != null; },
  };
}
