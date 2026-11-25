# Tenet — Skills (index)

The playbooks for recurring tasks are **Claude Code skills** in `.claude/skills/`. Each skill is one folder with a `SKILL.md`. Claude Code loads the right one by itself from its description; you can also call one by name, for example `/tenet-verify`.

Agents in other tools (Cursor, Codex) have no skill loader: open the `SKILL.md` file for the matching row and follow it exactly.

When a task matches a skill, follow the skill in order. Do not skip a step because it "looks obvious". The ids (S-1 … S-11) are used in AGENTS.md, PLAN.md and docs/agents/MASTER_PROMPT.md.

| Id | Skill | File | Use when |
|---|---|---|---|
| S-1 | `tenet-implement-task` | `.claude/skills/tenet-implement-task/SKILL.md` | Implementing any PLAN.md task. The outer loop for all work |
| S-2 | `tenet-add-parser` | `.claude/skills/tenet-add-parser/SKILL.md` | Adding a transcript parser |
| S-3 | `tenet-add-cli-verb` | `.claude/skills/tenet-add-cli-verb/SKILL.md` | Adding a CLI verb |
| S-4 | `tenet-add-hook` | `.claude/skills/tenet-add-hook/SKILL.md` | Adding a hook adapter or hook event |
| S-5 | `tenet-add-table` | `.claude/skills/tenet-add-table/SKILL.md` | Adding or changing a database table |
| S-6 | `tenet-add-llm-call` | `.claude/skills/tenet-add-llm-call/SKILL.md` | Adding an LLM call |
| S-7 | `tenet-add-engine-or-filter` | `.claude/skills/tenet-add-engine-or-filter/SKILL.md` | Adding a check engine, noise filter or hit filter |
| S-8 | `tenet-fix-bug` | `.claude/skills/tenet-fix-bug/SKILL.md` | Fixing a bug |
| S-9 | `tenet-verify` | `.claude/skills/tenet-verify/SKILL.md` | Before every commit, and before saying something is done |
| S-10 | `tenet-close-phase` | `.claude/skills/tenet-close-phase/SKILL.md` | Closing a phase and checking its gate |
| S-11 | `tenet-blocked` | `.claude/skills/tenet-blocked/SKILL.md` | Blocked, or a document is wrong or missing something |

The skill files are the only copy of each playbook. To change a playbook, edit its `SKILL.md`; this index changes only when a skill is added, renamed or removed.
