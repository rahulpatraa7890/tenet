# Production-grade requirements for a local-first AI-code rule-enforcement CLI (state of late 2026)

Reading guide for the report writer:

- **[V]** = verified this session (page fetched or returned by a search on 2026-11-25).
- **[U]** = from the researcher's prior knowledge of that tool's documentation; the URL is the page where it is documented but it was NOT re-fetched this session. Treat as "very likely right, verify before quoting numbers or flag names".
- Tier labels are **the researcher's own judgement**, not sourced facts: **T1** = table stakes for a v1 that companies will install; **T2** = expected soon after (first 1-2 minor releases / first team pilots); **T3** = nice to have later.
- "The product" = the unreleased local-first single-binary CLI described in the brief. No web query used its name.

---

## 1. Rule lifecycle and rollout

### Takeaway
Every mature tool separates "a rule exists" from "a rule blocks": Semgrep has Monitor / Comment / Block, ESLint has off / warn / error plus bulk suppressions, SonarQube and Trunk only gate new code. The product already has changed-lines-only and suppression, but is missing an explicit non-blocking rollout mode, rule tests/fixtures, rule metadata, unused-suppression detection and a story for autofix, all of which are standard.

### Cited Findings

**Severity levels and non-blocking rollout**
- [V] Semgrep has three rule modes: **Monitor** (findings stay in the platform, developers are not notified, used "to evaluate their true positive rate"), **Comment** (also posts on PRs/MRs) and **Block** (also fails the check, exit code 1). New rulesets start in Monitor. Precedence when a rule is in several policies is Block > Comment > Monitor. There is also a Disabled state. — [Semgrep policies docs](https://docs.semgrep.dev/semgrep-code/policies), [ruleset default mode KB](https://docs.semgrep.dev/kb/rules/ruleset-default-mode)
- [V] The per-rule policy pages are now marked legacy; Semgrep is moving to "unified policies" that split detection from remediation policy. — [Semgrep unified policies](https://docs.semgrep.dev/semgrep-appsec-platform/unified-policies/overview)
- [V] ast-grep supports severities `error`, `warning`, `info`, `hint` and `off`; only error-level rules fail a scan. In SARIF they map to error / warning / note / none. — [ast-grep severity guide](https://ast-grep.github.io/guide/project/severity.html), [ast-grep source cloud_print.rs](https://docs.rs/crate/ast-grep/0.42.0/source/src/print/cloud_print.rs)
- [V] Users asked ast-grep for a CLI override of severity for a single run (so CI can fail on warnings without editing rule files). — [ast-grep issue 1061](https://www.github.com/ast-grep/ast-grep/issues/1061)
- [U] ESLint rules are `off` / `warn` / `error`; `--max-warnings N` turns warnings into a failing exit code in CI. — [ESLint rule configuration](https://eslint.org/docs/latest/use/configure/rules), [ESLint CLI reference](https://eslint.org/docs/latest/use/command-line-interface)
- [U] Ruff ships new or unstable rules behind "preview" mode before they become stable in a minor release. — [Ruff preview docs](https://docs.astral.sh/ruff/preview/)

**Baselines for existing violations**
- [V] ESLint "bulk suppressions": `--suppress-all`, `--suppress-rule <name>`, `--prune-suppressions`, `--suppressions-location`, `--pass-on-unpruned-suppressions`; writes `eslint-suppressions.json`, which the docs recommend committing. Only `error` rules are suppressed. Purpose: turn a rule on as error in a codebase with many old violations and enforce it for new code only. — [ESLint suppressions docs](https://eslint.org/docs/latest/use/suppressions)
- [V] Trunk "Hold the Line": by default it only reports issues on changed lines, at line granularity; `--show-existing` reveals the hidden ones. — [Trunk: deal with existing issues](https://docs.trunk.io/code-quality/overview/deal-with-existing-issues), [Trunk CLI reference](https://docs.trunk.io/cli/commands-reference/code-quality)
- [V] SonarQube "Clean as You Code": quality-gate conditions are set on **new code only**; adding conditions on overall code is discouraged. A "new code definition" must be set first; on PR branches new code is whatever changed in the branch. — [SonarQube Clean as You Code](https://docs.sonarsource.com/sonarqube-server/10.6/user-guide/clean-as-you-code), [SonarQube Cloud version](https://docs.sonarsource.com/sonarqube-cloud/managing-your-projects/project-analysis/clean-as-you-code)
- [V] reviewdog `-filter-mode` values are `added` (default), `diff_context`, `file`, `nofilter`. — [reviewdog repo](https://github.com/reviewdog/reviewdog), [reviewdog changelog](https://www.Github.com/reviewdog/reviewdog/blob/master/CHANGELOG.md)
- [V] Ruff `--add-noqa` inserts suppression comments for all existing violations (a baseline by annotation). — [Ruff cheatsheet (third-party)](https://blog.thecoatlessprofessor.com/cheatsheets/python/ruff/ruff-cheatsheet.pdf); primary: [Ruff linter docs](https://docs.astral.sh/ruff/linter/) [U]
- [U] Semgrep CLI has `--baseline-commit` to report only findings introduced since a commit. — [Semgrep CLI reference](https://semgrep.dev/docs/cli-reference)

**Suppression hygiene**
- [V] ast-grep: `ast-grep-ignore: <rule-id>` comments; a built-in `unused-suppression` rule flags stale directives, and `no-suppress-all` flags blanket suppressions. — [ast-grep severity / suppression guide](https://ast-grep.github.io/guide/project/severity.html)
- [V] ESLint exits non-zero on unused bulk suppressions unless pruned. — [ESLint suppressions docs](https://eslint.org/docs/latest/use/suppressions)
- [U] Ruff rule `RUF100` flags unused `noqa`; ESLint has `--report-unused-disable-directives`; Biome's `biome-ignore` comment requires an explanation text. — [Ruff rules](https://docs.astral.sh/ruff/rules/unused-noqa/), [ESLint CLI](https://eslint.org/docs/latest/use/command-line-interface), [Biome suppressions](https://biomejs.dev/analyzer/suppressions/)

**Autofix / suggested fixes**
- [V] ast-grep SARIF output attaches fix information to results (rules carry a `fix` field). — [ast-grep source](https://docs.rs/crate/ast-grep/0.42.0/source/src/print/cloud_print.rs); rule reference [U]: [ast-grep YAML reference](https://ast-grep.github.io/reference/yaml.html)
- [V] ESLint recommends running `--suppress-all` together with `--fix` so fixable violations get fixed rather than suppressed. — [ESLint suppressions docs](https://eslint.org/docs/latest/use/suppressions)
- [U] Semgrep rules have a `fix:` key, applied with `--autofix`, previewed with `--dryrun`. — [Semgrep autofix](https://semgrep.dev/docs/writing-rules/autofix)
- [U] Ruff and Biome both split fixes into **safe** and **unsafe**; unsafe fixes need an explicit flag (`--unsafe-fixes`, `--write --unsafe`). — [Ruff fix safety](https://docs.astral.sh/ruff/linter/#fix-safety), [Biome linter](https://biomejs.dev/linter/)

**Rule tests / fixtures**
- [V] ast-grep: `ast-grep test` reads `rule-tests/<rule>-test.yml` with an `id`, a `valid` list and an `invalid` list, plus generated `__snapshots__`. Flags: `--skip-snapshot-tests`, `--update-all` / `-U`, `--interactive`. Failures are reported as `N` (noisy: valid code was flagged) or `M` (missing: invalid code not flagged). Since 0.51.2 it fails if a test id matches no rule or no cases run. — [ast-grep test-rule guide](https://ast-grep.github.io/guide/test-rule.html)
- [U] Semgrep: test files annotated with `# ruleid: <id>` and `# ok: <id>` comments, run with `semgrep --test`. — [Semgrep testing rules](https://semgrep.dev/docs/writing-rules/testing-rules)
- [U] ESLint ships `RuleTester` with valid / invalid cases and expected fix output. — [ESLint Node.js API: RuleTester](https://eslint.org/docs/latest/integrate/nodejs-api#ruletester)

**Rule metadata, ownership, versioning**
- [U] ast-grep rules have `id`, `message`, `severity`, `note`, `url`, `metadata` (free-form), `files`, `ignores`. Semgrep rules require `id`, `message`, `severity`, `languages` and a pattern, plus free-form `metadata` (category, CWE, references, confidence). — [ast-grep YAML reference](https://ast-grep.github.io/reference/yaml.html), [Semgrep rule syntax](https://semgrep.dev/docs/writing-rules/rule-syntax)
- [V] ast-grep `scan --inspect` shows which rules are enabled and at what severity (debugging "why did this rule not fire"). — [ast-grep severity guide](https://ast-grep.github.io/guide/project/severity.html)
- [U] Ruff has a written versioning policy stating what counts as breaking (e.g. a rule becoming stable/default happens in minor versions). — [Ruff versioning](https://docs.astral.sh/ruff/versioning/)

**Shareable rule packs, registries, import**
- [V] Semgrep Community Edition ships 2,800+ registry rules; since Dec 2024 Semgrep-maintained rules are under the "Semgrep Rules License v1.0", limiting them to internal, non-competing, non-SaaS use. — [Semgrep: important updates to Semgrep OSS](https://semgrep.dev/blog/2024/important-updates-to-semgrep-oss), [The New Stack on Opengrep](https://thenewstack.io/opengrep-launches-as-free-fork-after-semgrep-license-shift/)
- [U] ESLint shareable configs are npm packages; Biome and Ruff use `extends` / `extend` to inherit another config file; Biome has `biome migrate eslint` and `biome migrate prettier` to import existing configs. — [ESLint shareable configs](https://eslint.org/docs/latest/extend/shareable-configs), [Biome migrate guide](https://biomejs.dev/guides/migrate-eslint-prettier/), [Ruff config discovery](https://docs.astral.sh/ruff/configuration/)
- [U] Danger keeps rules as code in a `Dangerfile` with `message()`, `warn()`, `fail()` levels and posts one consolidated PR comment. — [Danger JS](https://danger.systems/js/)

### Inferences (researcher's judgement, with tiers)
- **T1 - Per-rule mode with a non-blocking state.** A rule learned by an LLM is exactly the kind of rule Semgrep keeps in Monitor first. Minimum: `severity: error|warning|info|off` in the rule YAML (ast-grep already supports it, so it is nearly free) and a documented convention that newly approved rules start as warning. A separate "monitor" (record hits, tell nobody) mode is T2.
- **T1 - Stale-suppression detection.** The product has inline suppressions; ast-grep already has `unused-suppression`. Without it suppressions rot. Requiring a reason on the suppression comment (Biome style) is T2.
- **T1 - Rule metadata in the YAML**: rationale, origin (which sessions/corrections it was learned from), created date, approver, link. This is the audit trail for a company and costs nothing since rules are committed files. A named owner / CODEOWNERS mapping is T2.
- **T1 - Rule tests.** A learned rule with no valid/invalid fixture is unreviewable. The product already has the raw material (the correction it learned from is an invalid/valid pair). Emitting ast-grep-style test files at approval time and running them in CI is a strong differentiator and cheap. Snapshot workflow is T2.
- **T2 - Whole-repo baseline.** Changed-lines-only covers the daily case (same as Trunk Hold the Line and reviewdog `added`), but teams also ask "how many existing violations does this rule have?" before approving it. A `--all` scan with a count, and optionally an ESLint-style committed suppressions file, is expected soon after v1. Changed-lines-only also misses violations caused on untouched lines; say so in docs.
- **T2 - Autofix.** ast-grep `fix` is available; mark every learned fix as "unsafe/suggested" by default (Ruff/Biome split) because LLM-written rewrites are not guaranteed semantics-preserving. Feeding the suggested fix back to the agent is more valuable than writing files directly.
- **T2 - Rule health / expiry.** I found no mainstream linter that expires rules automatically; this is a gap in the market rather than a norm. Hit counts, false-alarm counts and "never fired in N days" are still what a reviewer needs to prune rules, and the product already records false alarms.
- **T2 - Import** of existing ast-grep rule directories (trivial) and Semgrep YAML (partial). **T3 -** ESLint/Ruff config import (those are config for built-in rules, not pattern rules, so the mapping is weak) and an org-wide registry / shareable packs (a git repo or npm package of YAML with an `extends` key is enough at first).
- Licensing caution: do not bundle or auto-import Semgrep-maintained registry rules; their license forbids competing/SaaS use.

### Gaps
- No primary source found for automatic rule expiry or "rule health" scoring in any of the named tools; treated as inference.
- Trunk's and SonarQube's current rule-ownership features (who owns a rule) were not researched.
- Semgrep's current severity vocabulary (Low/Medium/High/Critical vs older INFO/WARNING/ERROR) not re-verified.
- The ESLint version that introduced bulk suppressions is not stated on the docs page fetched.

---

## 2. Output and integrations

### Takeaway
SARIF 2.1.0 plus native GitHub annotations, JSON and JUnit are the common denominator across Ruff, Biome, ast-grep and Semgrep, and all of them also emit a GitLab format. GitHub Actions alone is not enough for company adoption; the cheap way to cover other CI systems is standard output formats plus a documented one-line CI recipe, and the cheap way to cover hook managers is a `.pre-commit-hooks.yaml` and lefthook/husky snippets.

### Cited Findings

**SARIF and GitHub code scanning**
- [V] GitHub code scanning accepts only SARIF 2.1.0. Required: `tool.driver.name`, rule `id`, `shortDescription.text`, `fullDescription.text`, `help.text`, result `message.text`, `locations[]`, `partialFingerprints`. Limits: 10 MB gzip per file, 20 runs per file, 25,000 results per run (top 5,000 shown), 25,000 rules per run. Without `partialFingerprints` users may see duplicate alerts (the `upload-sarif` action can compute them). An alert shows in a PR check only if all its lines are in the PR diff. `level` is note / warning / error; `security-severity` 0-10 maps to low/medium/high/critical. — [GitHub SARIF support](https://docs.github.com/en/code-security/code-scanning/integrating-with-code-scanning/sarif-support-for-code-scanning)
- [V] Biome added `--reporter=sarif` in v2.4.0, and also has `github`, `junit`, `gitlab` reporters, multiple reporters at once, and `--reporter-file`. — [Biome reporters](https://biomejs.dev/reference/reporters), [Biome 2.4.0 changelog](https://biomejs.dev/internals/changelog/version/2-4-0/)
- [V] Ruff output formats include text, json, json-lines, junit, grouped, github, gitlab, pylint, azure; SARIF support was merged (PR 9078). — [Ruff on PyPI](https://pypi.org/project/ruff), [Ruff SARIF branch benchmark](https://codspeed.io/astral-sh/ruff/branches/C-Hipple:feature-add-sarif-output); settings reference [U]: [Ruff output-format](https://docs.astral.sh/ruff/settings/#output-format)
- [V] ast-grep itself can print SARIF and sets rule id and fix info per result. — [ast-grep source](https://docs.rs/crate/ast-grep/0.42.0/source/src/print/cloud_print.rs)
- [V] Semgrep documents its JSON and SARIF fields. — [Semgrep JSON and SARIF](https://semgrep.dev/docs/semgrep-appsec-platform/json-and-sarif)
- [V] GitLab CI has an `artifacts:reports` mechanism including code-quality and SARIF report types. — [GitLab artifacts reports](https://docs.gitlab.com/ee/ci/yaml/artifacts_reports/)
- [U] Code scanning is free on public repos; on private repos it needs the paid GitHub Code Security (formerly Advanced Security) product, so SARIF upload cannot be the only PR surface. — [About code scanning](https://docs.github.com/en/code-security/code-scanning/introduction-to-code-scanning/about-code-scanning)

**PR annotations and check runs**
- [V] reviewdog reporters include `github-check` and `github-pr-review` (inline review comments); since v0.10.0 `github-check` does not report outside the diff by default. — [reviewdog changelog](https://www.Github.com/reviewdog/reviewdog/blob/master/CHANGELOG.md)
- [U] reviewdog also has reporters for GitLab MR discussions, Bitbucket Code Insights and Gerrit, and accepts a generic `rdjson` input format, so any tool that prints a known format gets all those platforms. — [reviewdog README](https://github.com/reviewdog/reviewdog)
- [U] GitHub workflow commands (`::error file=...,line=...::msg`) create inline annotations with no API token; this is what the Ruff/Biome `github` formats print. — [GitHub workflow commands](https://docs.github.com/en/actions/reference/workflows-and-actions/workflow-commands)

**Editor integration**
- [U] ast-grep ships `ast-grep lsp` and a VS Code extension that surfaces project rules as diagnostics and code actions. — [ast-grep editor integration](https://ast-grep.github.io/guide/tools/editors.html)

**Hook managers**
- [V] pre-commit framework: a tool repo needs `.pre-commit-hooks.yaml` with `id`, `name`, `entry`, `language` (optional `types`, `stages`, `pass_filenames`). Languages include `golang`, `rust`, `dotnet` (packs and installs a global tool via the system dotnet CLI), `docker`, `docker_image`, and `system` (renamed `unsupported` in 4.4.0) / `script` (renamed `unsupported_script`). `SKIP=<id>` skips one hook; `pre-commit uninstall` removes the hook and restores previous hooks if installed in migration mode. Stages include pre-commit, pre-push, commit-msg, manual and others. — [pre-commit.com](https://pre-commit.com/)
- [U] lefthook and husky both take ownership of the hooks directory (husky via `core.hooksPath`), so a tool that writes directly to `.git/hooks/pre-commit` is silently bypassed or overwrites the team's manager. — [lefthook docs](https://lefthook.dev/), [husky docs](https://typicode.github.io/husky/)

### Inferences (researcher's judgement, with tiers)
- **T1 - `--format json` and `--format github`** on the check command. GitHub annotations via workflow commands are the lowest-cost PR surface and work on private repos without Code Security.
- **T1 - Coexist with existing hook managers.** `init` must detect `core.hooksPath`, husky, lefthook and pre-commit, and add itself to their config (or print the snippet) rather than writing `.git/hooks` directly. This is the most likely first-day failure in a company repo.
- **T1 - Documented generic CI recipe** (download pinned binary, verify checksum, run `check --ci`, exit code) for GitLab, Azure DevOps, Bitbucket, Jenkins. A GitHub-only Action excludes a large share of companies.
- **T2 - SARIF 2.1.0** with stable `partialFingerprints` and rule help text (ast-grep's own SARIF can be passed through but should carry the product's rule ids and rationale). **T2 - JUnit XML** and **GitLab Code Quality JSON**.
- **T2 - `.pre-commit-hooks.yaml`** in a public repo. Note the pre-commit `dotnet` language builds from source with the dotnet SDK, which does not fit a Native AOT binary; the realistic choices are `system`/`unsupported` (binary already installed) or a `docker_image` hook.
- **T2 - reviewdog compatibility** (rdjson or SARIF) gives Bitbucket/Gerrit/GitLab inline comments without writing them.
- **T3 - Editor extension / LSP.** For this product the agent hook is the "editor integration"; human-typed code gets feedback at pre-commit. A thin LSP wrapper over `ast-grep lsp` pointed at the approved rules directory is cheap, so it could move to T2 if users ask.
- The planned MCP server fits here: it is how agents without hook support can query the rules.

### Gaps
- Exact current annotation limits for GitHub workflow commands were not verified.
- JetBrains plugin norms were not researched.
- Bitbucket and Azure DevOps native report formats were not verified (Ruff's `azure` format suggests logging commands exist).

---

## 3. Team and enterprise needs

### Takeaway
For a local-first tool most "enterprise" boxes are ticked by design (no server, rules in git), and the real blockers are network and provider flexibility: proxy, custom CA, and pointing the LLM call at a company gateway (Bedrock, Vertex, Azure OpenAI, LiteLLM, any OpenAI-compatible base URL). The biggest functional gap is that learning data lives in a per-developer SQLite file, so teams do not share what was learned until a rule is approved.

### Cited Findings
- [V] Claude Code documents two separate enterprise network concepts that can be combined: a **corporate proxy** (`HTTPS_PROXY`) for routing/monitoring, and an **LLM gateway** (base-URL override) that handles auth and provider-compatible endpoints; it documents Bedrock (`CLAUDE_CODE_USE_BEDROCK`, `AWS_REGION`), Vertex (`ANTHROPIC_VERTEX_PROJECT_ID`, `CLOUD_ML_REGION`) and LiteLLM setups. — [Claude Code LLM gateway](https://code.claude.com/docs/en/llm-gateway), [Claude Code third-party integrations](https://code.claude.com/docs/en/third-party-integrations.md)
- [V] clig.dev: a CLI that makes network calls should honour `HTTP_PROXY`, `HTTPS_PROXY`, `ALL_PROXY`, `NO_PROXY`. — [clig.dev](https://clig.dev/)
- [V] Config precedence norm: flags > environment variables > project config > user config > system config. — [clig.dev](https://clig.dev/)
- [V] Semgrep policy modes are managed centrally in its hosted platform and applied across repos. — [Semgrep policies docs](https://docs.semgrep.dev/semgrep-code/policies)
- [V] ESLint recommends committing the suppressions file "so all developers share the same suppressions" (shared state via git, no server). — [ESLint suppressions docs](https://eslint.org/docs/latest/use/suppressions)
- [V] A repo-controlled setting that redirected an AI tool's API traffic to an attacker's server leaked the developer's API key (CVE-2026-21852). — [Check Point Research](https://blog.checkpoint.com/research/check-point-researchers-expose-critical-claude-code-flaws/)
- [U] Biome v2 supports nested configs for monorepos (`"root": false`, `"extends": "//"`); Ruff uses hierarchical config discovery (closest `pyproject.toml`/`ruff.toml` wins) with `extend`. — [Biome big projects guide](https://biomejs.dev/guides/big-projects/), [Ruff configuration](https://docs.astral.sh/ruff/configuration/)
- [U] ast-grep rules can be scoped with `files` / `ignores` globs per rule, and one project config can list several rule directories. — [ast-grep project config](https://ast-grep.github.io/reference/sgconfig.html)
- [U] .NET `HttpClient` honours the proxy environment variables and uses the OS trust store on Windows/macOS and OpenSSL (`SSL_CERT_FILE` / `SSL_CERT_DIR`) on Linux. — [HttpClient.DefaultProxy](https://learn.microsoft.com/dotnet/api/system.net.http.httpclient.defaultproxy)

### Inferences (researcher's judgement, with tiers)
- **T1 - Provider flexibility:** configurable base URL + model name + API-key env var for any OpenAI-compatible endpoint (covers LiteLLM, Azure OpenAI-compatible routes, most internal gateways), plus Anthropic and Ollama. Native Bedrock/Vertex auth (SigV4, Google ADC) is **T2**; most enterprises with those already run a gateway.
- **T1 - Proxy and custom CA work out of the box and are tested.** Native AOT trimming and TLS-inspecting proxies are a classic failure; `doctor` should test the LLM endpoint and print the certificate error clearly.
- **T1 - LLM endpoint settings must not be overridable by repo-committed config without consent** (see section 4; direct lesson from CVE-2026-21852). Keys only from env / user-level config / OS keychain, never from the repo.
- **T1 - A one-page "what leaves your machine" document:** exactly which text is sent to the LLM (after redaction), when, to which host; that enforcement is fully offline; where the SQLite file is and how to delete it. For a local tool this page replaces most of a security questionnaire.
- **T1 - Offline / air-gapped enforcement:** checking, hooks and CI must make zero network calls (no update check, no telemetry) when configured so. Learning with Ollama covers offline learning.
- **T1 - Monorepo basics:** rule `files`/`ignores` globs and running from any subdirectory. **T2 -** nested rule directories / config inheritance per package and multi-language repos beyond the first languages.
- **T2 - Team sharing of learning.** Options, cheapest first: (a) export/import of candidate rules as files so a proposal goes through a normal PR; (b) a committed "pending rules" directory; (c) a hosted or self-hosted sync service. (a)/(b) keep the local-first promise and should come first. Never commit the raw SQLite (binary merge conflicts, transcript content, secrets).
- **T2 - Central policy for organisations:** an `extends:` pointing at a shared rules repo, with a lock/pin, mirrors how ESLint shareable configs and Ruff `extend` work.
- **T2 - Audit trail:** approvals, disables and false-alarm marks should be visible in git history (rules are files, so mostly free); a local append-only log of hook blocks is extra.
- **T3 - SSO/RBAC, data residency, SOC 2:** only relevant once there is a hosted component (dashboard, sync). SOC 2 is an attestation about a service organisation's controls, so a purely local binary has nothing to attest; buyers will instead ask for the supply-chain items in section 4 and the data-flow page. If a hosted tier is planned, expect SOC 2 Type II to be asked for by mid-size buyers before purchase.

### Gaps
- No primary source was fetched on SOC 2 expectations for dev tools; the statement above is the researcher's understanding and should be checked before it goes in a report.
- Custom CA env var documentation for Claude Code (`NODE_EXTRA_CA_CERTS`) was not confirmed in search results.
- How CodeRabbit / Semgrep share "learnings"/memories across a team was not researched in depth (CodeRabbit has a "learnings" feature; details unverified).
- Azure OpenAI's current OpenAI-compatible endpoint shape was not verified.

---

## 4. Supply-chain and security hygiene

### Takeaway
2026 has seen a run of disclosed attacks where merely opening or operating on an untrusted repository executes code through repo-level hook/config files in AI coding tools; a product whose whole mechanism is "install agent hooks and git hooks in the repo" sits directly on that attack surface and must have an explicit trust model. Separately, signed releases with published checksums and build-provenance attestations are now cheap (GitHub artifact attestations) and expected.

### Cited Findings

**Malicious repo config / hook attacks**
- [V] Check Point Research (25 Feb 2026): **CVE-2025-59536** - repository-level configuration in Claude Code could bypass trust prompts so MCP integrations initialised before approval, and repository-defined hooks ran arbitrary shell commands at session start; opening an untrusted project was enough. **CVE-2026-21852** - a repo-controlled setting redirected API traffic, including the auth header, to an attacker server before trust was confirmed, leaking the API key. Fixes: stronger trust prompts, no external tool execution and no API calls before trust confirmation. — [Check Point blog](https://blog.checkpoint.com/research/check-point-researchers-expose-critical-claude-code-flaws/)
- [V] "GitSpawn" (Manifold Security, Sept 2026): agents run `git status` / `git diff` in the background and git reads `core.fsmonitor` from the repo's own `.git/config`, giving code execution; eight flaws across seven CLI coding agents; some were still unpatched at the September retest. Mitigation: inspect `.git/config` for `core.fsmonitor` and `core.hooksPath` on repos received as raw files; vendors now strip these settings on background git calls. — [Cloud Security Alliance research note](https://labs.cloudsecurityalliance.org/research/csa-research-note-ai-coding-agent-git-config-rce-20260904-cs/), [The Hacker News](https://thehackernews.com/2026/09/malicious-git-configs-can-make-claude.html)
- [V] **CVE-2026-26268** (Cursor, rated high): the agent executed malicious pre-commit hooks embedded in a repository during autonomous git operations. — [dev.to write-up](https://dev.to/toniantunovic/cve-2026-26268-how-cloning-a-repo-can-now-execute-attacker-code-in-your-ai-ide-j9m) (secondary source; CVE status of less-covered items in this cluster is reported inconsistently across sources)
- [U] ast-grep project config can register custom languages by loading a tree-sitter **dynamic library** from a path in `sgconfig.yml`; loading a config from an untrusted repo could therefore load native code. — [ast-grep custom language](https://ast-grep.github.io/advanced/custom-language.html)
- [U] Prompt injection is ranked the top LLM application risk by OWASP (LLM01). — [OWASP GenAI LLM01](https://genai.owasp.org/llmrisk/llm01-prompt-injection/)

**Provenance, signing, SBOM**
- [V] GitHub artifact attestations: add `actions/attest-build-provenance` (now a wrapper over `actions/attest`) with `attestations: write` permission; signing uses a short-lived Sigstore certificate; consumers run `gh attestation verify <file> -R owner/repo`. Gives SLSA v1.0 Build Level 2 by itself and Level 3 with reusable workflows. Free for public repos; private repos need GitHub Enterprise Cloud. SBOM attestations use `--predicate-type`. — [GitHub artifact attestations docs](https://docs.github.com/en/actions/concepts/security/artifact-attestations), [using artifact attestations](https://docs.github.com/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds), [gh attestation verify](https://cli.github.com/manual/gh_attestation_verify), [GitHub blog on SLSA 3](https://github.blog/enterprise-software/devsecops/enhance-build-security-and-reach-slsa-level-3-with-github-artifact-attestations/)
- [V] Homebrew requires downloaded archives to be verified with SHA-256 and versioned, immutable release sources. — [Homebrew Acceptable Formulae](https://docs.brew.sh/Acceptable-Formulae)
- [V] Windows: EV certificates no longer give instant SmartScreen reputation; Microsoft recommends its Artifact Signing service (formerly Trusted Signing, about $10/month); reputation accrues to a consistent signing identity over time and can reset when the certificate changes. Sources conflict on whether EV still builds trust faster. — [Microsoft SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation), [Best practices for SmartScreen AppRep](https://textslashplain.com/2024/11/15/best-practices-for-smartscreen-apprep/)
- [U] OpenSSF Scorecard checks include Signed-Releases, Pinned-Dependencies, Token-Permissions, Dangerous-Workflow, Security-Policy, SBOM, Branch-Protection, Fuzzing, Vulnerabilities. — [Scorecard checks](https://github.com/ossf/scorecard/blob/main/docs/checks.md); badge programme: [OpenSSF Best Practices](https://www.bestpractices.dev/)
- [U] SLSA build levels and Sigstore keyless blob signing with cosign. — [SLSA levels](https://slsa.dev/spec/v1.0/levels), [cosign blob signing](https://docs.sigstore.dev/cosign/signing/signing_with_blobs/)
- [U] macOS: CLI binaries distributed outside the App Store need Developer ID signing with hardened runtime and notarization to pass Gatekeeper when quarantined. — [Apple notarization](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution)

### Inferences (researcher's judgement, with tiers)
- **T1 - Explicit trust model for repo-supplied content.** Decide and document: (1) rule YAML from the repo is data, never code - disable or reject ast-grep features that load native libraries (custom language `.so`/`.dll`) or run commands, unless the user opts in at user level; (2) repo config cannot change the LLM endpoint, API key source, or hook command path; (3) the hook entries the tool writes into agent config contain only a fixed invocation of the installed binary, no repo-relative script; (4) the binary's own background git calls should neutralise `core.fsmonitor` / `core.hooksPath` (e.g. `-c core.fsmonitor=false`) - the GitSpawn class applies to any tool that shells out to git in an untrusted repo, and this tool does exactly that for changed-lines detection.
- **T1 - Rules arriving by `git pull` are a supply-chain input.** A teammate (or attacker with PR access) can add a rule whose `fix` rewrites code or whose message carries instructions that the agent will read when blocked. Mitigations: rule changes go through code review (CODEOWNERS on the rules directory), autofix off for agent-facing output unless reviewed, and rule messages treated as untrusted text when surfaced to an agent.
- **T1 - Prompt-injection posture for the learning step.** Transcript and repo text sent to the LLM are attacker-influenced. The human approval flow is the main control and should be described as such; the LLM call should have no tools, structured output only, and proposed rules should be validated (parse, run tests, show hit count) before approval. A poisoned transcript could propose an over-broad rule that blocks work (denial of service) or a rule with a malicious `fix`.
- **T1 - Checksums (SHA-256) published with every release, signed Windows binaries, signed and notarized macOS binaries, `SECURITY.md` with a private disclosure channel** (GitHub private vulnerability reporting). Already-planned code signing covers part of this.
- **T1 - Bundled ast-grep hygiene:** pin an exact version, verify its checksum at build time, record version and license in `--version`/`doctor` output and in a third-party notices file, re-sign the bundled binary on macOS/Windows (an unsigned child executable extracted at runtime triggers Gatekeeper/AV), and have a process to ship a patch release when ast-grep has a security fix.
- **T2 - Build-provenance attestation** via GitHub artifact attestations (near-zero effort if releases are built in Actions on a public repo; needs Enterprise Cloud if the repo is private). **T2 - SBOM** (CycloneDX or SPDX) attached to releases. **T2 - OpenSSF Scorecard** run and the Action pinned by commit SHA with minimal token permissions; the product's own GitHub Action should be documented with SHA pinning.
- **T3 - Reproducible builds** (hard with Native AOT across platforms; provenance attestation is the practical substitute) and the OpenSSF Best Practices badge.
- Secret redaction (planned) should be described precisely (which detectors, applied before storage or only before sending) because the SQLite file itself becomes a store of transcript content.

### Gaps
- No public incident was found of a linter/hook tool (as opposed to an AI agent) being exploited through learned or shared rules; the rule-as-attack-vector point is inference.
- The Cursor CVE detail comes from a secondary write-up; the vendor advisory was not fetched.
- Whether `actions/attest` supports the product's exact release layout (npm wrapper packages, winget) was not checked; npm has its own provenance feature (not researched this session).
- Current Apple notarization requirements for bare CLI binaries were not re-verified.

---

## 5. Developer experience expected of modern CLIs

### Takeaway
clig.dev remains the reference: JSON output, meaningful exit codes, stdout/stderr discipline, quiet/debug modes, dry-run, easy uninstall, and no phoning home without consent. For a tool that installs hooks into other tools' config files, `doctor` and clean `uninstall` are not polish; they are what makes a team willing to try it.

### Cited Findings
- [V] clig.dev guidance: `--json` for machine output and `--plain` for line-based text; "Return zero exit code on success, non-zero on failure" with codes mapped to the main failure modes; primary output on stdout, messages on stderr; `-q/--quiet`; `-d/--debug` (avoid `-v` ambiguity); `-n/--dry-run`; disable colour when not a TTY or `NO_COLOR` is set; rewrite expected errors for humans and point to the fix; for unexpected errors give debug info and a bug-report path; "Make it easy to uninstall" with instructions beside the install instructions; "If possible, distribute as a single binary"; keep changes additive and "Warn before you make a non-additive change". — [clig.dev](https://clig.dev/)
- [V] clig.dev on telemetry: "Do not phone home usage or crash data without consent"; prefer opt-in; if opt-out, say so clearly at first run and make it easy to disable; be explicit about what, why, how anonymous, and retention; alternatives are instrumenting docs and downloads and talking to users. — [clig.dev](https://clig.dev/)
- [V] Go telemetry: the 2023 proposal for on-by-default telemetry drew strong objection; the Go lead switched the design to opt-in, accepting that fewer systems would report; Go 1.23 shipped with upload off by default. — [Russ Cox: Opting In to Transparent Telemetry](https://research.swtch.com/telemetry-opt-in), [The Register, Feb 2023](https://www.theregister.com/2023/02/10/googles_go_programming_language_telemetry_debate/), [The Register, May 2023](https://www.theregister.com/2023/05/17/googles_go_data_collection/)
- [V] Counter-examples that are opt-out: Homebrew analytics and VS Code telemetry are on by default; Rust removed telemetry in 2019. — [The Register, Feb 2023](https://www.theregister.com/2023/02/10/googles_go_programming_language_telemetry_debate/)
- [V] pre-commit provides `uninstall` that restores the previous hooks, and a `SKIP` env var to bypass a single hook rather than everything with `--no-verify`. — [pre-commit.com](https://pre-commit.com/)
- [V] ast-grep `--inspect` explains which rules are active and why (diagnostics for "nothing happened"). — [ast-grep severity guide](https://ast-grep.github.io/guide/project/severity.html)
- [U] .NET CLI telemetry is opt-out via `DOTNET_CLI_TELEMETRY_OPTOUT`; Homebrew documents exactly what it collects; a cross-tool `DO_NOT_TRACK=1` convention exists. — [.NET CLI telemetry](https://learn.microsoft.com/dotnet/core/tools/telemetry), [Homebrew analytics](https://docs.brew.sh/Analytics), [Console Do Not Track](https://consoledonottrack.com/)
- [U] Semgrep sends pseudonymous metrics by default only when rules are fetched from its registry (`--metrics auto`), with `on`/`off` overrides. — [Semgrep metrics](https://docs.semgrep.dev/metrics) (page redirected; content not read this session)
- [U] Config schema norm: Biome publishes a JSON Schema referenced by `$schema` in `biome.json`; ast-grep publishes JSON Schemas for rule YAML usable with the YAML language server. — [Biome configuration](https://biomejs.dev/reference/configuration/), [ast-grep schemas](https://github.com/ast-grep/ast-grep/tree/main/schemas)
- [U] Update notices: GitHub CLI prints an update notice and lets users disable it with `GH_NO_UPDATE_NOTIFIER`. — [gh environment](https://cli.github.com/manual/gh_help_environment)
- [U] Ruff documents its versioning and deprecation policy, and benchmarks against other linters as a headline feature. — [Ruff versioning](https://docs.astral.sh/ruff/versioning/), [Ruff docs home](https://docs.astral.sh/ruff/)

### Inferences (researcher's judgement, with tiers)
- **T1 - `doctor`:** checks binary version, bundled ast-grep runs, each agent hook is installed and points at this binary, git hook is installed and not shadowed by `core.hooksPath`/husky/lefthook, config and every rule YAML parse, database opens and schema version matches, LLM endpoint reachable (optional), and prints a pasteable report with secrets removed.
- **T1 - `uninstall` / clean removal:** removes only the entries it added to agent settings and git hooks (leave other tools' hooks intact), restores any hook it replaced, and says what is left (rules directory, database). Hook entries should be marked so they can be found again.
- **T1 - Stable, documented exit codes** that distinguish "violations found" from "tool error" from "config invalid" (fail-open hooks vs fail-closed CI depends on this distinction). **T1 - `--json`** on check and list commands; **T1 - `--quiet`/`--verbose`**, `NO_COLOR`, messages on stderr.
- **T1 - Error messages that name the rule, file:line, rationale, and how to suppress or report a false alarm.** For this product the message is also read by an AI agent, so it must tell the agent what to do instead; this is a product-specific requirement with no direct precedent in the linters surveyed.
- **T1 - A bypass that is narrower than `--no-verify`** (pre-commit's `SKIP` pattern) and is recorded.
- **T1 - Hook performance budget.** Agent hooks run on every edit and pre-commit on every commit; state a budget (for example tens of milliseconds for the per-edit hook) and test it in CI. Native AOT start-up helps; spawning ast-grep per file may not.
- **T1 - No telemetry by default.** Given the Go episode and that this tool reads AI transcripts and source code, opt-out telemetry would be a credibility risk out of proportion to its value. If added later: opt-in, documented fields, `DO_NOT_TRACK` honoured. Crash reporting: write a local crash file and offer a pre-filled issue link (clig.dev pattern) rather than uploading.
- **T1 - Docs:** quick start, how hooks work per agent, the data-flow page, rule format reference, CI recipes, troubleshooting, uninstall. **T1 - SemVer statement** covering CLI flags, exit codes, rule YAML schema, JSON output and the database (with automatic migrations and a downgrade story).
- **T2 - Update notice** (not self-update): because the tool is installed through winget/Homebrew/npm, self-update fights the package manager; a notice that can be turned off, and that never runs in hooks or CI, is the norm. **T2 - shell completions, `--dry-run` on `init`/`uninstall`/learning, JSON Schema for config and rule YAML, config validation command, changelog and migration notes.**
- **T3 - Published benchmarks, examples gallery.**

### Gaps
- clig.dev does not cover shell completions or self-update; those tiers are judgement.
- Semgrep's metrics page was not read (redirect), so its exact defaults are unverified.
- No source on crash-reporting norms specific to Native AOT binaries.

---

## 6. Observability and proof of value

### Takeaway
I found little primary documentation this session on what buyers expect as "proof of value" metrics for this category; what is established is that the mature tools frame value around new-code quality gates and a monitor-then-block funnel, both of which imply counting findings by rule, by mode and over time. The product already captures the events needed; the missing piece is a report command and export.

### Cited Findings
- [V] Semgrep's Monitor mode exists specifically so teams can "evaluate their true positive rate" for a rule before it reaches developers, i.e. per-rule precision is a first-class metric in rollout. — [Semgrep policies docs](https://docs.semgrep.dev/semgrep-code/policies)
- [V] Semgrep published a 2026 post on "preventing vulnerable code from merging without blocking developers" (title only; content not read). — [Semgrep blog](https://semgrep.dev/blog/2026/preventing-vulnerable-code-from-merging-without-blocking-developers)
- [V] SonarQube's recommended gate measures new code only (issues introduced = 0, ratings on new code). — [SonarQube Clean as You Code](https://docs.sonarsource.com/sonarqube-server/10.6/user-guide/clean-as-you-code)
- [V] GitHub code scanning tracks alerts across runs using fingerprints, which is what makes "fixed / still open / new" trend reporting possible from SARIF. — [GitHub SARIF support](https://docs.github.com/en/code-security/code-scanning/integrating-with-code-scanning/sarif-support-for-code-scanning)
- [V] clig.dev suggests learning about usage without telemetry by instrumenting docs and downloads and talking to users. — [clig.dev](https://clig.dev/)

### Inferences (researcher's judgement, with tiers)
- **T2 - `stats`/`report` command** (local, from SQLite) with: violations caught per rule and per stage (agent edit / pre-commit / CI); how many were fixed vs suppressed vs marked false alarm (this is the false-positive rate per rule); rules never triggered; rules learned, approved, rejected, disabled over time; repeat corrections avoided (the same correction no longer appearing in transcripts is the product's unique value metric). Output as table, `--json` and CSV.
- **T2 - "Caught before commit" framing.** The strongest honest claim is stage shift: a violation stopped at agent-edit time never reaches review. Count by stage rather than inventing a "time saved" number; if a time figure is shown, show the assumption (minutes per review round-trip) as a user-editable input.
- **T3 - Team aggregation and dashboard:** needs shared data (section 3). A cheap interim is CI writing a JSON summary artifact per run that anyone can aggregate, or uploading SARIF so GitHub shows the trend.
- **T3 - AI code share** (how much code was agent-written): the tool sees agent edit hooks, so it can count agent-edited lines that pass through it, but it cannot see human edits outside commits, so label it as "agent edits checked", not "AI share of codebase".
- Be careful with vanity metrics: buyers of code-quality tools have been burned by "issues found" counts; precision (false-alarm rate) and rules actually kept after N weeks are more persuasive.

### Gaps
- No primary source fetched on what metrics Semgrep, CodeRabbit, Trunk or SonarQube dashboards actually show, or on buyer expectations; this whole section is mostly inference and needs a dedicated pass.
- No verified source on "AI code share" measurement standards (vendor metrics APIs, attribution specs) in late 2026.

---

## 7. Open-source and business model patterns

### Takeaway
The dominant pattern is a free local engine/CLI with money made on a hosted team layer (policy, dashboards, PR bot) or enterprise support; Semgrep shows the risk of later tightening licences (it triggered the Opengrep fork). Bundling MIT-licensed ast-grep is unproblematic if the notice is shipped.

### Cited Findings
- [V] Semgrep (Dec 2024) renamed its OSS to Community Edition, put Semgrep-maintained rules under the "Semgrep Rules License v1.0" (internal, non-competing, non-SaaS use only) and moved some previously experimental engine features to the logged-in commercial engine; the CE engine remains LGPL 2.1. Cross-file taint analysis is a paid (Pro) feature. — [Semgrep: important updates to Semgrep OSS](https://semgrep.dev/blog/2024/important-updates-to-semgrep-oss), [Semgrep vs Opengrep comparison](https://semgrep.dev/docs/faq/comparisons/opengrep)
- [V] In response, a group of security vendors forked Semgrep CE at v1.100.0 as **Opengrep** (LGPL 2.1) in early 2025. — [InfoQ](https://www.infoq.com/news/2025/02/semgrep-forked-opengrep), [Aikido: why we forked Semgrep](https://aikido.dev/blog/launching-opengrep-why-we-forked-semgrep), [The New Stack](https://thenewstack.io/opengrep-launches-as-free-fork-after-semgrep-license-shift/)
- [V] Semgrep's hosted platform is where policy modes (Monitor/Comment/Block), PR comments and notifications live. — [Semgrep policies docs](https://docs.semgrep.dev/semgrep-code/policies)
- [V] CodeRabbit (closed-source, hosted PR reviewer) is free for public/open-source repositories and charges per developer seat for private repos; third-party trackers list Pro at about $24/user/month and a higher tier at about $48 (third-party figures, conflicting across sources). — [CodeRabbit plans docs](https://docs.coderabbit.ai/management/plans), [CodeRabbit FAQ](https://www.coderabbit.ai/FAQ), [CostBench (third-party)](https://www.costbench.com/software/ai-code-review/coderabbit/)
- [V] Astral, maker of Ruff, announced **pyx**, a Python-native package registry, in August 2025 as its commercial product direction. — [Astral blog](https://astral.sh/blog)
- [V] Homebrew core accepts only open-source software under a DFSG-compatible licence that builds from source; binary-only software belongs in a cask. — [Homebrew Acceptable Formulae](https://docs.brew.sh/Acceptable-Formulae)
- [U] Ruff is MIT-licensed; Biome is MIT/Apache-2.0 and community-governed, funded by sponsorship and paid enterprise support from maintainers; ast-grep is MIT. — [Ruff LICENSE](https://github.com/astral-sh/ruff/blob/main/LICENSE), [Biome enterprise support](https://biomejs.dev/enterprise/), [ast-grep LICENSE](https://github.com/ast-grep/ast-grep/blob/main/LICENSE)

### Inferences (researcher's judgement)
- Pattern map: **Ruff/Biome** - fully free permissive tool, revenue elsewhere (adjacent hosted product; support). **Semgrep** - free engine, paid rules/cross-file analysis/hosted policy. **Trunk / CodeRabbit / Sourcery** - free for open source or individuals, per-seat for private team use, product is hosted. The natural split for this product: free = everything that runs locally for one developer or one repo (capture, learning with own key, enforcement, CI Action); paid = things that need a server and serve the organisation (shared learning across developers, org-wide policy/registry, dashboard, PR-comment learning, SSO, audit export).
- Keep the enforcement path free and open or at least permanently free. If CI enforcement needs a licence server, the "fail-closed CI" promise turns a billing or network problem into a blocked merge, and offline use breaks.
- Decide the licence before the first public release and do not narrow it later; the Semgrep episode shows a fork and lasting trust cost. If source-available (BSL/FSL-style) is chosen, note that it excludes Homebrew core (needs DFSG-compatible open source and build from source) and some corporate open-source policies; a tap, winget and npm are unaffected.
- **Bundling ast-grep (MIT):** allowed in a closed or open product; obligations are to include its copyright and licence text with the distribution (third-party notices file plus a `licenses` command or docs page). Also include notices for ast-grep's own Rust dependencies and the tree-sitter grammars it embeds (mostly MIT/Apache, to be checked per grammar), and for .NET runtime components compiled into the AOT binary (MIT). The npm wrapper and Docker image must carry the same notices. This is T1 because it is cheap and legal reviewers check it.
- Rule content is the user's: say explicitly that learned rules belong to the customer and that the vendor does not receive them.

### Gaps
- Sourcery's and Trunk's current free/paid split was not found this session (search returned only CodeRabbit).
- Astral's corporate status in late 2026 was not verified this session; the researcher recalls a 2026 acquisition announcement but did not confirm it, so the report should check before describing Astral's business model as current.
- Licences of the individual tree-sitter grammars compiled into the bundled ast-grep build were not audited.
- CodeRabbit price points are from third-party trackers that disagree with each other.

---

## 8. Cross-platform pitfalls and distribution norms

### Takeaway
The known sharp edges are: Native AOT Linux binaries are tied to the libc and distro age they were built on (so separate glibc and musl builds on an old base), Windows SmartScreen reputation is not solved by buying a certificate, git hooks on Windows run under Git's bundled shell, and npm distribution should use per-platform `optionalDependencies` packages with a fallback rather than a postinstall download alone.

### Cited Findings
- [V] .NET Native AOT: a binary produced on a Linux machine "is only going to work on same or newer Linux version"; cross-OS compilation is not supported out of the box; musl has separate runtime identifiers (e.g. `linux-musl-x64`, `linux-musl-arm64`). — [Microsoft Native AOT deployment](https://learn.microsoft.com/dotnet/core/deploying/native-aot), [PublishAotCross package (third-party workaround)](https://www.nuget.org/packages/PublishAotCross/)
- [V] SmartScreen: signing gives identity, not reputation; EV no longer bypasses the warning; warnings can persist for months after a certificate change; keep the same certificate subject across releases so reputation accrues. — [Microsoft SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation), [SmartScreen AppRep best practices](https://textslashplain.com/2024/11/15/best-practices-for-smartscreen-apprep/), [Microsoft Q&A thread on reputation reset](https://learn.microsoft.com/en-us/answers/questions/5900208/smartscreen-reputation-reset-following-ev-certific)
- [V] npm binary distribution: the established pattern is one package per os/cpu pair plus a top-level package that lists them in `optionalDependencies`; Sentry recommends that plus a postinstall download as backup; esbuild's installer falls back when the optional package is missing (e.g. `--no-optional`); an npm RFC proposes a `libc` field so musl/glibc variants can be selected; some package managers (Bun) skip postinstall scripts by default. — [Sentry: publishing binaries on npm](https://blog.sentry.io/publishing-binaries-on-npm/), [esbuild issue 789](https://www.github.com/evanw/esbuild/issues/789), [npm RFC issue 438](https://github.com/npm/rfcs/issues/438)
- [V] Homebrew core: open source (DFSG-compatible), builds from source, stable tagged releases, SHA-256-verified sources; binary-only software goes in a cask. The page fetched no longer states numeric notability thresholds and refers to a shared package acceptance policy. — [Homebrew Acceptable Formulae](https://docs.brew.sh/Acceptable-Formulae)
- [V] pre-commit's `dotnet` language packs and installs a global tool with the system dotnet CLI; `docker_image` hooks use an existing image. — [pre-commit.com](https://pre-commit.com/)
- [V] clig.dev: single binary preferred; uninstall instructions beside install instructions. — [clig.dev](https://clig.dev/)
- [U] Git hooks are executed by git through a shell; on Windows that is the `sh` bundled with Git for Windows, so hooks need a POSIX shebang and LF line endings, and on Unix they need the executable bit or git ignores them. — [githooks documentation](https://git-scm.com/docs/githooks)
- [U] winget packages are submitted as manifests to the community repository and support a "portable" installer type for single executables with SHA-256 in the manifest. — [winget manifest docs](https://learn.microsoft.com/windows/package-manager/package/manifest)
- [U] mise can install tools straight from GitHub Releases, so consistent asset naming matters. — [mise backends](https://mise.jdx.dev/dev-tools/backends/)

### Inferences (researcher's judgement, with tiers)
- **T1 - Linux build matrix:** glibc x64 + arm64 built on an old base image (state the minimum glibc), plus musl x64 + arm64 for Alpine CI images. CI containers are frequently Alpine; a glibc-only binary fails there with an unhelpful "not found" error. The bundled ast-grep must match each libc as well.
- **T1 - Windows hook robustness:** the git hook should be a minimal LF-only `sh` script that calls the exe by a resolvable path; ship a `.gitattributes` entry or write hooks with explicit LF; handle spaces in paths and non-ASCII user names; do not assume the binary is on PATH inside GUI git clients and IDEs (they often start with a different PATH than the terminal); agent hook commands must be quoted for whichever shell each agent uses on Windows (PowerShell, cmd or Git Bash).
- **T1 - Antivirus / SmartScreen plan:** sign every executable including the bundled ast-grep; avoid extracting an unsigned child exe to a temp directory at runtime (a common AV heuristic trigger and slow under real-time scanning - it also hits the per-edit hook budget); keep one signing identity; expect winget and npm installs to avoid the browser-download SmartScreen prompt, but GitHub Releases downloads will show it until reputation builds. Document the unblock steps honestly.
- **T1 - macOS:** sign with Developer ID + hardened runtime and notarize both binaries; ship universal or separate arm64/x64; Homebrew via own tap.
- **T1 - npm wrapper:** per-platform packages in `optionalDependencies` (including musl variants), a JS shim that resolves the right one, a clear error when none matched, and no reliance on postinstall. Publish with npm provenance if available.
- **T1 - Channel norms at launch:** GitHub Releases (archives + checksums), winget manifest, Homebrew **tap** (core needs open source, build-from-source and notability, so it is not a launch target), npm wrapper, a version-pinned GitHub Action that downloads and verifies the binary.
- **T2 - Docker image** (also unlocks pre-commit `docker_image` and GitLab CI), **Scoop bucket**, **mise/aqua registry entry**, an install script with checksum verification.
- **T3 - apt/rpm repositories, `dotnet tool`** (the audience is not .NET-specific and Native AOT tools need platform-specific packaging), Homebrew core, asdf plugin.
- CRLF: with `core.autocrlf=true` on Windows, line/column positions and changed-line detection must be computed consistently between the working tree and the diff; test changed-lines-only checking on a CRLF checkout. Also test long paths, case-insensitive file systems, symlinked repos, git worktrees and submodules (hooks directory differs in worktrees).

### Gaps
- Homebrew's current numeric notability thresholds for core were not on the fetched page.
- .NET 10 `dotnet tool` support for Native AOT / platform-specific tool packages was not verified this session.
- No primary source fetched for Windows git-hook shell behaviour, antivirus behaviour with extracted executables, or current Gatekeeper rules for CLI binaries; these are the researcher's understanding.
- winget review times and validation requirements (e.g. installer scanning) were not researched.
- Scoop, apt/rpm and asdf norms were not researched.

---

## Cross-cutting summary of likely gaps versus the stated v1 plan (researcher's judgement)

Already planned and in line with norms: approval flow, changed-lines-only (Trunk/reviewdog/SonarQube equivalent), inline suppression, false-alarm marking, rule disable, secret redaction, fail-open hooks / fail-closed CI, code signing.

Most likely missing for a company-installable v1 (T1), in rough priority order:
1. Trust model for untrusted repos and repo-supplied config, including hardening the tool's own git calls and forbidding repo config from changing the LLM endpoint (section 4).
2. Coexistence with husky / lefthook / pre-commit / `core.hooksPath`, plus `doctor` and clean `uninstall` (sections 2, 5).
3. Rule severity with a non-blocking default for newly learned rules, rule metadata, generated rule tests, stale-suppression detection (section 1).
4. LLM provider flexibility (OpenAI-compatible base URL), proxy and custom CA, offline enforcement, and a data-flow/privacy page (section 3).
5. Output formats: JSON and GitHub annotations at minimum; documented non-GitHub CI recipe (section 2).
6. Release hygiene: checksums, signed + notarized binaries including the bundled ast-grep, third-party notices, `SECURITY.md`, glibc and musl builds, npm `optionalDependencies` packaging (sections 4, 7, 8).
7. Exit-code contract, SemVer statement, no default telemetry (section 5).

Expected soon after (T2): SARIF/JUnit/GitLab formats, whole-repo baseline, autofix as suggestions, provenance attestation and SBOM, team sharing of candidate rules via files/PRs, org `extends`, `stats` report with false-alarm rate, update notice, completions, JSON Schema, Docker image.
