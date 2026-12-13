# Tenet demo video: storyboard

Preparation for the demo video the owner asked for on 2026-12-12 (PLAN T6.9, DECISIONS T6.9-a). This folder holds
the plan only. **Nothing is recorded yet**: the recording happens after T4.5 and T4.6 are merged, and each scene
below names the other tasks it waits for.

| File | What it is |
|---|---|
| `STORYBOARD.md` (this file) | Scenes, what is on screen, what each scene needs |
| [`SCRIPT.md`](SCRIPT.md) | Narration, line by line, per scene |
| [`tapes/`](tapes) | [VHS](https://github.com/charmbracelet/vhs) tape files for the terminal scenes |
| [`assets/README.md`](assets/README.md) | Every asset the video needs: demo repository, screen recordings, title cards, music |

Rules for this video:

- **Show only real behaviour.** Every terminal scene runs the real `tenet` binary; its output is what SPEC.md
  defines, captured live, never typed in or edited afterwards. Where SPEC.md fixes a text (the failure message of
  §4.3, the `tenet learn` summary and cost lines of §9), the narration may quote it; where it does not (the prompts
  of `tenet review`), the narration describes it without quoting.
- **No real user data.** The demo repository is a small fictional project made for the video (assets README). Its
  Claude Code sessions are made on camera or just before recording, for the video only. No transcript, database or
  `HANDOFF.md` from the demo is committed (R-GIT-3).
- **No secret on screen.** The LLM key is set in the environment before recording starts and never typed, printed or
  shown. The user config file is never opened on screen.
- **v1 only.** Nothing marked v2 in REQUIREMENTS.md §3 is shown or promised.

## Length and format

About 3 minutes. 1920×1080, 30 fps. Terminal scenes are VHS recordings (tapes in `tapes/`); the AI tool scenes are
screen recordings of Claude Code in a terminal (assets README); the title and diagram cards are still images.

## Status of the scenes

"Ready" means every task the scene needs is merged on `main` as of 2026-12-13. A scene is recorded only when its
status is ready.

| # | Scene | Kind | Needs (PLAN tasks) | Status |
|---|---|---|---|---|
| 1 | The problem | Title card | — | Ready |
| 2 | Set up: `tenet init`, `tenet doctor` | VHS `01-init.tape` | T1.15, T1.16 (merged); install from a release channel needs T6.1, T6.4 (until then a local build) | Ready (local build) |
| 3 | Capture: the developer corrects the AI | Screen recording | Phase 1 capture, T2.4 (merged) | Ready |
| 4 | Learn: `tenet learn` | VHS `02-learn.tape` | T3.7 (full chain to stored candidates) | Waits for T3.7 |
| 5 | Approve: `tenet review` | VHS `03-review.tape` | T3.9 (review; also writes the rule test file and the AGENTS.md block) | Waits for T3.9 |
| 6 | The rule is a file | VHS `04-rule.tape` | T3.9 (to create the rule), T3.3, T3.10 (merged) | Waits for T3.9 |
| 7 | Enforce in Claude Code | Screen recording | T4.1, T4.2, T4.3, T4.4, T4.6 | Waits for T4.1–T4.4, T4.6 |
| 8 | Block at commit and in CI | VHS `05-commit.tape` | T4.5, T4.6, T4.9 (`tenet rule mode`); the pull request annotations shot also needs T4.11 | Waits for T4.5, T4.6, T4.9 (T4.11 for the PR shot) |
| 9 | Clean exit: `tenet uninstall` | VHS `06-uninstall.tape` | T1.17 (merged) | Ready |
| 10 | Close | Diagram card | README diagram (this task) | Ready |

Optional, only if the cut runs short and the tasks are merged: the bypass guard denying `git commit --no-verify`
in Claude Code (T4.7, SPEC §7.16), and a fix shown in the failure message (`Fix:` line; T3.12, T4.15, SPEC §4.3).
Model profiles and the handoff (phase 5) are left out of this video.

## Scenes

### 1. The problem (0:00–0:15)

- **On screen:** title card "Tenet", then a card with one sentence: an AI model keeps making the same mistake the
  team has corrected before.
- **Point:** corrections today are lost; the next session, or the next model, repeats the mistake.

### 2. Set up (0:15–0:35) — `tapes/01-init.tape`

- **On screen:** the fictional demo repository (`git log --oneline` shows a few commits). `tenet init` creates
  `.tenet/`, the repo config, the AGENTS.md block, the Claude Code hook entries and the git hooks, and ends with the
  trust notice (SPEC §7.11). `tenet doctor` prints one `ok`/`warn`/`fail` line per check (SPEC §7.14).
- **Point:** one command; hooks with their own timeouts; nothing leaves the machine.
- **Note:** recorded with the user config already set to an LLM provider, so doctor's LLM check is `ok` (it never
  prints the key). If `doctor` shows a `warn` or `fail` line during recording, fix the setup and record again; do
  not edit the output.

### 3. Capture: the developer corrects the AI (0:35–1:05) — screen recording

