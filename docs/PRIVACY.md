# Privacy

Tenet runs on your machine. It has no telemetry, no crash reporting and no update check. It sends nothing anywhere,
with one exception: while `tenet learn` runs, it sends the redacted inputs listed below to the LLM provider that
you choose in your user config, with your API key as the request's credential.
<!-- REQUIREMENTS §5 Network, Privacy; FR-19; SPEC §7.13 "No network"; SPEC §5.1 (provider, endpoint, key variable); RULES R-SEC-3, R-SEC-14 -->

## What leaves your machine

**Only `tenet learn` opens a network connection**, and only to the LLM endpoint in your user config. Every other
command and every hook works offline: `check`, the hooks, `doctor`, `review`, `init`, `fix`, `rule export`,
`rule import`, `sync --history` and `profiles --scorecard`.
<!-- REQUIREMENTS §5 Network; SPEC §7.13 "No network"; RULES R-SEC-14 -->

Tenet's git calls turn off lazy fetch from a promisor remote, so a repository setting such as `core.sshCommand`
cannot be used to make them reach the network.
<!-- SPEC §7.13 "Git calls" (--no-lazy-fetch: "no fetch from a promisor remote, so no core.sshCommand and no network") -->

**`tenet learn` can start without you typing it.** When `learning.auto` is on (the default), the Claude Code Stop
hook and the git post-commit hook start `tenet learn` in the background. To keep it from starting, set
`learning.auto: false` in `.tenet/config.yml`. To turn learning off completely, set `llm.provider: none` in your user
config; `tenet learn` then reports that learning is off and makes no call. With no user config at all, the
provider counts as `none`, so nothing is sent until you configure a provider.
<!-- SPEC §3.1 (stop, post-commit rows); SPEC §5.2 learning.auto; SPEC §9 ("With llm.provider: none ..."; "Run order and output": "no user config at all counts as none") -->

### What `tenet learn` sends to the LLM

Each call sends only the inputs below, together with Tenet's fixed instructions for that call. Every input is
redacted first (see "Secrets" below). Tenet never sends a whole transcript or a whole file. No call offers the model
tools, so the model cannot ask for more.
<!-- SPEC §9 table and "No call offers the model tools"; SPEC §9.1 item 4 (fixed instructions first); REQUIREMENTS §5 Privacy; RULES R-SEC-4, R-SEC-13 -->

| Call | Purpose | What is sent |
|---|---|---|
| C1 | Is this message a correction? | Your message, and the most recent AI edit before it, cut to its first `learning.max_correction_lines` lines and 4,000 characters (when the AI wrote a whole file, only that cut) |
| C2 | Group a correction with similar ones | The correction's code before and after, cut as for C1; for a correction made in chat, the rule C1 stated; the one-line rule statements of the groups still open or proposed |
| C3 | Describe the rule | For a group: its language and rule statement, then for at most 10 of its corrections the code before and after (cut as for C1) and, for a chat correction, C1's statement; no file path. For a rule you state in words: your statement and the confirmed examples |
| C4 | Write the check | C3's answer; the same corrections or examples as C3; on a retry, Tenet's own reason why the last attempt failed |
| C5 | Judge a borderline backtest hit | The rule's summary; the line of the hit with 5 lines above and below it from your working tree, cut to 4,000 characters |
| C6 | Examples for a rule you state | Your statement (`tenet learn --rule`) and the example files you give, each at most `learning.max_correction_lines` lines and 4,000 characters |
<!-- SPEC §9 table rows C1-C6; SPEC §7.6 (C5 only inside learn); SPEC §7.17 step 1 (C6 snippet limits) -->

Messages that cannot be corrections (a plain "ok", a slash command, pasted text over 4,000 characters) are dropped
before C1 and are never sent.
<!-- SPEC §9.1 item 1 -->

**With a local model** (`provider: ollama` and its default endpoint `http://localhost:11434/v1`), the requests go to
your own machine and nothing leaves it. With any other endpoint, including an Ollama host on another machine, the
inputs go to that host. How a cloud provider keeps or logs the requests it receives is up to that provider, not
Tenet; check its terms.
<!-- REQUIREMENTS §5 Privacy ("With Ollama on its default local endpoint ... nothing leaves the machine; a custom base_url sends the inputs to that host"); ARCHITECTURE §9; DECISIONS P6-6 (2); SPEC §5.1 default endpoints and base_url (optional for ollama); the provider sentence was added at review (coordinator, T6.6 review) and states only that Tenet does not control it -->


