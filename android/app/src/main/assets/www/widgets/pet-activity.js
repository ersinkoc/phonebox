// What the AI is doing right now, for the Pet widget: reading, searching, working, testing, thinking, or a
// test result / failed tool for a few seconds. Claude Code tells it through its hooks (the agent keeps the last one
// in the push store as "ai-activity"); Codex, Antigravity and the rest through the last tool their session used.
// Pure functions, no DOM.

export const ACTIVITY_KEY = 'ai-activity';
export const RESULT_MS = 4000;          // how long a test result or a failed tool shows before it goes back to thinking
const STALE_MS = 10 * 60_000;           // a Claude activity older than this says nothing any more
const BUSY = new Set(['busy', 'shell']);
const RESULTS = new Set(['tests_ok', 'tests_fail', 'error']);
const KNOWN = new Set(['thinking', 'reading', 'searching', 'working', 'testing', ...RESULTS]);

// tool names as Claude Code, Codex, Antigravity, Cursor and Gemini write them, lower case
const READING = new Set(['read', 'glob', 'grep', 'ls', 'notebookread', 'read_file', 'view_file', 'view_image',
  'list_dir', 'list_directory', 'grep_search', 'find_by_name', 'codebase_search', 'search_files', 'read_many_files',
  'view_file_outline', 'view_code_item', 'read_terminal']);
const SEARCHING = new Set(['websearch', 'webfetch', 'web_search', 'search_web', 'web_fetch', 'read_url_content',
  'fetch', 'google_web_search', 'browser_subagent']);
const THINKING = new Set(['update_plan', 'update_steps', 'todowrite', 'todo_write', 'send_message', 'task_boundary',
  'notify_user', 'exitplanmode']);

/** The activity a tool name stands for: reading, searching, thinking, or working (anything that changes things). */
export function toolActivity(name) {
  const n = typeof name === 'string' ? name.toLowerCase() : '';
  if (!n) return 'thinking';
  if (READING.has(n)) return 'reading';
  if (SEARCHING.has(n)) return 'searching';
  if (THINKING.has(n)) return 'thinking';
  return 'working';
}

/**
 * What the AI is doing: { act, tool } or null when nothing works. [sessions]: the agent's session list (status, tool,
 * lastTool, since); [pushed]: the "ai-activity" push item ({ data: { value, tool }, at }) or undefined.
 */
export function aiActivity(sessions, pushed, now = Date.now()) {
  const list = Array.isArray(sessions) ? sessions.filter((s) => s && BUSY.has(s.status)) : [];
  const d = pushed && typeof pushed.data === 'object' ? pushed.data : null;
  const v = d && typeof d.value === 'string' ? d.value : null;
  const at = typeof pushed?.at === 'number' ? pushed.at : 0;
  const tool = d && typeof d.tool === 'string' ? d.tool : 'claude';
  // a result shows even when the turn ended right after it
  if (v && RESULTS.has(v) && now - at < RESULT_MS) return { act: v, tool };
  if (v && KNOWN.has(v) && now - at < STALE_MS && list.some((s) => s.tool === tool)) return { act: RESULTS.has(v) ? 'thinking' : v, tool };
  // the others: the busy session that moved last, by its last tool
  const others = list.filter((s) => s.tool !== tool || !v).sort((a, b) => (b.since || 0) - (a.since || 0));
  if (others.length) return { act: toolActivity(others[0].lastTool), tool: others[0].tool || '' };
  return list.length ? { act: 'thinking', tool: list[0].tool || '' } : null;
}
