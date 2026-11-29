# PR 904 review fixes

Review fixes for `feat/pi-phone-approvals-v2` (Pi and Gentle Shell phone approvals), from ersinkoc's
CHANGES_REQUESTED review (pullrequestreview-6104610420) and CodeRabbit's nine remaining threads.

## Specs

S1 (Pi card fields). The phone card for Pi's `write` and `edit` must show Pi's real fields, not raw JSON:
`write {path, content}` → path plus the first lines of content (Claude's `Write` shape); `edit
{path, edits:[{oldText,newText}]}` → path plus the new texts (Claude's `Edit` shape, `new_string`). Removed
text (`oldText`) is never shown. `PiHookTests` posts Pi's real field names.

S2 (Pi folder). Decision: honour `PI_CODING_AGENT_DIR`, as the session reader does. `PiHook.Targets` resolves
Pi's folder with `SessionMonitor.PiAgentDir(piAgentDir ?? Environment.GetEnvironmentVariable("PI_CODING_AGENT_DIR"))`,
so a custom Pi folder gets the hook. When that folder is also Gentle Shell's, the single target is labelled
`Gentle Shell` and settles by Gentle Shell's switch, exactly as `PiSources` (`SessionMonitor.Pi.cs:206-218`)
labels the shared sessions root. `docs/GUIDE.md`, `PRIVACY.md` and `CHANGELOG.md` then name both folders and stay
correct; the `PI_CODING_AGENT_DIR/extensions` parenthetical is verified, not removed.

S3 (no folder). Install with neither agent folder present fails. `PiHook.ConfigureAll(install: true, ...)` returns
an error that names both agent folders it looked in (`~/.pi/agent` or the env-resolved Pi folder, and
`~/.gentle-shell/agent`); `Program.cs:1158` then answers 400 `{ error }` and the settings page shows that text.
Removing stays a success with no folder: there is nothing to delete.

S4 (abort). The extension stops waiting as soon as the Pi call is aborted: the fetch signal is
`AbortSignal.any([AbortSignal.timeout(ms), ctx?.signal].filter(Boolean))`, so Esc in Pi withdraws the card and
the call proceeds.

S5 (privacy row). The Pi row of `PRIVACY.md` states that the command, path and content shown on the card go to
the phone (as the Claude row does); that the extension posts whenever it is installed and PhoneBox runs, and the
agent drops the request while the switch is off; that the answer is `{block, reason}` or nothing, not "one
word"; and that *Remove hook* reaches a running Pi session only after `/reload` or a restart. It does not claim
"Nothing is stored or logged" unless the ask path stops logging prompt metadata.

S6 (wording). The hint names the tools (`bash`, `write`, `edit`) instead of claiming only changing calls are
asked, in every language; the `settings.html` English fallback matches the `en` entry; the CHANGELOG entry
points at the `extensions` subfolders.

S7 (pt-BR). The three new keys in the `pt-BR` dictionary are Brazilian Portuguese ("celular", "arquivo"), not
the Portugal text.

S8 (work log). `odd/tasks/pi-phone-approvals.md` is deleted from the branch.

S9 (settings and leftovers). Both new switches carry `OptInBoolJsonConverter` (`Config.cs:467` and `:481`, pattern
at `Config.cs:473-478`). The "Pi 1.7 or later" requirement is dropped from `docs/GUIDE.md` and `CHANGELOG.md`: the
installed package is 1.7.0 and blocking `tool_call` predates it, so no version number can be stated. The doubled
blank line before `docs/GUIDE.md:591` is gone, and "they stay one entry in AI sessions" is corrected: with #883,
Pi and Gentle Shell each have their own entry when both are on (`SessionMonitor.cs:131-140`).

## Tasks

| ID | Spec | Route | Status |
|----|------|-------|--------|
| T1 | S1, S2 (code), S3, S4 | writer (Pi hook + card fields) | pending |
| T2 | S9 converter | writer (Config) | pending |
| T3 | S5, S6 (CHANGELOG), S8, S2 (docs), S9 leftovers | writer (docs) | pending |
| T4 | S6 (hints), S7 | writer (panel assets) | pending |
| T5 | all | parent review + checks | pending |

## Log

L1 (user, verbatim):
> And this? https://github.com/ersinkoc/phonebox/pull/904#pullrequestreview-6104610420

L2 (ersinkoc review, verbatim):
> Thank you! The safety design holds: the route isn't reachable over Wi-Fi or USB, `RequestGate` covers browsers on the local port, nothing untrusted is written into the generated TypeScript, and the extension blocks only on an explicit Deny. I ran the generated extension against a mock server: every other answer (empty, HTML, 403, `{"block":"true"}`, a stalled body, PhoneBox down) lets the call go ahead, and `read` never makes a request. A few things before merging:
> 1. **The card shows raw JSON for Pi's `write` and `edit`.** Pi sends `write {path, content}` and `edit {path, edits:[{oldText,newText}]}`, but `ClaudeHook.Detail` only knows `file_path`, `content` and `new_string`, so the phone gets `{"path":"/w/.env","content":"API_KEY=…"}` and the whole `edits` array, removed text included. Please map Pi's fields (path → `file_path`, the new texts → `new_string`) so the card looks like Claude's (the path plus a few lines), and write the tests with Pi's real field names; `PiHookTests` uses Claude's, which Pi never sends.
> 2. **`PI_CODING_AGENT_DIR`:** the hook always installs into `~/.pi/agent`, while the session reader honours the variable, so someone with a custom Pi folder sees sessions but never gets prompts, and GUIDE.md says "(or `PI_CODING_AGENT_DIR/extensions`)". Either honour it like the reader does (and, for a folder shared with Gentle Shell, call it Gentle Shell's as `PiSources` does; today the dedupe says Pi's), or document that it isn't followed.
> 3. **Install with neither folder present reports success** ("Hook installed for Pi") without writing anything. Return an error that names the two folders.
> 4. **Esc in Pi:** the extension ignores `ctx.signal`, so after an abort Pi still waits for the full answer time and the card stays on the phone. Use `AbortSignal.any([AbortSignal.timeout(ms), ctx?.signal].filter(Boolean))`.
> 5. **PRIVACY.md:** say that the command, path and content shown on the card go to the phone (like the Claude row); that the extension posts whenever it is installed and PhoneBox runs, and the agent drops the request while the switch is off; that the answer is `{block, reason}` or empty, not "one word"; and that *Remove hook* reaches a running Pi session only after `/reload` or a restart.
> 6. **Wording:** the hint says "only the calls that change something", but every `bash` call is asked (`pwd` too): name the tools (bash, write, edit). Make the English fallback in `settings.html` match the `en` entry, and point the CHANGELOG at the `extensions` subfolders.
> 7. **pt-BR:** the three new strings are the pt-PT text ("telemóvel", "ficheiro"); please write them in Brazilian Portuguese ("celular", "arquivo").
> 8. **Drop `odd/tasks/pi-phone-approvals.md`**, your own work log.
> 9. Smaller: `OptInBoolJsonConverter` on the new switches (CONTRIBUTING asks for normalized settings); "Pi 1.7 or later" only if you've checked it; a doubled blank line in GUIDE.md, and "they stay one entry in AI sessions" no longer holds since Gentle Shell has its own entry (#883).
> Please answer CodeRabbit's ten threads (all but the pt-BR one are right; that one is half right: the values are there, in the wrong variant) and resolve them. Next time, please open an issue first for a feature like this, as CONTRIBUTING.md asks for anything that changes how the phone and the agent talk.