**Where the requests go is set only by you.** The provider, endpoint, models and API key come only from your user
config and environment; a repository cannot change them. A proxy is used only when `HTTPS_PROXY` (or
`https_proxy`) is set.
<!-- SPEC §5.1; SPEC §7.13 "LLM settings"; REQUIREMENTS FR-19 -->

**Your API key** is read only from an environment variable and is sent to the configured endpoint as the request's
credential; the provider sees each request as it would from any HTTPS client. Tenet never writes it to a config file, a log, the
database, a test fixture or a rule file, and `tenet doctor` never prints it.
<!-- SPEC §5.1 (keys from environment variables, sent to the provider's endpoint; code: src/Tenet.Agent/Llm/AnthropicChatClient.cs x-api-key header); SPEC §7.14 ("never printed"); RULES R-SEC-2 -->

## Secrets

Before anything is stored, logged or sent to the LLM, Tenet replaces secrets with a marker such as
`[REDACTED:openai-key]`: API keys and tokens of common providers, bearer tokens and authorization headers, JWTs,
private keys, connection strings, quoted password and token values, secret `.env` lines, and any extra patterns in
`redaction.extra_patterns`. Redaction is pattern-based, so it can miss a secret that matches no pattern; for example,
an unquoted plain word assigned to `password` in code is kept.
<!-- SPEC §8 (kinds; accepted residual risk); REQUIREMENTS FR-15; RULES R-SEC-1 -->

## What Tenet reads

- The transcripts of your AI tools' sessions in this repository, read-only. Tenet never changes another tool's data.
  <!-- SPEC §7.1; SPEC §7.18 step 2; RULES R-SEC-5 -->
- Your repository: its files, git history and `.tenet/` folder.
  <!-- SPEC §7.1, §7.2, §7.6, §7.8 -->

## Where data is stored

| Place | What | Shared through git? |
|---|---|---|
| `.tenet/tenet.db` | Sessions, transcript events, AI edits, commits, corrections, groups, candidate rules, violations, handoff state, cached LLM answers and LLM usage counts; all redacted | No (git-ignored) |
| `.tenet/logs/` | Log files, redacted; at most 7 files of about 1 MiB | No (git-ignored) |
| `.tenet/HANDOFF.md` | One section per active session: your latest request, progress, files not yet committed; a session is dropped 7 days after its last update | No, unless `handoff.commit: true` |
| `.tenet/installed.yml` | Yes/no flags for what `tenet init` created | No (git-ignored) |
| `.tenet/config.yml` | Repository settings; never an LLM setting or a key | Yes |
| `.tenet/rules/` | Approved rules. A rule records who approved it, the commit ids or session id it was learned from, for a rule stated in words, the git user name of who stated it, and for an imported rule, the pack name and the source rule id | Yes |
| `.tenet/rules/tests/` | Code examples each rule must or must not match, taken from the corrections it was learned from; redacted | Yes |
| `AGENTS.md`, `CLAUDE.md` | The block that lists approved rules; one include line | Yes |
| Hook configs, `.git/hooks`, `.gitignore` | Tenet's hook commands and ignore entries | Depends on your setup |
| User config: `%APPDATA%\tenet\config.yml` (Windows), `$XDG_CONFIG_HOME/tenet/config.yml` or `~/.config/tenet/config.yml` | Your LLM provider, endpoint, models, the name of the key variable and the call budget; never the key | No (outside the repository) |
<!-- SPEC §5.1-§5.7, §5.9, §7.17 step 5 and §7.20 step 5 (learned_from), §7.11 (.gitignore entries, installed.yml); ARCHITECTURE §5, §6; RULES R-SEC-6 -->

Tenet also writes, only when you run the command: the source files changed by `tenet fix`, and the pack file you name
with `tenet rule export --out`.
<!-- SPEC §7.19 step 5, §7.20 step 1; RULES R-SEC-6 -->

The database and logs stay on your machine and are per developer. Approved rules and their tests are committed, so
your team sees them in pull requests like code; review them before you commit.
<!-- ARCHITECTURE §5 notes ("The database is local and git-ignored ... Approved rules are shared through the repo") -->

## Removing your data

`tenet uninstall` removes Tenet's hooks and the AGENTS.md block and leaves rule files, the repo config and the user
config in place. `tenet uninstall --purge` also deletes `.tenet/tenet.db` and `.tenet/logs/`. Delete the user config
yourself if you no longer want it.
<!-- SPEC §7.15 -->
