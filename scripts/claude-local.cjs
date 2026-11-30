// Receives Claude Code's local hook or status-line JSON on stdin. Only the selected
// usage fields or a short project label and fixed alert text go to PhoneBox.
const http = require('node:http');
const path = require('node:path');

function post(route, value) {
  const body = JSON.stringify(value);
  const localPort = Number(process.env.PHONEBOX_LOCAL_TEST_PORT || 8765);
  if (!Number.isInteger(localPort) || localPort < 1024 || localPort > 65535) return;
  const req = http.request({
    hostname: '127.0.0.1', port: localPort, path: route, method: 'POST', agent: false,
    headers: { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(body) }
  }, res => res.resume());
  req.setTimeout(350, () => req.destroy());
  req.on('error', () => {});
  req.end(body);
}

function quota(data) {
  const selected = {};
  for (const name of ['five_hour', 'seven_day']) {
    const candidate = data.rate_limits?.[name];
    if (Number.isFinite(candidate?.used_percentage) && candidate.used_percentage >= 0 &&
        candidate.used_percentage <= 100 && Number.isSafeInteger(candidate.resets_at)) {
      selected[name] = { used_percentage: candidate.used_percentage, resets_at: candidate.resets_at };
    }
  }
  const labels = [];
  if (selected.five_hour) labels.push('5h ' + selected.five_hour.used_percentage.toFixed(0) + '%');
  if (selected.seven_day) labels.push('7d ' + selected.seven_day.used_percentage.toFixed(0) + '%');
  if (labels.length) {
    process.stdout.write(labels.join('  ·  ') + '\n');
    post('/api/claude/local-quota', selected);
  }
}

function session(data) {
  const question = ['AskUserQuestion', 'ExitPlanMode'].includes(data.tool_name);
  let status;
  let reason;
  switch (data.hook_event_name) {
    case 'SessionStart': case 'Stop': status = 'idle'; break;
    case 'UserPromptSubmit': case 'PostToolUse': case 'PostToolUseFailure': status = 'busy'; break;
    case 'PreToolUse': if (question) { status = 'waiting'; reason = 'input'; } break;
    case 'PermissionRequest': status = 'waiting'; reason = question ? 'input' : 'permission'; break;
    case 'Notification':
      if (data.notification_type === 'elicitation_response') status = 'busy';
      else if (['elicitation_dialog', 'elicitation_url_dialog', 'agent_needs_input'].includes(data.notification_type)) {
        status = 'waiting'; reason = 'input';
      }
      break;
    case 'StopFailure': status = 'waiting'; reason = 'failed'; break;
    case 'SessionEnd': status = 'ended'; break;
  }
  if (!status || typeof data.session_id !== 'string' || !/^[A-Za-z0-9_-]{8,80}$/.test(data.session_id)) return;
  let project = typeof data.cwd === 'string' ? path.win32.basename(data.cwd.trim()) : '';
  project = project.replace(/[\p{Cc}\p{Cf}<>]/gu, '').slice(0, 60);
  post('/api/claude/local-session', { id: data.session_id, status, reason, project });
}

let size = 0;
const chunks = [];
process.stdin.on('data', chunk => {
  size += chunk.length;
  if (size <= 2 * 1024 * 1024) chunks.push(chunk);
  else process.stdin.destroy();
});
process.stdin.on('error', () => {});
process.stdin.on('end', () => {
  if (!size || size > 2 * 1024 * 1024) return;
  try {
    const data = JSON.parse(Buffer.concat(chunks).toString('utf8'));
    if (!data || typeof data !== 'object') return;
    if (process.argv[2] === 'quota') quota(data);
    if (process.argv[2] === 'attention') session(data);
  } catch { /* A missing local agent and bad input must never block Claude Code. */ }
});
