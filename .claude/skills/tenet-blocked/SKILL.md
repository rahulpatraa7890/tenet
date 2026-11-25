---
name: tenet-blocked
description: Use when blocked on a Tenet task, when two project documents conflict, when a document is wrong or silent, when a rule in RULES.md makes a task impossible, or when a task would need something the documents do not list (new package, pattern, CLI verb, config key, table, LLM input, or anything marked v2).
---

# S-11 When you are blocked or a document is wrong

Stop work on the task. Do not resolve the problem by guessing, and do not work around a rule.

Tell the owner, in this form:

- **Task:** the id.
- **Problem:** what blocks you, or which two statements conflict. Quote the file and section of each.
- **Options:** two or three, each with its cost.
- **Recommendation:** one.

Then wait for the answer.

Use this when:

- documents conflict, or one is wrong or silent on something you need;
- a rule in `docs/requirements/RULES.md` makes the task impossible;
- a library turns out not to be Native AOT-safe;
- a `[verify]` item in `docs/requirements/SPEC.md` turns out to be false;
- the task needs something marked v2 in `docs/requirements/REQUIREMENTS.md` §3;
- you would need a new package, design pattern, CLI verb, config key, database table or LLM input;
- the next step is destructive or outward-facing: deleting files you did not create, rewriting git history, pushing, publishing a release.

If the owner approves a change to a document, change the document first, in its own commit, then continue the task (R-DOC-1).
