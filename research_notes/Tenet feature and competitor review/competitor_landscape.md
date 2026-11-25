# Competitive landscape (late 2026): tools that learn coding rules from human corrections of AI-written code and enforce them on AI coding agents

Research date: 2026-11-25. Evidence labels used below:
- **[F]** = I opened the page itself and read it (highest confidence).
- **[S]** = taken from a web-search result summary only; the page was not opened. Treat as a lead to verify, not as a confirmed fact.
- Items older than mid-2025 are flagged "possibly outdated".

The nine capabilities of the product concept are referred to as C1..C9: C1 capture sessions + commits; C2 detect silent + chat corrections; C3 cluster + LLM-generate ast-grep rules; C4 backtest on git history; C5 developer approval; C6 enforce via agent hooks / pre-commit / CI with no LLM at check time; C7 per-model violation profiles; C8 continuous HANDOFF.md; C9 managed rules block in AGENTS.md.

---

## 1. What do the coding agents / IDEs offer today, and how do they learn, store and enforce rules? (Cursor, Claude Code, AGENTS.md, GitHub Copilot, Codex CLI, Gemini CLI, Windsurf, Amp/Cody, Continue, Cline/Roo)

### Takeaway
Every major agent now has (a) a human-written instruction file, (b) some form of automatically written natural-language memory, and (c) in most cases a hooks system. All built-in "learning" is natural-language context, not deterministic checks; hooks are the only deterministic layer and the vendors leave what runs inside them to the user.

### Cited Findings

