# Tenet demo video: narration script

Narration for the scenes in [`STORYBOARD.md`](STORYBOARD.md), about 3 minutes at a calm pace (roughly 130 words a
minute). Lines in *italics* are directions, not spoken. Every claim below is defined in REQUIREMENTS.md or SPEC.md;
the reference is given after each line so a reviewer can check it. If SPEC.md changes before recording, check the
lines again.

## 1. The problem (0:00–0:15)

> Your AI coding assistant writes a database call straight into a route. You move it into the repository layer.
> Next week, a new session, maybe a different model, and it does the same thing again.

> Tenet learns your project's rules from those corrections, and enforces them on every model's edits.
> *(README.md and ARCHITECTURE.md, first lines)*

## 2. Set up (0:15–0:35)

*Terminal: `tapes/01-init.tape`.*

> One command sets it up. `tenet init` adds Tenet's hooks to Claude Code and to git, each with its own timeout,
> and a short rules block in AGENTS.md. *(SPEC §3.1, §7.11)*

> `tenet doctor` checks the installation and says how to fix anything that is wrong. *(SPEC §7.14)*

## 3. Capture (0:35–1:05)

*Screen recording: Claude Code writes the route; the developer fixes it by hand and commits.*

> Now I just work. Claude writes the new route and calls the database directly. I don't argue in chat. I move the
> query into the repository myself, and commit.

> Tenet's hooks saw the AI's edit and the commit. The difference between what the AI wrote and what I committed is
> a silent correction. Formatting changes don't count. *(SPEC §7.1, §7.2)*

> Everything Tenet stores stays in a local database in the repository, with secrets redacted first.
> *(REQUIREMENTS FR-15; SPEC §7.1 step 6, §8)*

> I made the same kind of fix in two other sessions. One correction is an accident; three from different sessions
> are a rule. *(SPEC §7.4, `learning.cluster_threshold` default 3)*

## 4. Learn (1:05–1:25)

*Terminal: `tapes/02-learn.tape`.*

> `tenet learn` is the only step that calls an LLM, on the provider I chose. It groups the corrections, writes an
> ast-grep rule, checks that the rule catches the "before" code and not the "after" code, and replays it on the
> project's git history. *(SPEC §2 `learn`, §7.4–§7.6, §9)*

> If no rule can be written, it says so and proposes nothing. *(SPEC §7.5 step 4)*

## 5. Approve (1:25–1:45)

*Terminal: `tapes/03-review.tape`.*

> Nothing is enforced until I approve it. `tenet review` shows the rule, the corrections it came from, the past
> cases it would have caught, and where today's code already breaks it. *(SPEC §7.7, §7.6)*

> I approve. New rules start as warnings. *(SPEC §4.1, `rules.initial_mode` default `warn`)*

## 6. The rule is a file (1:45–2:00)

*Terminal: `tapes/04-rule.tape`.*

> The rule is a plain file in the repository: what it checks, why it exists, where it came from, and who approved
> it. It has its own tests, and it is reviewed in pull requests like code. *(SPEC §5.3, §5.4)*

## 7. Enforce in Claude Code (2:00–2:25)

*Screen recording: a new session writes the database call in a route again; the hook answers; the model fixes it.*

> A new session. Same mistake. This time, right after the edit, Tenet's check answers: the rule, the file and
> line, and what to write instead. The model fixes it. *(SPEC §4.2, §4.3)*

> The check is plain code. No LLM, the same answer every time, in under two seconds, and only for the lines the
> edit changed. *(REQUIREMENTS FR-10; SPEC §7.8)*

## 8. Block at commit and in CI (2:25–2:45)

*Terminal: `tapes/05-commit.tape`.*

> When the team trusts the rule, a developer makes it blocking. Tenet never does that by itself.
> *(SPEC §4.1, §7.12)*

> Now the same rule stops the commit, and fails CI. A false alarm is one command to report.
> *(SPEC §4.2, §4.3; REQUIREMENTS FR-12)*

## 9. Clean exit (2:45–2:55)

*Terminal: `tapes/06-uninstall.tape`.*

> And if you stop using it, `tenet uninstall` takes the hooks out and leaves your rules where they are.
> *(SPEC §7.15)*

## 10. Close (2:55–3:05)

*Card: the "How it works" diagram from README.md, then the repository card.*

> Tenet. It learns from your corrections, you approve, and plain code enforces them on every model.

## Lines not to use

These sound natural but are not v1 behaviour; do not add them:

- Learning from Cursor chat history, Codex, Gemini CLI or pull request review comments (v2, REQUIREMENTS §3).
- An MCP server, a dashboard, a background daemon, SARIF output (v2).
- "Tenet fixes your code automatically." No hook or CI run changes a file; `tenet fix` runs only on the developer's
  command (SPEC §7.19).
- "Tenet picks the best model." The scorecard never ranks models overall (SPEC §7.21).
- Any claim that a rule was learned from one correction.
