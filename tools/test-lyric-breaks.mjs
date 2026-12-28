import assert from 'node:assert/strict';
import { parseLrc, lyricAt, addWordTimes, parsePlayerOffsets, offsetFor } from '../android/app/src/main/assets/www/widgets/lyric-timing.js';
import { instrumentalGap, breakContext } from '../android/app/src/main/assets/www/widgets/lyric-breaks.js';

const lines = parseLrc('[00:02]First\n[00:05]\n[00:06][Instrumental]\n[00:10]Second\n[00:15]\n[00:15.40]Third');
function cue(pos) {
  const at = lyricAt(lines, pos);
  return { lines, pos, at, line: lines[at], next: lines[at + 1]?.ms ?? 30000 };
}
for (const [ms, expected] of [[0,true],[1999,true],[2000,false],[5000,true],[6100,true],[9999,true],[10000,false],[15000,false],[15400,false],[22000,true],[30000,false]]) {
  assert.equal(instrumentalGap(cue(ms)), expected, String(ms));
}
assert.deepEqual(breakContext(cue(5500)), ['First','Second']);
assert.deepEqual(breakContext(cue(22000)), ['Third','']);
assert.equal(instrumentalGap(null), false);
assert.equal(instrumentalGap({instrumental:true}), true);
addWordTimes(lines,[{at:2000,pieces:[{at:2000,text:'First'},{at:3200,text:''}]}]);
assert.equal(instrumentalGap(cue(3199)),false);
assert.equal(instrumentalGap(cue(3200)),true);
assert.equal(offsetFor(parsePlayerOffsets(['Player=250']), 'player', 0),250);
console.log('PASS instrumental timing, context, markers, offsets and word endings');
