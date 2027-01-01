const { test, expect } = require('@playwright/test');

// The hidden-tools option: a tool named in the list never reaches the sessions widget — not the rows,
// not the counters. With the option empty, nothing is hidden. Hiding WorkBuddy hides the whole of it:
// its light, its day card, its edition bar and its history fold, and leaves its question cards out of
// the summary's count.
async function load(page, options, cfgExtra) {
  await page.goto('/panel/');
  await page.evaluate(([options, cfgExtra]) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      ...cfgExtra,
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 7, h: 6, options }] }],
    }));
  }, [options, cfgExtra || {}]);
  await page.reload();
}

const setWork = (page, sessions, patch) => page.evaluate(async ([list, patch]) => {
  const { D, emit, agentClock } = await import('/panel/main.js');
  window.onAppPause(true); // the demo's own feed stays out of it: its next poll would replace these rows
  const now = agentClock();
  D.work = {
    sessions: list.map((s) => ({ ...s, since: now - 60_000, startedAt: now - 120_000 })),
    github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
    workbuddy: { installed: false, approvals: false, sessions: false },
    ...patch,
  };
  emit('work');
}, [sessions, patch || {}]);

const claudeRow = { id: 'claude:1', tool: 'claude', name: 'hidden-claude-check', project: 'hiddenproj', status: 'busy', waitingFor: null, model: 'm' };
const codexRow = { id: 'codex:2', tool: 'codex', name: 'visible-codex-check', project: 'visibleproj', status: 'busy', waitingFor: null, model: 'm' };
const wbRow = { id: 'workbuddy:1', tool: 'workbuddy', name: 'hidden-wb-check', project: 'wbproj', status: 'busy', waitingFor: null, model: 'm' };
// A machine running both WorkBuddy editions, with the day card the agent fills in.
const wbFrame = {
  today: { tasksDone: 3, files: 4, additions: 100, deletions: 10, live: 1 },
  workbuddy: { installed: true, approvals: true, sessions: true, editions: ['cn', 'global'] },
};
const wbCfg = { workBuddy: { sessions: true, showProgress: true, phoneApprovals: false, onlyWhenAway: false } };
const counts = (page) => page.locator('.s-count b').allTextContents();

test('a hidden tool never reaches the list', async ({ page }) => {
  await load(page, { hiddenTools: ['claude'] });
  await setWork(page, [claudeRow, codexRow]);
  await expect(page.locator('.s-list')).toContainText('visibleproj');
  await expect(page.locator('.s-list')).not.toContainText('hiddenproj');
});

test('with the option empty nothing is hidden', async ({ page }) => {
  await load(page, {});
  await setWork(page, [claudeRow, codexRow]);
  await expect(page.locator('.s-list')).toContainText('hiddenproj');
  await expect(page.locator('.s-list')).toContainText('visibleproj');
});

test('the summary counts the sessions left, not the ones hidden', async ({ page }) => {
  await load(page, { layout: 'summary', hiddenTools: ['claude'] });
  await setWork(page, [{ ...claudeRow, id: 'claude:1' }, { ...claudeRow, id: 'claude:2' }, codexRow]);
  // two claude chats run and one codex chat runs: the counters name the one left, not the three fed
  expect(await counts(page)).toEqual(['1', '0', '0']);
});

test('with only hidden sessions there is no session to show, and the widget hides itself', async ({ page }) => {
  await load(page, { autoHide: true, hiddenTools: ['claude'] });
  await setWork(page, [claudeRow]);
  await expect(page.locator('.w-sessions')).toBeHidden();
  // a session that is not hidden is a session: the widget comes back
  await setWork(page, [claudeRow, codexRow]);
  await expect(page.locator('.w-sessions')).toBeVisible();
});

test('WorkBuddy shown keeps its light, its day card, its edition bar and its history', async ({ page }) => {
  await load(page, {}, wbCfg);
  await setWork(page, [wbRow, codexRow], wbFrame);
  await expect(page.locator('.w-sessions .wb-light')).toBeVisible();
  await expect(page.locator('.wb-today')).not.toBeEmpty();
  await expect(page.locator('.wb-editions')).toBeVisible();
  await expect(page.locator('.wb-history-toggle')).toBeVisible();
});

test('hiding WorkBuddy hides its light, its day card, its edition bar and its history', async ({ page }) => {
  await load(page, { hiddenTools: ['workbuddy'] }, wbCfg);
  await setWork(page, [wbRow, codexRow], wbFrame);
  await expect(page.locator('.s-list')).not.toContainText('wbproj');
  // the light would be judged from rows the widget is not showing: it goes, rather than claim "all clear"
  await expect(page.locator('.w-sessions .wb-light')).toBeHidden();
  await expect(page.locator('.wb-today')).toBeEmpty();
  await expect(page.locator('.wb-editions')).toBeHidden();
  await expect(page.locator('.wb-history-toggle')).toBeHidden();
});

test("a hidden WorkBuddy's question cards leave the Needs input count", async ({ page }) => {
  await load(page, { layout: 'summary', hiddenTools: ['workbuddy'] }, wbCfg);
  // a WorkBuddy question names no session: with the tool shown it is counted, without a row (see the summary spec)
  await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    m.approvals.push({ id: 'wbq1', source: 'WorkBuddy', session: '' });
  });
  await setWork(page, [wbRow, codexRow]);
  // the hidden chat and its question are both out: one codex chat runs, nothing needs input
  expect(await counts(page)).toEqual(['1', '0', '0']);
});
