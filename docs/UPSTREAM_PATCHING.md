# Carrying PhoneBox fixes onto a new upstream release

This repository keeps local repair work as commits based on an exact upstream tag. That makes each release's
differences inspectable and lets a later release replay the fixes instead of reapplying ad hoc file edits.

## Current baseline

- Upstream repository: `ersinkoc/phonebox`
- Baseline: `v0.10.10` (`e209c73a74ea16be812259cf8605d1db723b6303`)
- Local repair branch: `codex/phonebox-upstream-fixes`
- Upstreamable repair commit: `4902ce9` (`fix: repair PhoneBox GPU CPU and touch behavior`)
- Keep local Android package identity and signing settings out of upstream fixes. The official package remains
  `net.oxog.phonebox.deskpanel`; this computer's parallel install uses
  `net.oxog.phonebox.deskpanel.scrollfix` and the launcher name `PhoneBox 修复版`.

## When upstream publishes a new tag

1. Fetch tags and read the new tag's release notes. Record the old and new tag names and commit IDs.
2. Start from the new upstream tag in a clean worktree. Replay only the upstreamable repair commits:

   ```powershell
   git fetch origin --tags
   git worktree add ..\phonebox-upstream-next v0.10.11
   cd ..\phonebox-upstream-next
   git switch -c codex/phonebox-v0.10.11-fixes
   git cherry-pick <upstreamable-fix-commit-1> <upstreamable-fix-commit-2>
   ```

3. Resolve conflicts by comparing the old and new upstream implementations, not by copying old files wholesale.
   Keep local package IDs, signing material, machine-specific paths, and generated artifacts out of those commits.
4. Run the focused Agent tests, UI tests for GPU choice/details and process gestures, release checks, and Android lint/build.
   Then run the full checks listed in `CONTRIBUTING.md` and inspect `git diff v0.10.11...HEAD`.
5. Deploy to the computer and the repair APK separately. Keep the official Android package installed; verify both package
   IDs and the installed version after updating the repair build.
6. Submit the clean upstream commits as reviewable pull requests. Keep machine-specific distribution adjustments in a
   separate local-only commit or ignored local Gradle configuration.

## Patch inventory for this repair line

- GPU identity: normalize optional vendor prefixes only for cross-source matching; preserve multiple same-model cards
  from one source.
- GPU widgets: provide an in-widget selector, display metrics from the selected card, and open that card's details on
  double-click.
- CPU monitoring: parse LibreHardwareMonitor package and per-core readings for CPU details.
- Touch input: keep vertical process-list scrolling and horizontal page swipes working together.
- Other panel and control fixes: speech input, computer controls, and related widget behavior are tracked in the
  repair commits and their regression tests.

For this computer's hardware expectations and operational checks, see the Obsidian note
`PhoneBox安装、配对与本机监控问题排查总结.md`.
