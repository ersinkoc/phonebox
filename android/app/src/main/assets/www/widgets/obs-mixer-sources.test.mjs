// Which OBS mixer inputs a widget shows (#2685).
// Run: node --test android/app/src/main/assets/www/widgets/obs-mixer-sources.test.mjs

import assert from 'node:assert/strict';
import test from 'node:test';
import { visibleObsInputs } from './obs-mixer-sources.js';

const inputs = [
  { id: '1', name: 'Mic', volume: 0.5, muted: false },
  { id: '2', name: 'Desktop', volume: 1, muted: true },
  { id: '3', name: 'Music', volume: 0.2, muted: false },
];

test('no choice shows every input, in OBS order', () => {
  assert.deepEqual(visibleObsInputs(inputs).map(i => i.name), ['Mic', 'Desktop', 'Music']);
  assert.deepEqual(visibleObsInputs(inputs, []).map(i => i.name), ['Mic', 'Desktop', 'Music']);
  assert.deepEqual(visibleObsInputs(inputs, null).map(i => i.name), ['Mic', 'Desktop', 'Music']);
});

test('a choice shows only those inputs', () => {
  assert.deepEqual(visibleObsInputs(inputs, ['Mic', 'Music']).map(i => i.id), ['1', '3']);
});

test('a choice sets the order, not OBS', () => {
  assert.deepEqual(visibleObsInputs(inputs, ['Music', 'Mic']).map(i => i.name), ['Music', 'Mic']);
});

test('a chosen name OBS does not have right now is skipped', () => {
  assert.deepEqual(visibleObsInputs(inputs, ['Music', 'Camera', 'Mic']).map(i => i.name), ['Music', 'Mic']);
});

test('a choice of only missing names shows nothing, not everything', () => {
  assert.deepEqual(visibleObsInputs(inputs, ['Camera']), []);
});

test('blank names in the choice are ignored', () => {
  assert.deepEqual(visibleObsInputs(inputs, ['', '  ', 'Desktop']).map(i => i.name), ['Desktop']);
});

test('the same name twice is shown once, the first time', () => {
  assert.deepEqual(visibleObsInputs(inputs, ['Mic', 'Mic']).map(i => i.id), ['1']);
});

test('nothing from OBS shows nothing', () => {
  assert.deepEqual(visibleObsInputs(undefined, ['Mic']), []);
  assert.deepEqual(visibleObsInputs([], ['Mic']), []);
});

test('hiding an input does not change it', () => {
  const before = JSON.stringify(inputs);
  visibleObsInputs(inputs, ['Music']);
  assert.equal(JSON.stringify(inputs), before);
});
