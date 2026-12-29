const { test, expect } = require('@playwright/test');

// The hidden-tools option: a tool named in the list never reaches the sessions widget — not the rows,
// not the counters. With the option empty, nothing is hidden.
async function load(page, options) {
  await page.goto('/panel/');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 7, h: 6, options }] }],
    }));
  }, options);
  await page.reload();
}

const setWork = (page, sessions) => page.evaluate(async (list) => {
  const { D, emit, agentClock } = await import('/panel/main.js');
  window.onAppPause(true); // the demo's own feed stays out of it: its next poll would replace these rows
  const now = agentClock();
  D.work = {
    sessions: list.map((s) => ({ ...s, since: now - 60_000, startedAt: now - 120_000 })),
    github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
    workbuddy: { installed: false, approvals: false, sessions: false },
  };
  emit('work');
}, sessions);

const claudeRow = { id: 'claude:1', tool: 'claude', name: 'hidden-claude-check', project: 'hiddenproj', status: 'busy', waitingFor: null, model: 'm' };
const codexRow = { id: 'codex:2', tool: 'codex', name: 'visible-codex-check', project: 'visibleproj', status: 'busy', waitingFor: null, model: 'm' };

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