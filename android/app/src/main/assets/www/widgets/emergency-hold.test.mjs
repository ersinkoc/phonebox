// The hold-to-activate decision for the emergency buttons (#2686).
// Run: node --test android/app/src/main/assets/www/widgets/emergency-hold.test.mjs

import assert from 'node:assert/strict';
import test from 'node:test';
import { EMERGENCY_HOLD_MS, holdPress } from './emergency-hold.js';

const clock = (start = 0) => {
  let t = start;
  return { now: () => t, advance: ms => { t += ms; } };
};

test('a tap that is let go early does not act', () => {
  const c = clock();
  const press = holdPress(c.now);
  assert.equal(press.start(), true);
  c.advance(EMERGENCY_HOLD_MS - 1);
  assert.equal(press.release(), false);
  assert.equal(press.pending, false);
});

test('a hold that reaches the time acts', () => {
  const c = clock();
  const press = holdPress(c.now);
  press.start();
  c.advance(EMERGENCY_HOLD_MS);
  assert.equal(press.release(), true);
});

test('a hold past the time still acts exactly once', () => {
  const c = clock();
  const press = holdPress(c.now);
  press.start();
  c.advance(EMERGENCY_HOLD_MS * 3);
  assert.equal(press.release(), true);
  assert.equal(press.release(), false);
});

test('a cancelled press never acts, even after the time', () => {
  const c = clock();
  const press = holdPress(c.now);
  press.start();
  c.advance(EMERGENCY_HOLD_MS + 50);
  press.cancel();
  assert.equal(press.release(), false);
});

test('letting go without a press does nothing', () => {
  const press = holdPress(() => 0);
  assert.equal(press.release(), false);
});

test('a second press while one is running is ignored', () => {
  const c = clock();
  const press = holdPress(c.now);
  assert.equal(press.start(), true);
  c.advance(100);
  assert.equal(press.start(), false);
  c.advance(EMERGENCY_HOLD_MS);
  assert.equal(press.release(), true);
});

test('the hold is 600 ms, long enough that a tap misses it', () => {
  assert.equal(EMERGENCY_HOLD_MS, 600);
});