**Claude Code**
- [F] Official docs describe two memory mechanisms: "CLAUDE.md files: instructions you write" and "Auto memory: notes Claude writes itself based on your corrections and preferences". Docs say "Auto memory lets Claude learn from your corrections without manual effort." Auto memory is per repository, shared across worktrees, and loads the first 200 lines or 25KB of MEMORY.md. Claude Code can read a repository's AGENTS.md in place of CLAUDE.md, and `.claude/rules/` scopes rules to file types. — [Claude Code docs: memory](https://code.claude.com/docs/en/memory)
- [S] Auto memory is reported as on by default since Claude Code v2.1.59 (Feb 2026). Third-party source. — [cognee guide](https://www.cognee.ai/claude-code-memory)
- [S] Anthropic's feature overview: skills load descriptions at start and full content on invocation; hooks run externally and add nothing to context unless they return additional context. — [Claude Code docs: features overview](https://code.claude.com/docs/en/features-overview)
- [F] A third-party tool (ingrain, see section 7) documents using Claude Code hook events SessionStart, PreToolUse (edits and Bash), PostToolUse and Stop for enforcement, "Tested live with Claude Code 2.1.322". — [WispAgents/ingrain](https://github.com/WispAgents/ingrain)

**Cursor**
- [F] Bugbot "learned rules" (blog dated 2026-04-08): Bugbot uses three signals from merged PRs — reactions to its comments, developer replies, and human reviewer comments that flag bugs it missed — to create candidate rules, promotes candidates when enough signal accumulates, and disables active rules that get consistently negative signal. Users can edit or delete rules. Rules are described as "additional instructions" (i.e. natural-language guidance; the page does not call them deterministic). More than 110,000 repos enabled learning; more than 44,000 learned rules generated. Bugbot resolution rate rose from 52% (July 2025) to nearly 80%; Cursor's own table lists Bugbot 78.13% across 50,310 PRs vs 63.49% for Greptile (public repos only, LLM judge, vendor-reported). A dashboard option runs a "backfill" across recent PRs. — [Cursor blog: Bugbot learning](https://cursor.com/blog/bugbot-learning)
- [S] Changelog entry of 2026-04-08 confirms the same mechanism. — [Cursor changelog 04-08-26](https://cursor.com/changelog/04-08-26)
- [S] A Cursor forum request says Bugbot learned rules live only in the Cursor dashboard with no export or API, and asks for a git-based workflow to promote them into repository rules. — [Cursor forum](https://forum.cursor.com/t/api-or-git-based-workflow-to-promote-bugbot-learned-rules-into-repository-rules/171018)
- [S] Cursor hooks: official docs list beforeShellExecution, afterShellExecution, beforeReadFile, afterFileEdit, preToolUse, postToolUse, postToolUseFailure, subagentStart, subagentStop; configured in `~/.cursor/hooks.json` or project `.cursor/hooks.json`. — [Cursor docs: hooks](https://cursor.com/docs/hooks)
- [S] Third-party libraries report that `afterFileEdit` is observe-only (response fields are dropped) and `beforeShellExecution` expects `{"permission":"allow"|"deny"}`. Not confirmed against official docs. — [agent-hooks-bridge Cursor adapter](https://pivanov.github.io/agent-hooks-bridge/adapters/cursor.html)
- [S] Cursor hooks were first introduced around October 2025. — [InfoQ, Oct 2025](https://www.infoq.com/news/2025/10/cursor-hooks)
- [S] Cursor Memories: Cursor 1.0 changelog says memories are stored per project and per user and managed in Settings. This is an old release (mid-2025, possibly outdated). — [Cursor changelog 1.0](https://cursor.com/ja/changelog/1-0)

**GitHub Copilot**
- [S] Copilot Memory ("agentic memory") entered public preview 2026-01-15 for paid plans; on by default for Pro/Pro+ from 2026-03-04; a later changelog describes it as generally available on paid plans. — [GitHub changelog 2026-01-15](https://github.blog/changelog/2026-01-15-agentic-memory-for-github-copilot-is-in-public-preview/); [GitHub changelog 2026-03-04](https://github.blog/changelog/2026-03-04-copilot-memory-now-on-by-default-for-pro-and-pro-users-in-public-preview/)
- [S] Docs: Copilot Memory is used by Copilot cloud agent, Copilot code review, Copilot CLI and agentic autofix; memories are shared across those features; each memory is stored with citations and automatically deleted after 28 days. — [GitHub docs: Copilot Memory](https://docs.github.com/en/copilot/concepts/agents/copilot-memory)
- [S] 2026-09-25: agentic autofix now uses Copilot Memory. 2026-05-26: more controls for deletion scope and the Copilot CLI. 2026-10-28: "GitHub intelligence puts your code, context, and history to work". — [changelog 2026-09-25](https://github.blog/changelog/2026-09-25-agentic-autofix-now-uses-copilot-memory); [changelog 2026-05-26](https://github.blog/changelog/2026-05-26-copilot-memory-has-more-controls-for-deletion-scope-and-the-copilot-cli/); [changelog 2026-10-28](https://github.blog/changelog/2026-10-28-github-intelligence-puts-your-code-context-and-history-to-work)
- [S] Engineering write-up of the memory design. — [GitHub blog 2026-01-09](https://github.blog/ai-and-ml/github-copilot/building-an-agentic-memory-system-for-github-copilot/)
- [S] A third-party article says Copilot code review customization "turns recurring, accepted review feedback into guidance for Copilot code review". Not confirmed in official docs. — [ITNEXT article](https://itnext.io/github-copilot-memory-dreaming-code-search-9e16e1492bba)

**OpenAI Codex CLI**
- [S] Reads AGENTS.md (global `~/.codex/AGENTS.md`, plus `AGENTS.override.md`). Has a memories feature: Codex summarizes prior sessions in the background into `~/.codex/memories/`; per-user, no cloud sync. — [mem0: how memory works in Codex CLI](https://mem0.ai/blog/how-memory-works-in-codex-cli)
- [S] Hooks: sources conflict. A March 2026 guide says Codex CLI has no event-driven hooks system — [danielvaughan, 2026-03-26](https://codex.danielvaughan.com/2026/03/26/agentic-primitives-codex-claude-gemini/); contradicted by later third-party guides (May–June 2026) that list hooks, including PreToolUse, as a stable surface — [danielvaughan, 2026-05-27](https://codex.danielvaughan.com/2026/05/27/agent-instruction-files-agents-md-claude-md-cross-tool-portability-codex-cli/); [blakecrosley Codex guide](https://www.blakecrosley.com/guides/codex)
- [S] OpenAI published "Custom Code Review rules for Codex": repository rules written in AGENTS.md that Codex code review uses and cites in findings (written rules, not learned). — [OpenAI developers blog](https://developers.openai.com/blog/custom-code-review-rules-for-codex)

**Gemini CLI**
- [S] Loads GEMINI.md hierarchically; filename configurable via `context.fileName` so it can read AGENTS.md; `/memory add` appends to `~/.gemini/GEMINI.md`. Third-party source. — [inventivehq comparison](https://inventivehq.com/blog/claude-md-vs-agents-md-vs-gemini-md)

**Windsurf (now documented under Devin/Cognition domains)**
- [S] Cascade auto-generates memories during conversations; they are stored locally under `~/.codeium/windsurf/memories/`; the docs recommend Rules or AGENTS.md rather than memories for durable knowledge. Workspace rules now live in `.devin/rules/` with `.windsurf/rules/` as fallback. AGENTS.md is auto-discovered and fed into the Rules engine. — [Windsurf docs: memories](https://docs.windsurf.com/windsurf/cascade/memories.md); [Windsurf docs: AGENTS.md](https://docs.windsurf.com/windsurf/cascade/agents-md)

**AGENTS.md ecosystem**
- [S] Rule-sync tools exist that treat AGENTS.md (or a similar file) as the single source and generate per-tool files: Ruler (`.ruler/AGENTS.md`, `ruler apply`) and rulesync (`rulesync sync`), plus several "agent-rules-sync" packages. — [Ruler README](https://app.unpkg.com/@intellectronica/ruler@0.3.10/files/README.md); [rulesync on PyPI](https://pypi.org/project/rulesync/)
- [F] ingrain (section 7) can add its own section to AGENTS.md (`ingrain init --agents-md`) and extract proposed "decisions" from AGENTS.md. — [WispAgents/ingrain](https://github.com/WispAgents/ingrain)
- [S] "carryover" (alpha) writes a bounded `[CARRYOVER]` block inside AGENTS.md as its cross-tool handoff rail. — [carryover README](https://docs.rs/crate/carryover/0.1.4/source/README.md)

### Inferences
- C9 (managed rules block in AGENTS.md) is commoditised: instruction files are read natively by Claude Code, Codex, Windsurf, Gemini CLI (configurable) and sync tools already manage generated blocks.
- Vendor "learning" (Claude auto memory, Copilot Memory, Windsurf memories, Codex memories, Bugbot learned rules) directly overlaps C2 in intent ("learn from your corrections") but outputs prose that the model may or may not follow. None of the vendor pages read describes generating a deterministic check, and none describes detecting *silent* corrections (human edits to AI lines before commit).
- Vendor memory is siloed per vendor (Bugbot rules stuck in a dashboard; Copilot memories expire after 28 days; Codex memories are per-user local). A tool-neutral, repo-committed rule set is a real gap that the product concept fills.
- Hooks are now available in Claude Code and Cursor (and apparently Codex), so the enforcement surface for C6 exists; Cursor's post-edit hook being observe-only (if the third-party report is right) would limit hard blocking there.

### Gaps
- Sourcegraph Amp / Cody, Continue, Cline and Roo Code: my searches returned no usable 2026 primary sources on their rules/memory/hooks. Not researched to a citable level.
- Gemini CLI hooks: no source found either way.
- Official Codex hooks documentation was not opened; the conflict above is unresolved from primary sources.
- AGENTS.md adoption numbers (repo counts, foundation governance) were not found in my searches and are not cited here.
- Whether Cursor Memories still exists in late 2026, and whether Bugbot learned rules feed the in-editor agent, is not stated in the pages I read.
- Claude Code plugins/skills marketplace details were not researched beyond the overview.

---

## 2. AI code review tools that learn from feedback (CodeRabbit, Greptile, Qodo, Graphite, Ellipsis, Bito, Sourcery, Baz, cubic, Semgrep Assistant). Deterministic rules vs natural-language guidance? Any backtesting?

### Takeaway
Learning from review feedback is a standard feature of AI code review products in 2026, and Qodo's Rule Miner and Cursor Bugbot already run a "mine PR history → propose rule → (human) activate" loop. In every case I could verify the learned artefact is natural-language guidance applied by an LLM at PR time; I found no reviewer that auto-generates deterministic rules or runs a true precision backtest on git history.

### Cited Findings
- **CodeRabbit** [F]: learnings are "flexible, natural-language statements about code-review preferences", retrieved by vector similarity and applied when judged relevant. Created by replying to `@coderabbitai`, by importing a repo file or CSV, or automatically ("CodeRabbit-inferred Learnings", SaaS). Scope `local` / `global` / `auto`. Optional `approval_delay` of 0–30 days for admin review (default 0 = immediate). Export via CSV, API (JSON/CSV), or a documentation PR; there is an API and MCP server to list/create/update/delete learnings. The page does not mention ast-grep rule generation. — [CodeRabbit docs: learnings](https://docs.coderabbit.ai/guides/learnings)
- **Cursor Bugbot** [F]: see section 1; candidate rules are "tested against incoming PRs" and promoted/disabled by accumulated signal; no backtest on history described beyond a "backfill" option. — [Cursor blog](https://cursor.com/blog/bugbot-learning)
- **Qodo Rule Miner** [S]: analyses an organisation's PR history for repeated feedback where "a reviewer called out something in the code, and the author agreed and fixed it", weights by reviewer ownership of the code, and proposes rule candidates scoped to paths. First run yields up to 10 rules per repository; a blog states up to 5 new rules per repository every 2 weeks afterwards (the two figures come from different pages). Rules go to a "Pending rules" tab for human activation unless auto-approve is on. There is a "Rule analytics" page on rule performance over time. Described as an early/beta feature on GitHub, GitLab and Azure DevOps. — [Qodo docs: Rule Miner](https://docs.qodo.ai/governance/rule-enforcement/rule-miner); [Qodo docs: suggested rules](https://docs.qodo.ai/governance/rule-enforcement/suggested-rules); [Qodo blog: Rule Miner](https://www.qodo.ai/blog/codify-what-your-best-reviewers-already-know-with-rule-miner/)
- **Qodo 2.1** [S] (Feb 2026) was marketed as the "first continuous learning rules system for enterprise AI code review"; later releases 2.4 ("mined rules, and skill governance") and 3.0 exist. — [VMblog](https://vmblog.com/news/qodo-2-1-introduces-first-continuous-learning-rules-system-for-enterprise-ai-code-review/); [Qodo 2.4 blog](https://www.qodo.ai/blog/introducing-qodo-2-4-the-next-layer-of-code-quality-governance/)
- **Greptile** [S]: learns implicitly from thumbs up/down reactions, replies and which comments get addressed; rules are plain English with strictness 1–3. Source is a competitor's comparison. — [cubic blog: CodeRabbit vs Greptile](https://www.cubic.dev/blog/coderabbit-vs-greptile); vendor page: [greptile.com/learning](https://greptile.com/learning) (not opened)
- **Bito** [S]: negative emoji reactions or comments on Bito-reported issues automatically create review rules to prevent similar suggestions (i.e. suppression rules). Source dated Feb 2025 — possibly outdated. — [Bito blog 2025-02-20](https://bito.ai/blog/what-shipped-this-week-february-20-2025/)
- **cubic** [S]: described as adapting to team feedback with custom agents / a rules library; a Qodo-favourable comparison claims CodeRabbit's and cubic's rules "remain recommendations in most scenarios". — [DEV comparison](https://dev.to/anthonymax/qodo-vs-coderabbit-vs-cubic-which-one-enforces-rules-instead-of-just-suggesting-them-gck)
- **Semgrep Assistant** [S]: "Memories" are natural-language instructions scoped to a project, vulnerability class or rule; Assistant can suggest memories from triage feedback (admins' are active immediately, non-admins' need approval). A 2026 Semgrep blog frames memories as an alternative to custom rules. — [Semgrep docs: customize Assistant](https://semgrep.dev/docs/semgrep-assistant/customize); [Semgrep blog 2026](https://semgrep.dev/blog/2026/inside-the-ai-memories-security-teams-are-writing)
- **Semgrep rule generation** [S]: a 2024 blog says Assistant custom rule-writing (beta) needs one bad-code example, one good-code example and a natural-language description. 2024 — possibly outdated; current status not confirmed. — [Semgrep blog 2024](https://semgrep.dev/blog/2024/assistant-ga-launch)
- [S] A practitioner article notes that most AI review tools pass custom instructions to an LLM "as a hint", which is not deterministic enforcement. — [DEV article](https://dev.to/uss/how-ai-code-review-enforces-coding-standards-in-complex-codebases-54lg)

### Inferences
- "Learns from your feedback" is commoditised at the PR-review layer. The product concept is differentiated from these by (i) where the signal comes from — local agent sessions and pre-commit human edits rather than PR comments, (ii) the artefact — a deterministic ast-grep rule rather than a prompt hint, and (iii) where it is enforced — at agent edit time rather than after a PR is opened.
- The reviewers have things the concept lacks: organisation-wide scope and dashboards, PR-comment signals (reviewer comments, accepted suggestions, emoji reactions), automatic demotion of rules that attract negative signal, reviewer-ownership weighting, rule analytics over time, and API/MCP/CSV export.
- Semgrep is the vendor best positioned to combine learning with deterministic rules, but the evidence found shows its learning going into natural-language memories for triage, not into generated rules.

### Gaps
- Graphite (Diamond / Agent), Ellipsis, Sourcery and Baz: no usable sources surfaced; not assessed.
- Greptile's and cubic's own docs were not opened; statements above are from third-party/competitor comparisons.
- Whether CodeRabbit generates ast-grep rules automatically (as opposed to accepting user-written ones) is not stated on the learnings page; I did not open its ast-grep documentation.
- Whether Qodo rules are ever compiled to deterministic checks is not stated in the sources I saw.

---

## 3. Tools and research that generate lint / ast-grep / Semgrep rules with an LLM, or mine rules from review comments or commit history

### Takeaway
LLM-written pattern rules validated against history is an established research technique (SemOpt does cluster → Semgrep rule → run on pre-commit code), and a June 2026 paper compiles user corrections into runtime-enforced checks for coding agents. I found no paper that specifically mines code-review comments into ast-grep/Semgrep rules.

### Cited Findings
- **TRACE / "tellonce"** [F] — "Getting Better at Working With You: Compiling User Corrections into Runtime Enforcement for Coding Agents", arXiv 2606.13174v1, submitted 2026-06-11; University of Notre Dame, Tencent AI Lab, IBM Research. A lightweight LLM detects correction signals in user messages; each correction becomes an atomic rule (behaviour directive + applicability condition); a lifecycle resolver chooses Noop / Update / Supersede / Split / New; each rule is compiled into an applicability check, an injected instruction and a verifier in three tiers (deterministic, semantic/model-based, intent-level reminder). Hooks fire at prompt, tool-use, file-write and termination; a failed verifier blocks the event. Names the "access-compliance gap": with Mem0 memory, 57.5% of applicable checks were still violated. Compliance across six models: no rules 31.6%, all rules in prompt 55.0%, Mem0 42.5%, relevant rules 54.0%, compiled rules 70.1%. ClawArena violation rate 100% → 37.6% in-distribution and → 2.0% out-of-distribution. Code released at github.com/YujunZhou/TRACE_exp and a deployable skill at github.com/YujunZhou/tellonce. Stated limitations: detector has no held-out precision/recall benchmark; diagnostic corpus from one researcher. — [arXiv 2606.13174](https://arxiv.org/html/2606.13174v1)
- **SemOpt** [S] — arXiv 2510.16384 (Oct 2025): mines optimisation commits from GitHub, LLM summarises each commit's strategy, clusters summaries, generates Semgrep rules per cluster, executes each rule on the pre-commit version of the code as validation, refines iteratively. — [arXiv 2510.16384](https://arxiv.org/html/2510.16384)
- **RuleLLM** [S] — arXiv 2504.17198 (Apr 2025, possibly outdated): LLM generation of YARA and Semgrep rules for malicious packages, with a refining agent to reduce hallucinations. — [arXiv 2504.17198](https://arxiv.org/html/2504.17198v1)
- **ContextCov** [S] — arXiv 2603.00822 (2026): checks agent actions against rules in AGENTS.md-style files and returns reproducible violation traces; cited by the TRACE paper as instruction-file enforcement. — [arXiv 2603.00822](https://arxiv.org/html/2603.00822v2)
- [S] Related 2026 studies on rules for agents: "Do Coding Agents Follow AGENTS.md? The Effect of Policy Wording on Instruction Compliance" — [arXiv 2611.04367](https://arxiv.org/pdf/2611.04367); "Lessons Outlive Their Failures: A Case Study of Rules for AI Coding Agents" — [arXiv 2610.32578](https://arxiv.org/pdf/2610.32578)
- [S] DIY practitioner write-up on using Semgrep with LLMs in code review. — [Medium](https://medium.com/@adan.alvarez/diy-using-semgrep-with-llms-to-improve-code-reviews-d43d0584b34f)
- [S] An open GitHub issue proposes "a step that turns review findings into new rules" (proposal, not an implementation). — [loop-engineering issue #71](https://github.com/rbastian/loop-engineering/issues/71)
- Open-source implementation that mines corrections into ast-grep rules: ingrain — see section 7.

### Inferences
- The TRACE paper gives independent academic support for the product's core thesis (stored guidance is not followed; compiled checks are), which is useful positioning evidence — and also shows the idea is public and reproducible.
- TRACE targets personal workflow preferences from chat corrections (e.g. a regex hook on Bash commands), not code-pattern rules from silent edits, and has no git-history backtest; SemOpt has history validation but is about optimisation, not corrections of AI code. The concept combines parts that exist separately in research.
- TRACE's rule lifecycle resolver (supersede/split/update) and its semantic tier are ideas the product concept lacks.

### Gaps
- No ast-grep-specific LLM rule-synthesis paper or commercial product (other than ingrain) was found; ast-grep's own site was not checked for an official AI rule-writing feature.
- The four arXiv items marked [S] were not opened; details are from search summaries.

---

## 4. AI authorship tracking: Git AI, Agent Trace and similar — status, adoption, data exposed

### Takeaway
Line-level AI authorship is being standardised: Git AI stores attribution in Git Notes and already reports human overrides and a per-tool/per-model breakdown, and Cursor's Agent Trace spec (RFC v0.1.0, Jan 2026) has broad vendor backing. Attribution capture (part of C1) is therefore a commodity input the product could consume rather than rebuild.

### Cited Findings
- **Git AI** [F]: links each AI-generated line to the agent, model and prompts that produced it; stores line-level attribution in Git Notes (`git log --show-notes="ai"`); follows "Git AI standard v3.0.0". Supported agents: Claude Code, Codex, Cursor, GitHub Copilot, OpenCode, Pi, Windsurf, Droid, Amp, Gemini, Continue, Junie, Rovo Dev, Firebender. `git ai stats --json` reports % AI code, AI lines generated vs committed, accepted rates and human overrides, with a `tool_model_breakdown` field. `git ai blame` is a drop-in blame. Prompt sessions are redacted and "saved outside of Git". "Git AI for Teams" adds aggregate insights by PR/repo/team/contributor, a prompt store, incident-to-session linking, self-host or cloud. Apache 2.0. The README does not mention Agent Trace. — [git-ai README](https://raw.githubusercontent.com/git-ai-project/git-ai/main/README.md)
- [S] Git AI is listed on the Thoughtworks Technology Radar. — [Thoughtworks Radar](https://www.thoughtworks.com/en-ca/radar/tools/git-ai)
- **Agent Trace** [S]: open data specification published by Cursor as RFC v0.1.0 in January 2026; storage-agnostic (does not mandate files, git notes or a database). Cognition's 2026-01-29 post lists Cursor, Cloudflare, Vercel, git-ai, Google Jules, Amp, OpenCode and others as supporters. A third-party explainer reported 620+ stars, 48 forks and 15 open issues on the spec repo, mostly about merge/rebase edge cases (date of that count unknown). — [cursor/agent-trace](https://github.com/cursor/agent-trace); [Cognition blog](https://cognition.ai/blog/agent-trace); [InfoQ Feb 2026](https://www.infoq.com/news/2026/02/agent-trace-cursor); [morphllm explainer](https://www.morphllm.com/agent-trace-spec)

### Inferences
- Git AI's "human overrides" statistic is the same raw signal as the product's "silent corrections" (C2), and its `tool_model_breakdown` is an aggregate cousin of C7. Git AI stops at measurement: nothing in its README turns overrides into rules.
- Git AI covers 14 agents; the product concept captures Claude Code transcripts only. Agent coverage is a clear gap, and consuming Git AI notes or Agent Trace records would be a cheap way to close it.
- Git AI also tracks tokens/cost per commit and PR and keeps attribution through rebase/squash — features the concept does not list.

### Gaps
- Current star counts and release dates for git-ai and agent-trace were not captured from the repo pages.
- Whether Git AI emits Agent Trace records, and whether Agent Trace has moved beyond v0.1.0, is unconfirmed.
- Other attribution tools (e.g. "tracevault", which appeared in results) were not examined.

---

## 5. Session handoff / cross-tool continuity and agent memory tools

### Takeaway
Cross-tool session handoff is a crowded field of small open-source utilities (session converters and handoff-file writers), and agent memory is dominated by very popular projects (claude-mem, Mem0). C8 (HANDOFF.md) is commoditised and not a differentiator on its own.

### Cited Findings
- [S] **SessionFS**: claims cross-tool resume across Claude Code, Codex CLI, Gemini CLI and Cursor (Cursor capture-only), converting native formats including tool calls and thinking blocks. — [alwaysnix/sessionfs](https://github.com/alwaysnix/sessionfs)
- [S] **Baton**: converts sessions between several agents; Cursor import only via exported JSON. — [Kaseban/baton](https://github.com/Kaseban/baton)
- [S] **carryover** (alpha, v0.1.x): maintains a bounded `[CARRYOVER]` block inside AGENTS.md so a session in one tool can pick up where another left off; its docs note Claude Code keeps JSONL transcripts under `~/.claude/projects/`, Codex under `~/.codex/sessions/`, Cursor in SQLite workspace storage. — [carryover README](https://docs.rs/crate/carryover/0.1.4/source/README.md)
- [S] **handoff-agent**, **agent-session-bridge**, **agent-relay-tool**, **agentswap**: PyPI CLIs for moving or exporting transcripts between harnesses, e.g. when one hits a usage limit. — [handoff-agent](https://pypi.org/project/handoff-agent/); [agent-session-bridge](https://pypi.org/project/agent-session-bridge/); [agent-relay-tool](https://pypi.org/project/agent-relay-tool/0.3.0/); [agentswap](https://pypi.org/project/agentswap/)
- [S] **claude-mem**: reported at 46.1K stars in April 2026 and 74.8K stars / 6.4K forks in May 2026. — [Augment Code article](https://www.augmentcode.com/learn/claude-mem-74k-stars-agent-memory)
- [S] **Mem0**: star estimates range from about 48K to 66K depending on source and date (2026). **Letta**: roughly 22K–25K. Figures conflict across aggregator pages. — [comparison page](https://ryanalberts.github.io/best-of-Agent-Harnesses/compare/memory-layers/); [star-history](https://www.star-history.com/compare/ai-memory)
- [F] Memory alone does not produce compliance: with Mem0, 57.5% of applicable preference checks were violated in the TRACE diagnostic. — [arXiv 2606.13174](https://arxiv.org/html/2606.13174v1)

### Inferences
- A continuously written handoff file is a table-stakes convenience; several tools go further and convert full native session formats so the next tool can truly resume. The concept's HANDOFF.md is simpler than those.
- The TRACE result is a useful argument for why memory tools are not substitutes for deterministic enforcement.

### Gaps
- "continues" (the specific tool named in the brief), Beads and Basic Memory: no star counts or feature details surfaced in my searches.
- Star counts above are from aggregators, not repo pages; none of the handoff tools' popularity was verified.

---

## 6. Policy / guardrail tools for agents (hook-based linters, rule sync, guardrail frameworks)

### Takeaway
Hook-based enforcement and rule-file syncing are both well served by small open-source tools; the human-written-rule-to-hook path is commoditised. What these tools do not do is create the rules from observed behaviour.

### Cited Findings
- [S] **agent-hooks** (gangjig): pre-commit hooks that enforce rules on AI agents, with rejection output written as a corrective instruction for the agent (file, line, rule, what to change). — [gangjig/agent-hooks](https://github.com/gangjig/agent-hooks)
- [S] **Agent.md** (Aaditya1273): "Security for the instructions AI agents obey"; reads local session logs for corrections repeatedly given to the agent and for the guard's repeated refusals, then proposes them as rules locally or as a PR. — [Aaditya1273/Agent.md](https://github.com/Aaditya1273/Agent.md)
- [S] **Ruler** / **rulesync**: single-source rule files propagated to each agent's config. — [Ruler README](https://app.unpkg.com/@intellectronica/ruler@0.3.10/files/README.md); [rulesync](https://pypi.org/project/rulesync/)
- [S] **agent-hooks-bridge**: adapters that normalise hook formats across agents (Cursor adapter documented). — [agent-hooks-bridge](https://pivanov.github.io/agent-hooks-bridge/adapters/cursor.html)
- [F] Academic guard frameworks cited by TRACE: AgentSpec, GuardAgent, Policy-as-prompt, ContextCov. — [arXiv 2606.13174](https://arxiv.org/html/2606.13174v1)
- [S] Practitioner articles recommend plain ESLint rules as guardrails for AI code. — [Medium: ESLint as AI guardrails](https://medium.com/@albro/eslint-as-ai-guardrails-the-rules-that-make-ai-code-readable-8899c71d3446)

### Inferences
- Agent-readable rejection messages (as in agent-hooks) and cross-agent hook adapters are details worth matching.
- The enforcement half of the product (C6, C9) competes with free, simple tooling; the value must come from the learning and validation half (C2–C5).

### Gaps
- Popularity (stars, releases) of these tools was not captured. Commercial agent-governance platforms were not surveyed.

---

## 7. Is anyone already shipping the exact loop "observe human corrections → propose deterministic check → backtest → approve → enforce on agents"?

### Takeaway
Yes. One open-source project, **ingrain** (WispAgents), implements essentially the same loop with the same engine (ast-grep), but it is very early (5 GitHub stars, 54 commits when read). The closest commercial equivalents (Qodo Rule Miner, Cursor Bugbot learned rules) run the loop with natural-language rules at PR time, and the TRACE paper runs it in research.

### Cited Findings
- **ingrain** [F] — README tagline: "Turn the corrections you keep making to coding-agent code into lint rules, checked at edit time, before commit and in CI." Details read from the repo page:
  - Signals: git fix-ups (a human commit rewrites lines an agent added, within `window_days`), PR refs, GitHub review suggestion blocks, and Claude Code transcripts (agent edits, user replies, agent rewrites).
  - Clustering: corrections grouped "by what they removed". Rule generation: templates first, then a model where templates cannot express the rule. Output: ast-grep rules in `.corrections/rules/`.
  - Backtest: a rule is kept only if it catches past mistakes, spares the fixed versions, and is not contradicted by agent code that humans kept.
  - Approval: `ingrain rules review` (accept / edit / reject); "Nothing becomes a rule without a person accepting it."
  - Shadow mode: accepted rules start invisible to the agent; `ingrain rules promote` moves them to warn then block based on the hit log.
  - Enforcement: Claude Code hooks (SessionStart, PreToolUse, PostToolUse, Stop with capped retries), `ingrain check --staged` pre-commit, `ingrain check --diff base...HEAD --format github` in a GitHub Action; checks added lines only; override via reasoned `ingrain-ignore` comment.
  - LLM use is described for extraction and rule writing only (Claude Code or `ANTHROPIC_API_KEY`), not at check time.
  - Also has "decisions" (a sentence with reason, scope and optional checks, extracted from AGENTS.md, commits, PRs, reviews, issues, sessions; pre-edit simulation denies edits that break a decision), three stores (project, `--local`, `--global`), a bundled desktop review viewer, and distribution as a Claude Code plugin plus skills for Codex, Cursor, Copilot, Gemini CLI and opencode.
  - Written in Rust, Apache-2.0, 5 stars, 0 forks, 54 commits on main, install command references v0.4.0.
  - Not present: per-model statistics and session handoff.
  — [WispAgents/ingrain](https://github.com/WispAgents/ingrain)
- **TRACE / tellonce** [F]: research system plus released skill; chat corrections → atomic rules → compiled verifiers (deterministic tier used for all 47 deployed rules) → hook enforcement. No git-history backtest, no silent-correction detection. — [arXiv 2606.13174](https://arxiv.org/html/2606.13174v1)
- **Qodo Rule Miner** [S]: PR history → rule candidates → pending tab → enforced by review agents on every PR. Beta/early. — [Qodo docs](https://docs.qodo.ai/governance/rule-enforcement/rule-miner)
- **Cursor Bugbot learned rules** [F]: PR signals → candidate rules → tested on incoming PRs → auto-promote / auto-disable; 44,000+ rules across 110,000+ repos. — [Cursor blog](https://cursor.com/blog/bugbot-learning)
- **Agent.md** [S]: session-log corrections → proposed rules (local or PR). — [Aaditya1273/Agent.md](https://github.com/Aaditya1273/Agent.md)

### Inferences
- The loop itself is no longer novel as an idea: it exists in one open-source tool, one academic paper with released code, and (in softer natural-language form) in two commercial products with large reach. The product's remaining differentiation over ingrain, on the evidence read, is C7 (per-model violation profiles), C8 (handoff file), Cursor hook enforcement, and possibly the "edit before commit" variant of silent-correction detection (ingrain's stated signal is a later human commit rewriting agent lines).
- Features ingrain has that the concept does not list: shadow mode with staged promotion (shadow → warn → block), review-suggestion and PR signals, "decisions" with reasons and pre-edit simulation, local/global personal rule stores, a desktop review UI, template-first rule generation (less LLM dependence), and packaging as a plugin/skills for several agents.
- ingrain's tiny footprint (5 stars) means the market position is unclaimed in adoption terms; the bigger strategic risk is a platform vendor (Cursor, GitHub, Anthropic, Qodo) extending its existing learned-rule feature down to edit-time deterministic checks.
- Because ingrain's design is so close to the concept, it is worth the report writer confirming it is an independent project and tracking it directly. I could not determine its authorship or release dates.

### Gaps
- ingrain's release dates, contributors and real-world usage were not visible on the fetched page.
- I did not open the tellonce or Agent.md repositories; their maturity is unknown.
- I cannot rule out other small projects doing the same loop; search coverage of GitHub is incomplete.

---

## 8. Per-model violation profiles / model comparison on a private codebase — does anything comparable exist?

### Takeaway
I found no product that reports "which model breaks which of my rules" on a private codebase. The nearest things are Git AI's per-tool/per-model acceptance and override statistics and public academic benchmarks of rule compliance by model.

### Cited Findings
- [F] Git AI's stats output includes a `tool_model_breakdown` with accepted rates and human overrides per tool and model. — [git-ai README](https://raw.githubusercontent.com/git-ai-project/git-ai/main/README.md)
- [F] TRACE reports rule-compliance rates averaged over six models under different memory conditions (31.6% to 70.1%). — [arXiv 2606.13174](https://arxiv.org/html/2606.13174v1)
- [S] OCTOBENCH (ACL 2026): 217 instances, 34 environments, checklist items per instance, eight models; finds a large gap between per-check and whole-task compliance. — [ACL Anthology 2026.acl-long.269](https://aclanthology.org/2026.acl-long.269.pdf)
- [S] arXiv 2611.04367 compares AGENTS.md compliance for two Claude models under different rule wordings. — [arXiv 2611.04367](https://arxiv.org/pdf/2611.04367)
- [S] A secondary blog reports a "HANDBOOK.md" policy benchmark with a 36% pass-rate ceiling and two frontier models at about 21–22%. Unverified secondary source. — [danielvaughan blog 2026-08-01](https://codex.danielvaughan.com/2026/08/01/handbook-md-benchmark-policy-compliance-gap-codex-cli-agents-md-approval-governance/)
- [S] ContextCov produces reproducible violation traces of agent actions against AGENTS.md-style rules (a checker, not a model comparison). — [arXiv 2603.00822](https://arxiv.org/html/2603.00822v2)
- [F] ingrain's README describes no per-model statistics. — [WispAgents/ingrain](https://github.com/WispAgents/ingrain)

### Inferences
- C7 is the least contested capability found: per-rule, per-model violation data on a team's own code appears to be unoffered. It is, however, a thin layer on top of data Git AI already collects (model per line + overrides), so it is easy for Git AI or a similar tool to add.
- Public benchmarks show model compliance with written rules is low and varies by model and wording, which supports the usefulness of a private profile.

### Gaps
- I did not survey AI-engineering analytics vendors (developer-productivity dashboards) that may report model-level quality metrics; absence here is "not found in limited searching", not proof of absence.
- The [S] papers were not opened, so their per-model detail is unconfirmed.

---

## 9. Overall: where the concept is differentiated, where it is commoditised, and what it lacks

### Takeaway
Commoditised: session/authorship capture, AGENTS.md rule blocks, handoff files, hook/pre-commit/CI enforcement of hand-written rules, and "learns from feedback" as natural-language memory. Differentiated: deterministic ast-grep rules mined from silent and chat corrections, backtested and enforced at edit time with no LLM — though ingrain already does this — and, most distinctly, per-model violation profiles.

### Cited Findings
Capability-by-capability map (all sources as cited in the sections above):

| Capability | Closest existing offerings | Status |
|---|---|---|
| C1 capture sessions + commits | Git AI (14 agents, Git Notes) — [git-ai](https://raw.githubusercontent.com/git-ai-project/git-ai/main/README.md); Agent Trace spec — [cursor/agent-trace](https://github.com/cursor/agent-trace) | Commoditised |
| C2 detect silent + chat corrections | Git AI "human overrides" (measure only); ingrain fix-ups + transcripts — [ingrain](https://github.com/WispAgents/ingrain); TRACE chat corrections — [arXiv](https://arxiv.org/html/2606.13174v1); Claude auto memory "based on your corrections" — [Claude docs](https://code.claude.com/docs/en/memory) | Partly commoditised (chat); silent detection rare |
| C3 cluster + LLM-generate ast-grep rules | ingrain; SemOpt (Semgrep, research) — [arXiv 2510.16384](https://arxiv.org/html/2510.16384) | Rare; one direct OSS equivalent |
| C4 backtest on git history | ingrain; SemOpt; Bugbot tests candidates on incoming PRs — [Cursor blog](https://cursor.com/blog/bugbot-learning) | Rare |
| C5 developer approval | ingrain; Qodo pending rules — [Qodo docs](https://docs.qodo.ai/governance/rule-enforcement/suggested-rules); CodeRabbit approval delay — [CodeRabbit docs](https://docs.coderabbit.ai/guides/learnings) | Common |
| C6 hook / pre-commit / CI enforcement, no LLM at check time | ingrain; agent-hooks — [repo](https://github.com/gangjig/agent-hooks); TRACE deterministic tier | Mechanism commoditised; learned deterministic rules rare |
| C7 per-model violation profiles | Git AI `tool_model_breakdown` (acceptance, not rule violations) | Not found elsewhere |
| C8 HANDOFF.md | SessionFS, Baton, carryover, handoff-agent, agent-session-bridge (section 5) | Commoditised |
| C9 AGENTS.md rules block | Ruler, rulesync, ingrain `--agents-md`, carryover | Commoditised |

### Inferences
Competitor features the concept lacks (each observed in a cited source above):
- Shadow mode and staged promotion shadow → warn → block (ingrain); automatic demotion/disable of rules on negative signal (Cursor Bugbot); rule analytics over time (Qodo).
- PR-level signals: reviewer comments, accepted suggestion blocks, emoji reactions (Bugbot, Qodo, Greptile, Bito, ingrain).
- Organisation-wide scope, dashboards, API / MCP / CSV export of learned rules (CodeRabbit, Qodo).
- Rule lifecycle management — supersede / split / update of conflicting rules — and a semantic (model-based) tier for rules that cannot be expressed as patterns (TRACE).
- "Decisions" with recorded reasons and pre-edit simulation; personal local/global rule stores; a review UI (ingrain).
- Broad agent coverage for capture (Git AI: 14 agents) versus Claude Code transcripts only; token/cost tracking; attribution that survives rebase and squash (Git AI).
- True session conversion/resume between tools rather than a summary file (SessionFS, Baton).
- Memory hygiene such as citations and expiry (Copilot Memory: 28-day deletion).

Strategic reading (my inference):
- The defensible core is narrow: quality of correction detection (especially silent, pre-commit edits), precision of generated ast-grep rules proven by backtest, and the per-model profile. Everything around it is available free or bundled by platform vendors.
- The biggest threat is not the small OSS lookalike but platform vendors that already hold the signals at scale (Cursor's 44,000+ learned rules; GitHub's memory shared across agent, review and CLI) moving from prose to deterministic checks.
- Vendor lock-in of learned rules (Bugbot rules with no export; per-vendor memories) is a concrete opening for a local-first, repo-committed, tool-neutral rule set.

### Gaps
- Not assessed for lack of sources: Sourcegraph Amp/Cody, Continue, Cline/Roo, Graphite, Ellipsis, Sourcery, Baz, "continues", Beads, Basic Memory, AGENTS.md adoption figures.
- Pricing of any competitor was not researched.
- Many findings are marked [S] (search summary only). Only these pages were opened and read directly: ingrain repo, arXiv 2606.13174, Cursor Bugbot learning blog, CodeRabbit learnings docs, git-ai README, Claude Code memory docs (first part).
- I exceeded the suggested call budget and stopped; no Hacker News / Reddit sentiment was collected.
