# Pi and Gentle Shell permission prompts on the phone

Addon (not a provider): a Pi extension PhoneBox installs into the agent folder so a dangerous tool call
waits for Allow / Deny on the phone. Fail-open: no phone, no answer or PhoneBox closed, the call goes on.

## Specs

S1. «Me gustaria añadir un "hook" igual que tienen los otros providers tipo Codex, Anthropic, etc...Pero para Pi/Gentle-shell. Es viable?»
S2. «1. Fail-open -> Entiendo que si no toco nada en el movil continua, cierto?»
S3. «2. Solo las peligrosas»
S4. «3. No es un proveedor, es una opcion/funcion para Pi y Gentle-shell, un addon por asi decirlo que permita gestionar eso desde el movil.»
S5. «Es esto que aparece ya en general para Codex o Claud, pero para Pi/Gentle-shell» — the controls belong in
Settings › "AI coding agent permission prompts" (settings.html), next to Codex / Claude Code / Cursor / WorkBuddy.

## Tasks

| ID | Specs | Route | Commit |
|---|---|---|---|
| T1 | S1-S4 | inline | `feat(agent): ask the phone before Pi runs a dangerous tool` |
| T2 | S1, S4, S5 | inline | `feat(settings): install the Pi approval hook from the settings page` |
| T3 | S1 | inline | `docs(guide): document the Pi and Gentle Shell approval hook` |

Scope decisions (S2-S4):
- Fail-open: `PiHook.HandleAsync` returns `null` unless the phone says Deny. The extension also returns nothing
  when the request fails, so a closed PhoneBox never blocks Pi.
- Only dangerous tools: `bash`, `write`, `edit`. `read` and the rest never reach the phone.
- Addon, not a provider: no new AI-sessions source, no widget row, no `sessions` change. Two switches on the
  existing permission-prompt card (`pi.phoneApprovals`, `gentleShell.phoneApprovals`) and one install button that
  writes `phonebox-approvals.ts` into each existing agent folder.

## Log

L1. «Me gustaria añadir un "hook" igual que tienen los otros providers tipo Codex, Anthropic, etc...Pero para Pi/Gentle-shell. Es viable?»
L2. «1. Fail-open -> Entiendo que si no toco nada en el movil continua, cierto? / 2. Solo las peligrosas / 3. No es un proveedor, es una opcion/funcion para Pi y Gentle-shell, un addon por asi decirlo que permita gestionar eso desde el movil.»
L3. «Es esto que aparece ya en general para Codex o Claud, pero para Pi/Gentle-shell» (screenshot of Settings › AI coding agent permission prompts).
L4. Evidence (Pi 1.7.0 docs/extensions.md): `tool_call` can block (`:364`, `:987` `{ block: true, reason }`), handlers are async (`:993`), extensions load from `~/.pi/agent/extensions/` (`:9`, `:131`), `toolName` is `bash`/`write`/`edit` (`:994`).
L5. Work done inline on `feat/pi-phone-approvals`: `69d9e1e` (hook + tests + routes + config), `c4a73ec` (settings page + i18n), `feb9be3` (guide). `dotnet test agent/PhoneBox.Agent.Tests`: 3961 passed, 0 failed. The branch is based on the fork's main because it carries the Gentle Shell work from #883, so the diff against upstream/main is larger than the Pi change alone; publish as one PR over that base.
L6. Live test on the user's machine found two defects, both fixed and pinned: (a) the extension parsed Claude Code's `hookSpecificOutput.decision` while this endpoint answers `{ block: true }`, so a Deny never blocked (`48ce904`); (b) `Targets()` followed this process's inherited `PI_CODING_AGENT_DIR`, so Install wrote Gentle Shell's folder under Pi's label and left `~/.pi/agent` stale (`8f0`-series, `TargetsIgnoreTheEnvironmentOfThisProcess`). Fail-open, the phone card with the right label, and Allow all worked live; timeout (90 011 ms) left the command running as specified.
L7. Rebased onto `upstream/main` after #896 landed; the four Gentle Shell commits left the branch. Publishing: `feat/pi-phone-approvals-v2` (the harness blocks a force push, so the old fork branch keeps its pre-rebase history) and PR #904. The dictionaries must stay complete, so the two switches and the hint are translated into the other 23 languages. `dotnet test` 4192 passed; the full `npx playwright test` run reported 10 failures caused by parallel contention — each of those specs passes alone, on this branch and on `upstream/main` alike (73 passed both).