- **On screen:** Claude Code in the demo repository. The developer asks for a new route (for example "add a GET
  /orders/:id route"). The AI writes it in `src/routes/` and calls the database client directly. The developer,
  by hand in the editor, moves the query into `src/repositories/` and calls that from the route, then commits.
- **Point:** the developer said nothing to the AI. Tenet's hooks recorded the AI's edit and the commit; the
  difference between the AI's final lines and the committed lines is a **silent correction** (SPEC §7.2).
- **Off camera:** the same kind of correction is made in **two more separate Claude Code sessions** (different
  routes), because a rule is proposed only after 3 independent corrections from different sessions (SPEC §7.4).
  The video shows one and says there were three. The developer must make each fix by hand, not ask the AI to do
  it: a change the AI writes itself is not a silent correction (SPEC §7.2 `AiAuthoredFilter`).

### 4. Learn (1:05–1:25) — `tapes/02-learn.tape` (waits for T3.7)

- **On screen:** `tenet learn`. It finds the corrections, clusters them, writes an ast-grep rule, validates it
  against the before and after code, backtests it on git history, and stores a candidate. It ends with the summary
  line and the LLM usage line (SPEC §9, §9.1).
- **Point:** this is the only step that calls an LLM, on the developer's own provider. Inputs are redacted first.
- **Note:** the demo repo config sets `learning.auto: false`, so `learn` runs on camera instead of in the
  background after each commit (assets README). The generated rule id, summary and message come from the model and
  may differ from the ones in this storyboard; scenes 6 and 8 use the real ones (see the tapes).

### 5. Approve (1:25–1:45) — `tapes/03-review.tape` (waits for T3.9)

- **On screen:** `tenet review` shows the candidate: summary, rationale, the check, the corrections it came from,
  the backtest evidence (past catches with commit ids, current hits) and any conflicts (SPEC §7.7). The developer
  approves.
- **Point:** nothing is enforced without a developer's approval. A new rule starts in `warn` mode
  (`rules.initial_mode`).

### 6. The rule is a file (1:45–2:00) — `tapes/04-rule.tape` (waits for T3.9)

- **On screen:** `cat .tenet/rules/<id>.yml` (fields of SPEC §5.3: summary, rationale, mode, learned_from,
  backtest, approved_by, approved_at, check, message); `tenet rule test` passes (SPEC §5.4); the AGENTS.md managed
  block lists the rule (SPEC §5.5).
- **Point:** rules are plain files, committed and reviewed in pull requests like code.

### 7. Enforce in Claude Code (2:00–2:25) — screen recording (waits for T4.1–T4.6)

- **On screen:** a new Claude Code session (a different model is a plus, to show "any model"). The developer asks
  for another route; the AI writes the database call in the route again. Right after the edit, the PostToolUse
  hook returns the failure message to the model (SPEC §4.2: exit 2, message on stderr), in the format of SPEC §4.3:

  ```
  tenet: 1 rule broken
  [db-via-repository] src/routes/payments.ts:14
    Database access belongs in src/repositories/. Move this call into a repository
    function and call that from the route.
  ```

  (id, file, line and message will be the real ones.) The AI moves the query into the repository.
- **Point:** the check is plain code, no LLM, under 2 seconds; only lines the edit changed are reported (SPEC §7.8).
- **Note:** SPEC §3.2 records that a model may decline to act on hook feedback. If the model does not fix the code
  in a take, record another take; never stage or edit the result. The model-facing message has no "False alarm?"
  line (SPEC §4.3).

### 8. Block at commit and in CI (2:25–2:45) — `tapes/05-commit.tape` (waits for T4.5, T4.6, T4.9)

- **On screen:** `tenet rule mode <id> block` (a developer promotes the rule; Tenet never does). A staged file that
  breaks the rule: `git commit` is stopped by the pre-commit hook with the failure message, which ends each block
  with `False alarm? tenet wrong <violation-id> --reason mismatch|not-wanted` (SPEC §4.3). The same change run as
  CI runs it, `tenet check --changed --ci --format github`, prints a GitHub `::error` workflow command for the
  block-mode violation (SPEC §2) and exits 1 (SPEC §4.2). After the fix, the commit goes through.
- **Optional shot (needs T4.11):** the same violation as an annotation on a pull request of the demo repository.
  Pushing the demo repository to GitHub is outward-facing and needs the owner (AGENTS.md §6).
- **Point:** the same rule, the same answer, in the AI tool, at commit and in CI.

### 9. Clean exit (2:45–2:55) — `tapes/06-uninstall.tape`

- **On screen:** `tenet uninstall` removes the hook entries, git hook lines and the AGENTS.md block, and keeps the
  rule files and configs (SPEC §7.15). `ls .tenet/rules` shows the rule still there.
- **Point:** easy to remove; the rules stay yours.

### 10. Close (2:55–3:05)

- **On screen:** the "How it works" diagram from `README.md`, then the repository URL card (owner supplies it).
- **Point:** learns from your corrections; you approve; plain code enforces on every model.
