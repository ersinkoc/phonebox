// Panel handling of computer-origin notifications: shown (toast/chime/vibration/widget) for the session,
// never persisted on the phone (Q1->A, D12).
const { test, expect } = require('@playwright/test');

// Load a panel with a Notifications (inbox) widget and wait for the push store to be ready
async function openPanel(page, widgets) {
  await page.goto('/panel/style.css');
  await page.evaluate((widgets) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false },
      rules: [],
      shortcuts: [],
      display: { language: 'en', theme: 'default', idleReturnSec: 0, notifySound: false },
      pages: [{
        id: 'one',
        title: 'One',
        enabled: true,
        widgets: widgets.map((w, i) => ({ id: 'w' + i, type: w.type, x: i * 6, y: 0, w: w.w || 6, h: w.h || 4, ...w })),
      }],
    }));
  }, widgets);
  await page.goto('/panel/');
  await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).pushVersion)).not.toBeNull();
  // clear any previous toast by hiding it
  await page.evaluate(() => { const el = document.getElementById('toast'); if (el) el.className = 'toast'; });
}

test('a computer-origin notification is shown but not stored', async ({ page }) => {
  await openPanel(page, [{ type: 'inbox' }]);
  const inbox = page.locator('.w-inbox');
  await expect(inbox).toBeVisible();

  // Send a computer-origin notification
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { title: 'Test Computer', text: 'Hello from computer', source: 'computer' } });
  });

  // Toast should appear
  await expect(page.locator('#toast')).toBeVisible();
  // Inbox widget should show it
  await expect(inbox.locator('.ib-i')).toHaveCount(1);
  await expect(inbox.locator('.ib-i').locator('b')).toHaveText('Test Computer');
  // localStorage should NOT have it
  await expect.poll(async () => page.evaluate(() => JSON.parse(localStorage.getItem('notes') || '[]'))).toEqual([]);

  // Send a normal (webhook) notification
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { title: 'Webhook Note', text: 'From webhook', source: 'webhook' } });
  });

  // Both should appear in the widget
  await expect(inbox.locator('.ib-i')).toHaveCount(2);
  // But only the webhook one should be persisted
  const stored = await page.evaluate(() => JSON.parse(localStorage.getItem('notes') || '[]'));
  expect(stored).toHaveLength(1);
  expect(stored[0].title).toBe('Webhook Note');
  expect(stored[0].transient).toBeUndefined();
});

test('clearing the inbox removes all notifications including transient ones', async ({ page }) => {
  await openPanel(page, [{ type: 'inbox' }]);

  // Add a normal notification
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { title: 'Keep Me', text: 'Normal note' } });
  });

  // Add a computer notification
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { title: 'Computer', text: 'Transient', source: 'computer' } });
  });

  const clearBtn = page.locator('.w-inbox .mini-btn');
  await clearBtn.click();

  // All notifications should be removed from D.notes
  await expect.poll(async () => page.evaluate(async () => {
    const main = await import('/panel/main.js');
    return main.D.notes.length;
  })).toBe(0);

  // Storage should be empty (all non-transient notes cleared)
  await expect.poll(async () => page.evaluate(() => JSON.parse(localStorage.getItem('notes') || '[]'))).toEqual([]);
});

test('computer notifications with no title use text as title', async ({ page }) => {
  await openPanel(page, [{ type: 'inbox' }]);

  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { text: 'Only text', source: 'computer' } });
  });

  const inbox = page.locator('.w-inbox');
  await expect(inbox.locator('.ib-i').locator('b')).toHaveText('Only text');
  await expect.poll(async () => page.evaluate(() => JSON.parse(localStorage.getItem('notes') || '[]'))).toEqual([]);
});

test('persisted notes are not evicted by computer notifications', async ({ page }) => {
  await openPanel(page, [{ type: 'inbox' }]);

  // Add 25 persisted notifications
  for (let i = 0; i < 25; i++) {
    await page.evaluate(async (i) => {
      const main = await import('/panel/main.js');
      main.handleEvent({ kind: 'notify', data: { title: `Persisted ${i}`, text: `Note ${i}` } });
    }, i);
  }

  // Add 10 computer notifications (transient)
  for (let i = 0; i < 10; i++) {
    await page.evaluate(async (i) => {
      const main = await import('/panel/main.js');
      main.handleEvent({ kind: 'notify', data: { title: `Computer ${i}`, text: `Transient ${i}`, source: 'computer' } });
    }, i);
  }

  // Add one more persisted notification to test the cap
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { title: 'Important Persisted', text: 'Should not be evicted' } });
  });

  // Check that persisted notes are in storage (up to 30)
  const stored = await page.evaluate(() => JSON.parse(localStorage.getItem('notes') || '[]'));
  expect(stored.length).toBeLessThanOrEqual(30);
  
  // Check that the important persisted note is in storage
  const importantStored = stored.find(n => n.title === 'Important Persisted');
  expect(importantStored).toBeDefined();
  
  // Check that computer notifications are not in storage
  for (let i = 0; i < 10; i++) {
    expect(stored.find(n => n.title === `Computer ${i}`)).toBeUndefined();
  }

  // Check that all 26 persisted notes are in memory (D.notes)
  const inMemoryNotes = await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    return main.D.notes.map(n => ({ title: n.title, transient: n.transient }));
  });
  
  // All 26 persisted notes should be in memory (not evicted by transient cap)
  const persistedInMemory = inMemoryNotes.filter(n => !n.transient);
  expect(persistedInMemory.length).toBe(26);
  
  // Verify all persisted note titles are present
  const expectedPersistedTitles = Array.from({ length: 25 }, (_, i) => `Persisted ${i}`).concat(['Important Persisted']);
  const actualPersistedTitles = persistedInMemory.map(n => n.title).sort();
  expect(actualPersistedTitles).toEqual(expectedPersistedTitles.sort());
  
  // The important note should be in memory
  expect(persistedInMemory.find(n => n.title === 'Important Persisted')).toBeDefined();
  
  // Computer notifications should be in memory (transient, capped at 30)
  const transientInMemory = inMemoryNotes.filter(n => n.transient);
  expect(transientInMemory.length).toBe(10);
});

test('transient notes are not persisted', async ({ page }) => {
  await openPanel(page, [{ type: 'inbox' }]);

  // Add a computer notification
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { title: 'Transient Note', text: 'Should not persist', source: 'computer' } });
  });

  // Check storage is empty
  await expect.poll(async () => page.evaluate(() => JSON.parse(localStorage.getItem('notes') || '[]'))).toEqual([]);

  // Add a normal notification
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { title: 'Persisted Note', text: 'Should persist' } });
  });

  // Check that only the persisted note is in storage
  const stored = await page.evaluate(() => JSON.parse(localStorage.getItem('notes') || '[]'));
  expect(stored).toHaveLength(1);
  expect(stored[0].title).toBe('Persisted Note');
});
