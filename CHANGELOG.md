# Changelog

All notable changes to Tenet that a user can see are listed here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and Tenet uses
[semantic versioning](https://semver.org/spec/v2.0.0.html). Before version 1.0, a minor version may contain a
breaking change; a patch version never does.

Each version lists its changes under Added, Changed, Deprecated, Removed, Fixed and Security.

## Unreleased

### Added

- `tenet --version` prints the version, `0.1.0`.
- `tenet init [--no-hooks]` sets up a repository: `.tenet/config.yml` with the default settings, `.gitignore`
  entries for Tenet's local files, the AGENTS.md block (listing the approved rules), the `@AGENTS.md` line in CLAUDE.md, the
  Claude Code hooks in `.claude/settings.json` (`tenet hook claude-code session-start|model-switch|post-tool-use|stop`,
  each with `"timeout": 2`) and the git pre-commit and post-commit hooks, and a user config with `provider: none` when
  there is none. It adds to what is there and never replaces it: husky, lefthook, the pre-commit framework and a
  `core.hooksPath` inside the repository get Tenet's call added to their own setup; an existing hook script keeps its
  content and gets one line ending in `# tenet` right after its `#!` line (in a husky 8 script, after husky's loader
  line), so the script's own result still counts (in pre-commit the line is
  `tenet hook git pre-commit || exit $? # tenet`). Hook scripts use LF line ends. What init created is recorded as
  yes/no flags in `.tenet/installed.yml` (git-ignored) for `tenet uninstall`. Files are replaced in one step. It
  writes nothing through a link, and leaves alone (and reports) a config it cannot edit safely: YAML that uses merge
  keys, anchors or aliases where Tenet would add, YAML or JSON with a key used twice in one mapping or object, or a
  Tenet entry that differs from what Tenet writes. A second run changes nothing. It ends by saying that the AI tool
  may ask you to trust the new hooks. Exit 0 when done, 1 when a part could not be written (reported on stderr), 2
  for an invalid repo config.
- `tenet uninstall [--purge]` removes what `tenet init` added: Tenet's Claude Code hook entries in
  `.claude/settings.json`, Tenet's line in the git pre-commit and post-commit hooks and Tenet's lines in the lefthook
  or pre-commit framework config, in every hook setup that has them (`.git/hooks`, husky, lefthook, the pre-commit
  framework, a `core.hooksPath` folder), not only the one in use now; and the AGENTS.md block. When nothing else
  changed in a file since init, it is restored byte for byte. Files and folders that `.tenet/installed.yml` says init
  created are deleted when nothing but Tenet's content is left in them; a file the developer has written into since
  is kept and reported. In a `core.hooksPath` folder no file is ever deleted: Tenet's line is removed and the file
  kept, with a note. The record is not trusted when git tracks it (it could come from someone else's commit), when
  `.tenet` is a submodule or nested repository, when it is a link or when Tenet did not write it: then no file is
  deleted. An entry or line that looks like Tenet's but is not exactly what init writes is reported and kept; so is a
  YAML config whose Tenet lines changed since init, a settings file with more Tenet entries than init writes, and a
  settings file with a comment inside one of Tenet's entries or inside an event list or `hooks` object it would remove.
  In `.claude/settings.json` the `hooks` object or an event list left empty is removed only when init created it
  (`tenet init` now records that in `.tenet/installed.yml`: `claude_hooks_object`, `claude_session_start_list`,
  `claude_post_model_switch_list`, `claude_post_tool_use_list`, `claude_stop_list`); an empty one you had is kept.
  When uninstall removes an item `.tenet/installed.yml` records, or finds it already gone, it clears that flag, so a
  later uninstall removes only what the latest `tenet init` created.
  Nothing is written or deleted through a link. `.tenet/rules/`, the repo config, the user config, the `.gitignore`
  entries and the CLAUDE.md include line are kept. `--purge` also deletes Tenet's own files only: `.tenet/tenet.db*`
  and `tenet-*.log` in `.tenet/logs/`, then `.tenet/logs/` itself when it is left empty; such a file that git tracks
  (or whose state git cannot report) is kept and reported. When `.tenet` or `.tenet/logs` is a git submodule or nested
  repository (a gitlink in the index, or a `.git` folder or file in it), `--purge` deletes nothing at all, not the
  database and not `.tenet/logs/`, even when that folder is empty or holds no log file, and says why (exit 1). On
  Windows a record, database or log committed under an 8.3 short name (such as `TENET~1/tenet.db`) counts as tracked,
  and a short name that cannot be read keeps everything (the same check as the hooks). Control characters and invisible
  format characters in its messages are printed escaped, as in `tenet doctor`. Running it twice changes nothing the
  second time. Exit 0 when done, 1 when something was refused or kept for you to handle (reported on stderr), 2 for a
  usage error, 3 for an internal failure.
- Git is run with `core.attributesFile=/dev/null`; Tenet no longer creates a temporary empty attributes file.
- `tenet doctor [--format text|json]` checks the installation and prints one line per check, `ok`, `warn` or
  `fail`, with a fix hint: git is found and is 2.45 or later; the folder is inside a git repository; `.tenet/` is
  there; the user config and the repo config load (a forbidden key such as an `llm` section fails, with the reason);
  each Claude Code hook entry `tenet init` writes is in `.claude/settings.json`, unchanged and with its timeout, and
  no other entry runs a `tenet hook` command; the git pre-commit and post-commit hooks run Tenet in the hook manager
  in use (plain `.git/hooks`, `core.hooksPath`, husky, lefthook or the pre-commit framework), no line marked `# tenet`
  differs from what Tenet writes, and in a hook script Tenet's line sits right after `#!` (or husky's loader line);
  the database opens, its schema is current and WAL mode is on. As in the hooks and `tenet sync`, the database fails
  when git tracks it or one of its `-wal`, `-shm` or `-journal` files (in any letter case, or on Windows through the
  8.3 short name of `.tenet` or of the file), when `.tenet` is a submodule or nested repository, when Windows cannot
  give the short name of `.tenet` or of a database file that exists (refused rather than guessed), or when it is a
  link. Only database files present on disk are asked about: a file the repository commits but that is not there
  locally is not refused, because there is nothing to open. A database with a `-wal`, `-shm` or `-journal` file
  beside it is reported as in use or not closed cleanly and is not opened. It only reads: it writes nothing in the
  repository or the user config, opens the database read-only and immutable (a hot WAL or journal is never applied),
  follows no link and opens no network connection. Control characters in its messages (and in `tenet init`'s) are
  printed as `\xHH`, and invisible format characters (bidi overrides, zero-width characters) and the Unicode line and
  paragraph separators as `\u{XXXX}`. Exit 0 when no check fails, 1 otherwise, 2 for a usage error. The checks for
  ast-grep, LLM settings, rule files and rule health come with those parts.
- A command-line usage error (an unknown verb or option) exits 2.
- `tenet hook claude-code session-start|model-switch|post-tool-use|stop` and `tenet hook git pre-commit|post-commit`
  read the hook call and do no work yet. A hook never breaks the AI tool or blocks a commit by failing: an unreadable
  payload (including one over 64 MiB or with a `cwd` that is not a full path), an unknown event, an error, or a call
  that runs past Tenet's own budget ends with a one-line `tenet:` warning on stderr and exit 1 for Claude Code (a
  non-blocking error) or exit 0 for git. The budget counts from program start and the work stops about 200 ms before
  2 seconds, so the hook exits under 2 seconds on its own. An unknown tool, an empty `tenet hook` or `--help` exits 0
  with a one-line usage message.
- The hooks now capture, in a git repository that has a `.tenet/` folder (any other folder is left alone):
  `session-start` registers the session and its model and reads its transcript (it runs no git command);
  `post-tool-use` reads the transcript's new lines (redacted before storage); `model-switch` stores the new model;
  `stop` reads the rest and marks the session ended (a later call of the same session marks it active again);
  `git post-commit` records the commit, and records nothing, quietly, in a repository with no commit yet. The
  session's model is taken from the model-switch or session-start payload, else the newest model in the transcript,
  else the one stored, else `unknown`. `checks.timeout_ms` lowers the hook budget. A locked database, an invalid
  `.tenet/config.yml`, a link at `.tenet/` or the database, or a database file that git tracks (on Windows also
  under the 8.3 short name of `.tenet` or of the file, such as `TENET~1/tenet.db`, also in a long path; a short name
  Windows cannot give for an existing `.tenet` or database file refuses the database too) or that lies in a `.tenet` that is
  a git submodule or nested repository (checked at session-start and post-commit only, so
  post-tool-use, stop and model-switch start no git process) fails the hook open with one line
  `tenet: hook stopped: <reason>`. Every database connection runs with `trusted_schema=OFF`. Git calls
  use `core.attributesFile=/dev/null`, so no attributes file from the user or the repository names a filter.
- A `.tenet/logs` folder with more than 32 entries, or with a link in it, gets no log.
- `tenet sync` reads the unread transcript lines of every recorded session and the commits made since the last one
  recorded (at most 500, newest back to the first recorded one; only HEAD when none is recorded yet; nothing in a
  repository with no commit), and prints how many it stored. It reopens a recorded transcript only when it lies under
  the Claude Code projects folder (`CLAUDE_CONFIG_DIR` or `~/.claude`, then `projects`; no `.` or `..` segment and no link
  below it); any other is skipped and logged. Exit 0 on success, 1 when it could not be done (a locked database, a git
  error), 2 outside a Tenet repository, on a config error, a database newer than Tenet, or a refused database (git
  tracks it, also under an 8.3 short name on Windows, or that short name cannot be read; it is a link, or `.tenet` is a submodule or nested repository), 3 on an internal failure.
- `tenet sync --history` does a normal sync, then also reads the Claude Code transcripts that already exist for this
  repository and records the commits of the last `learning.history_days` days (a new repo config key, 1 to 365,
  default 30). A transcript is read when it lies directly in a folder of the Claude Code projects folder named after the
  repository's path (or a folder inside it) and the first line that records a working folder, within its first 64
  lines and 1 MiB, names the repository or a folder inside it; a sibling such as `repo-old` is skipped, and so is a
  transcript with no working folder in that range (logged). At most 10,000 entries of the projects folder and 10,000
  transcripts per folder are listed (past that it stops and logs); links are not followed. A transcript whose file name
  is not a session id is skipped before it is opened, and one whose working folder cannot be read as a path is skipped;
  both are logged without the name or folder. Each new session is stored as ended, starting at the transcript's first
  recorded time, and is read from the start, its AI edits stored as history; sessions already recorded continue as
  before. It prints a second
  line with how many transcripts and commits it imported. A second run stores nothing new. Same exit codes as
  `tenet sync`.
- The database gains two tables (migration 004): `llm_results`, a cache of validated LLM outputs keyed by call,
  prompt file version, model and the SHA-256 of the redacted input, and `llm_usage`, one row per LLM call or cache hit
  with its token counts, latency and outcome (`valid`, `invalid`, `timeout`, `failed`). No verb makes an LLM call yet;
  `tenet learn` uses them from T2.8.
- Rule files `.tenet/rules/<id>.yml` (from T3.1) are read as data only, per SPEC.md §5.3: only the listed fields,
  ast-grep's canonical built-in language names, and a `check.rule` made only of ast-grep's own rule keys (`matches`
  is refused); at most 64 KiB and 32 nesting levels per file, at most 500 files, no anchors, aliases or tags, and no
  link at `.tenet`, `.tenet/rules` or a rule file. A rule without `approved_by` and `approved_at` is not loaded.
  Text fields refuse bidi overrides, zero-width and other format characters, lone surrogates, private-use characters
  and an unquoted `null`, `true` or number; `.tenet/rules` is listed only up to 5,000 entries; a file such as `a.YML`
  is reported as not loaded; a leading byte order mark is accepted.
  `tenet doctor` gains a `rule-files` check that fails, naming the file and line, when a rule file does not load. The
  database gains the `rules` index (migration 006), rebuilt from the rule files that load.
- The database's `events` table gains `chat_scanned_at` (migration 005), set once a user message has been judged
  for chat corrections, so `tenet learn` (from T2.8) never sends a message to the LLM twice.
- `tenet learn` finds corrections and clusters them. With `llm.provider: none`, or
  with no user config at all, it prints `tenet: learning is off (llm.provider: none in your user config).` and exits
  0. Otherwise it takes the `learn` lease (one run at a time per repository; a second run prints `tenet: learn is
  already running in this repository.` and exits 0), then finds silent corrections in recorded commits, chat corrections in recorded sessions
  (LLM call C1) and clusters them (C2). It prints `tenet: learn: <s> silent and <c> chat correction(s) found; <k>
  clustered, <p> cluster(s) proposed.` and ends with the cost line `tenet: LLM usage: <n> call(s) made, <m> answered
  from the cache; tokens: <i> input, <r> cache read, <w> cache write, <o> output.`, also written to the log. Exit 0
  when done or stopped at `llm.call_budget`; 1 when an LLM, git or database step failed (work so far is kept), when
  corrections could not be clustered because the model's output was invalid (said on stderr; they are tried again
  next run), or when another run took over a lease left unrenewed for 15 minutes; 2 outside a Tenet repository or for
  a config error (for example a missing API key or a user config that exists but is invalid). A failure is also
  written to `.tenet/logs/`.
- `tenet learn --detach` starts `tenet learn` in the background from the repository root and returns at once
  (`tenet: learn started in the background; see .tenet/logs/.`). The background run prints nothing anyone sees: its
  summary, cost line, failures and "already running" are written to `.tenet/logs/`; "learning is off" is not. It
  is started only when the running program is `tenet` itself (not `dotnet`), and without git's per-hook variables
  (`GIT_INDEX_FILE`, `GIT_DIR` and the like).
- `tenet learn` accepts `--rule "<statement>"` with `--bad <file>` and `--good <file>` (each at most once). `--bad` or
  `--good` without `--rule`, and `--rule` with `--detach`, are usage errors (exit 2). `tenet learn --rule` turns a
  rule stated in words into a rule candidate: it needs an interactive terminal (otherwise `tenet: learn --rule needs
  an interactive terminal, because you confirm the examples there; nothing was sent.`, exit 2), asks the LLM for
  examples of code that breaks and follows the rule, shows them and asks `[c]onfirm these examples, [e]dit them in
  $EDITOR, or [q] cancel?` (the end of input cancels). An edit opens the examples as YAML (`language`, `files`,
  `invalid`, `valid`) in `$EDITOR`. Only after `c` does it write and validate the check, backtest it and store the
  candidate (`tenet: learn --rule: candidate <id> (<rule-id>) stored; review it with tenet review.`); a cancel stores
  nothing (exit 0). A fix the LLM offers with the check is kept only if it turns every invalid example into one of the
  valid examples (whitespace aside), still parses, no longer matches and breaks no approved rule; otherwise the
  candidate keeps the reason. Nothing is enforced before `tenet review` approves the candidate.
- The Claude Code Stop hook and the git post-commit hook start `tenet learn` in the background when `learning.auto` is
  on (the default) and the hook's own work succeeded. The background run never holds the hook's output open, so the
  AI tool and git do not wait for it; a start that fails, or a hook already out of time, is logged and the hook goes
  on as before.
- The database gains the `leases` table (migration 007), which keeps one `tenet learn` running at a time.
- The database gains the `handoffs` table (migration 009): the latest handoff state of each session (task, done
  items, next step, half-done files, rejected approaches), every text redacted. Nothing writes it yet.
- The database gains the `violations` and `rule_local_demotions` tables (migration 010). A violation is stored once per
  rule, file, session, source (`hook`, `pre-commit`, `check` or `ci`), content hash and occurrence (which of several
  identical lines it is), so a line moved by an edit keeps its row, with its line updated; its file, model and reason
  are redacted. Nothing records violations yet; the check run arrives in a later task.
- The AGENTS.md block lists the approved rules in `warn` or `block` mode, ordinal by id, as `- [<id>] <summary>`,
  using the mode in each rule file (a rule in `off` or `shadow` mode is not listed). Summaries are redacted with the
  built-in secret kinds and `redaction.extra_patterns`. `tenet init` lists them from now on; a rule file that does not
  load is not listed (init adds the note `<n> rule file(s) did not load; run tenet doctor.`, without names), and when
  the rules folder cannot be read as a whole (a link, too many files) AGENTS.md is left as it is and init reports it.
  AGENTS.md is written only when the block's text changes, and only the text between the markers changes; its line
  breaks and a byte order mark are kept. A block on the first line after a byte order mark is now found.
- Rule test files `.tenet/rules/tests/<id>.test.yml` (SPEC.md §5.4): `id`, `valid` (code the rule must not hit, 0–100
  cases) and `invalid` (code it must hit, 1–100 cases), read as data only: at most 256 KiB per file and 64 KiB per
  case, no other keys, no anchors, aliases or tags, no control characters other than line feed, carriage return and
  tab; links, more than 500 test files or more than 5,000 entries in the folder load no test file.
- `tenet rule test [<rule-id>]` runs the rule tests of every rule (also rules in mode `off`), or of one rule, with the
  bundled ast-grep: each case on its own, on standard input. It prints `pass <id>: <n> valid, <m> invalid cases` or
  `fail <id>: invalid case 2 is not hit; …` (cases are named by list and number, never shown), one `fail` line per rule
  file or test file that does not load, per rule without a test file and per test file without a rule, then a
  summary. Exit 0 when everything passes, 1 for a failure or an unknown id, 2 for an id that is not a slug, 3 when
  ast-grep cannot run. It writes nothing and opens no database.
- The pinned ast-grep and Tenet's `sgconfig.yml` are now copied beside `tenet` in the build output and the publish
  folder; `tenet` runs them from there, each run limited to 30 s.
- `tenet doctor` gains the `rule-tests` check: it fails when a rule test fails, a rule has no test file, a test file
  has no rule or does not load, or ast-grep cannot run; with no rules it does not start ast-grep.
- Rule tests (`tenet rule test`, `tenet doctor`'s `rule-tests` check) also check a rule's `check.fix` (SPEC.md §7.19):
  the fix is applied in memory to every `invalid` case the rule hits, and the fixed code must no longer be hit
  (`fail <id>: invalid case 2 is still hit after its fix`); fixed code over 1 MiB fails the test too (`invalid case 2
  is too large to check after its fix`). A fix ast-grep does not accept fails the test. No file is
  written.
- `tenet backtest <rule-id>` re-runs the backtest of the approved rule `.tenet/rules/<rule-id>.yml` and prints its
  past catches and current hits; it writes nothing and makes no LLM call. It reads the last `learning.backtest_commits`
  commits on the first-parent history from HEAD that change a file the rule checks. A past catch is a hit on a line a
  commit added that a later commit changed or removed with no hit left in its place; a current hit is a hit in the
  tracked files as they are now. Commits are shown by their first 12 characters, never as a URL. A commit or file
  version too large to read is skipped and counted. A repository with more than 200,000 tracked files, or a folder whose index listing is over 1 MiB, gives incomplete current hits, and the output says so. File names and messages are escaped for the terminal. Exit 0 when done (also in a repository with no commit), 1 for a
  git or ast-grep failure or a timeout (60 s per git call and per ast-grep run), 2 for no argument, an unknown rule
  id, a rule file that does not load, no `.tenet/`, an invalid config, or a candidate id (an argument of only digits;
  `tenet: backtest: candidate ids are not supported yet.`).
- Bypass guard: `tenet hook claude-code pre-tool-use` denies a command of Claude Code's `Bash` or `PowerShell` tool that
  runs `git commit --no-verify`, `git commit -n` (also among other short options, as in `-an`) or `--no-verify` at
  `git push`, `git merge`, `git rebase` or `git am` (at `git am` also `-n`), anywhere in the command line, with
  `tenet: do not skip hooks. Fix the reported violations, or ask the developer.` A command that mentions
  `TENET_BYPASS` (in any letter case, also through quotes or escapes) is denied the same way, so the model cannot set
  your escape hatch itself; this also denies a command that only reads or searches for that name. A command that runs
  (or mentions) `tenet wrong`, `tenet rule mode`, `tenet review` or `tenet fix` is denied too: only you mark false
  alarms, change modes, review candidates and apply fixes; a commit message naming one of them is denied as well. Its
  message is `tenet: only the developer runs this command. Ask them.` Hook skipping without `--no-verify` is denied:
  `git -c core.hooksPath=…` or `--config-env` with that key, the `GIT_CONFIG_*` variables naming `core.hooksPath`,
  `git config core.hooksPath <value>` or `--unset` (reading it stays allowed), `HUSKY=0`, `LEFTHOOK=0` and
  `LEFTHOOK=false`; the install form `HUSKY=0 npm ci` is denied too, so run that one yourself. Command substitutions,
  redirections and here-documents are read as the shell reads them, so a commit message in a here-document may say
  `-n`. Shell wrappers (`bash -c`, `sh -c`, `zsh`, `fish`, `cmd /c`, `pwsh -Command`, `eval` and similar) are read
  again, up to 4 deep; a deeper wrapper and PowerShell's `-EncodedCommand` are denied. It answers nothing for any
  other command, so Claude Code's own permission handling still decides. It reads only `.tenet/config.yml`: no
  database, log or git process. Turn it off with `hooks.bypass_guard: false`. `tenet init` now writes the Claude Code
  `PreToolUse` entry (matcher `Bash|PowerShell|Edit|Write`, `"timeout": 2`; an `Edit` or `Write` call gets no answer
  until the pre-edit warnings come) and records `claude_pre_tool_use_list` in `.tenet/installed.yml`; `tenet doctor`
  and `tenet uninstall` handle it like the other entries.
- `tenet review` shows each rule candidate waiting for review, oldest first: its summary, rationale, check, message,
  origin, backtest numbers, the corrections or examples it came from (at most 20 lines each) and any conflict with an
  approved rule, every line escaped for the terminal. Answer `a` approve, `e` edit, `r` reject, `s` skip or `q` quit;
  any other answer asks again, and the end of input quits. Only `a` approves a rule. Approval needs git's `user.name`
  (it becomes `approved_by`) and is refused, with the reason printed, when a rule file or a rule test file of that id
  already exists, in any letter case (a rule file is never overwritten, also when one appears while approving), when the
  backtest evidence is unreadable, when no invalid example of at most 64 KiB is left, when
  the rule conflicts with an approved rule, or when the rule's tests fail. An approved rule gets
  `.tenet/rules/tests/<id>.test.yml` (the first 100 examples of each kind) and `.tenet/rules/<id>.yml` in
  `rules.initial_mode`, then the rules index and the AGENTS.md block are updated (with no block, a note says to run
  `tenet init`). A candidate's auto-fix is written to the rule file as `check.fix`, and the rule's tests apply it
  before approval, so a fix that fails them refuses the approval. Edit opens a temporary file
  `.tenet/logs/edit-<random>.yml` holding `summary`, `rationale`, `files`,
  `rule` and `message` in the program named by `EDITOR` (one executable path, run without a shell); the edit is saved
  only when it passes validation and the conflict check, and the edited rule is then backtested again (as
  `tenet backtest` does), so the evidence shown and the rule file's backtest numbers belong to the edited rule. An
  edit that changes `rule` or `files` drops the candidate's auto-fix, which was checked against the old rule.
  Reject closes the candidate. Exit 0 when the session ends (also when approvals were refused), 1 when a database or
  git failure stopped it (when the database fails after the rule files were written, the message names both files
  and says what to do), 2 for no `.tenet/` or an invalid
  config, 3 when ast-grep is missing, timed out or failed. It makes no LLM call and opens no network connection.
- Rule health (SPEC.md §7.12): over the last `rules.health_window_days`, a rule's reported breaks are counted once
  per file and checked line (a break seen by a hook, pre-commit and `tenet check` counts once), and a break is a false
  alarm when any of its violations was marked wrong (mismatch), not-wanted, suppressed or bypassed. When the rate is
  above `rules.max_false_alarm_rate` with at least `rules.health_min_sample` reported, Tenet lowers the rule one step on
  this machine only (block to warn, warn to shadow, never lower; the rule file is not changed); after a demotion only
  newer violations count for the next step. Tenet never raises a mode. `tenet review` now evaluates rule health first
  and lists every rule with a local demotion or poor health before the candidates, also when no candidate is waiting:
  its mode, its demotion and its numbers with the four kinds apart, and how to change the rule by hand
  (`.tenet/rules/<id>.yml`, then `tenet rule test <id>`). Answer `w` to write the demoted mode into the rule file (as
  `tenet rule mode` does: the demotion is cleared and the rules index and AGENTS.md block are updated; a rule file
  already at or below that mode is left as it is), `c` to clear the local demotion, `s` to skip or `q` to quit the
  review; any other answer asks again, and the end of input quits. With nothing to list, the review prints what it
  printed before.
- `tenet doctor` has a new check, `rule-health`, last in the list: `warn` naming each rule with a local demotion or poor
  health, with `tenet review` as the fix. It reads the database only when the `database` check passed, through a
  read-only connection, and applies no demotion.
- `tenet wrong` evaluates the health of the marked violation's rule at the end; when that demotes the rule it prints
  `tenet: rule <id> demoted locally to <mode> (false alarms <f>/<r>); see tenet review` after the "marked" line. A
  failure to evaluate is a note on stderr, and the exit stays 0.
- The `tenet-ignore` comment that checks will honour once they run (SPEC.md §7.8 step 3): on the line directly above
  the hit, after leading whitespace, one of `//`, `#`, `--`, `/*`, `<!--` or `;`, then `tenet-ignore: <rule-id> <reason>`
  (a trailing `*/` or `-->` is not part of the reason). The rule id is matched exactly and covers that one rule; a
  comment without a reason suppresses nothing and gives the notice
  `suppression for <rule-id> has no reason; not honoured`. Reasons are redacted before they are kept. A file over
  1 MiB, missing or unreadable suppresses nothing, with a warning. With only changed lines checked, a hit counts only
  on a line the diff adds or changes; an untracked new file counts as wholly changed and a renamed file as wholly
  added.
- The failure message for broken rules (SPEC.md §4.3) is rendered in two variants: one for the model in an agent
  hook, and one for a developer at pre-commit and in `tenet check`, where each block ends with
  `  False alarm? tenet wrong <violation-id> --reason mismatch|not-wanted`. It starts with `tenet: 1 rule broken` or
  `tenet: <N> rules broken` and shows one block per violation, `[<rule-id>] <file>:<line>` then the rule's message
  indented by two spaces, ordered by file, line and rule id. It shows at most 10 whole blocks and stays under 8,000
  characters; the rest are counted in `… and <N> more (run tenet check)`. File names are escaped for the terminal,
  file and message are redacted, and trailing line feeds of a message (as in `message: |`) are dropped. No verb or
  hook shows it yet; `tenet check` and the hooks use it from T4.5 and T4.6.
  id, a rule file that does not load, no `.tenet/` or an invalid config.
- `tenet backtest <candidate-id>` (an argument of only digits) re-runs the backtest of a proposed rule candidate, prints
  it like a rule's, stores the new evidence in the candidate (unlabelled: labels from `tenet learn` are not kept; no LLM
  call) and ends with `tenet: backtest <candidate-id>: evidence stored.`. An approved candidate exits 2 and names its
  rule id to use instead; a rejected one, an unknown candidate id, a stored check that no longer passes the rule field
  checks, a database newer than Tenet, or a database that is tracked by git, a link or inside a submodule exits 2; a
  busy database exits 1.
- `docs/PRIVACY.md`: one page on what leaves your machine (nothing, except the redacted LLM inputs of `tenet learn`,
  listed per call), that there is no telemetry, what Tenet reads, where it stores data, what is shared through git,
  and how to remove it.
- `tenet learn` now also generates rules. After clustering, it takes every proposed cluster that has no rule candidate
  yet (also clusters proposed by earlier runs), oldest first, and for each one writes a rule (LLM calls C3 and C4,
  checked with the bundled ast-grep against the cluster's corrections), backtests it, labels up to 5 current hits (C5)
  and stores it as a proposed rule candidate with its backtest evidence. Nothing is approved or written to
  `.tenet/rules/`. A cluster whose rule cannot be written is closed as not expressible; a cluster with no example to
  check a rule against is skipped and stays proposed (logged). A rule id already used by a rule file or a proposed
  candidate gets `-2`, `-3`, … added. After its summary line the run prints `tenet: learn: <g> candidate(s) proposed,
  <n> cluster(s) closed as not expressible.` (also logged). Running out of `llm.call_budget` stops it cleanly (exit 0,
  candidates already stored are kept); any other failure while generating, backtesting, labelling or storing stops it
  with exit 1, keeping the candidates already stored. Its git calls and ast-grep runs each have a 60 s limit.
- `tenet rule export <rule-id>… --out <file>` writes approved rules and their rule tests to a rule pack (SPEC.md §5.8):
  `version`, `name` (the `--out` file name without its extension, which must be a slug), `exported_at`, and per rule
  its id, summary, rationale, check, message and test cases. A rule's mode, approval, backtest and origin stay local.
  Text is redacted; a rule whose `check.rule` would change under redaction is not exported. A rule with no valid test
  case is written with a warning on stderr. The pack is at most 1 MiB and 500 rules, is written in one step, never
  through a link, and the folder of `--out` is not created. Exit 0 written; 1 nothing written (an unknown id, a missing
  or broken rule or test file, a pack too large, a write that failed); 2 an id or pack name that is not a slug or an
  invalid repo config.
- `tenet rule import <file>` reads a rule pack as untrusted data and turns each rule that passes into a proposed rule
  candidate (origin imported, with the pack's name and the rule's id kept) to review with `tenet review`; nothing is
  approved and no rule file is written. Works offline: it makes no LLM call. The pack is refused as a whole when it is a
  link, larger than 1 MiB, not UTF-8, not valid YAML, uses anchors, aliases or tags, or has a field that SPEC.md §5.8
  does not list; each rule is refused on its own (with its position and reason, never its values) when a field is
  invalid, its id appears more than once, it has no valid test case, it fails the rule checks on its own test cases, or
  its rule object changes under redaction. A fix that does not turn every invalid case into one of the valid cases is
  dropped with its reason. Each candidate is backtested; an id already used here gets `-2`, `-3`, … added. Prints one
  line per rule and a summary. Exit 0 when at least one candidate was stored, 1 when none was, 2 for a pack that cannot
  be read, no Tenet repository, an invalid repo config or a database newer than Tenet, 3 when ast-grep, git or the
  database fails (candidates already stored are kept).
- `tenet wrong <violation-id> --reason mismatch|not-wanted` marks one violation as a false alarm: `mismatch` when the
  pattern matched wrongly, `not-wanted` when the rule is right but not wanted there. It prints
  `tenet: violation <id> marked <reason>.` (exit 0). An unknown id, or no Tenet database yet, is exit 1; so is a
  violation that is not open or fixed, or one of a rule in shadow mode, with the reason. An id that is not a number or
  another reason word is exit 2. It does not create the database.
- `tenet rule mode <rule-id> <off|shadow|warn|block>` sets a rule's mode in `.tenet/rules/<rule-id>.yml` (only `mode`
  changes; `approved_by` and `approved_at` stay), clears the rule's local demotion (with a note), rebuilds the rules
  index and updates the AGENTS.md block (with a note to run `tenet init` when AGENTS.md has no block). It runs no rule
  test and no ast-grep. It prints `tenet: <id> mode set to <mode>.`, or `tenet: <id> is already <mode>.` and writes
  nothing, with a note when a local demotion still lowers the rule (`a local demotion to <mode> still applies; clear it
  in tenet review`). A database or AGENTS.md step that fails after the rule file was written is a note, so `off` always works.
  Exit 1 for an unknown rule id or a rule file that cannot be written; exit 2 for an id that is not a rule id, a mode
  word that is not one of the four, a rule file or rules folder that does not load, or an invalid repo config.
- `tenet check [--changed | --staged | --all] [--files <path>…] [--format text|json|github] [--ci]` runs the approved
  rules. `--changed` (the default) checks the lines changed against `HEAD` and every untracked, non-ignored file;
  `--staged` checks what the next commit would hold: a staged file with unstaged changes, or whose working-tree copy is
  missing or not a plain file, is checked from the index, and is skipped with the notice `could not check <file>: its
  staged content is over 1 MiB` when its staged content is over 1 MiB;
  `--all` checks every line of every tracked and untracked file and reports unused `tenet-ignore` comments. `--files`
  narrows the check to the given files (relative to the current folder; a path outside the repository, with `..` or
  through a link is exit 2). `--ci` checks the last commit (`HEAD^1..HEAD`; a root commit is wholly checked, a shallow
  clone exits 3 asking for `fetch-depth: 2`; untracked files are not checked; `--ci --staged` is exit 2), ignores local
  demotions and marks, refuses a committed or linked
  `.tenet/tenet.db` (exit 3) and also runs the rule tests. `text` prints the failure message on stdout and notices on
  stderr, nothing when nothing is broken; `json` prints a version 1 report (`violations`, `unused_suppressions`,
  `notices`, `rule_tests`); `github` prints GitHub Actions annotations with repository text escaped. Exit codes, the
  highest that applies: 3 when the check could not run (git, ast-grep or database failure), 2 for a usage or config
  error (also a rule file that does not load; the other rules are still checked), 1 for a block-mode violation or a
  failing rule test, else 0. After a check without `--ci`, rule health is evaluated for the rules that ran, and a local
  demotion is announced on stderr (`tenet: rule <id> demoted locally to <mode> …`); it never changes the exit code.
- A GitHub Action, `action.yml` at the repository root, runs `tenet check --changed --ci --format github` on the last
  commit. Its input `version` names the release to download; the archive runs only when its SHA-256 matches the
  release's checksum file. The input `tenet-path` runs a locally built archive instead, for Tenet's own tests. It needs
  `fetch-depth: 2` on `actions/checkout` and stops with a clear message without it, and it needs only
  `permissions: contents: read`. Any failure to get, check or start Tenet fails the job. No release exists yet, so
  `version` cannot be used until the first one (see README, "Use in GitHub Actions").
- `tenet init` now ends by offering to import the repository's existing Claude Code history, so `tenet learn` can
  propose rules on the first day. When standard input and output are both terminals it asks `Import this repository's
  existing Claude Code history now (no network)? [y/N]` (default No) and on `y` runs `tenet sync --history` in-process,
  printing sync's messages; otherwise it prints the `tenet sync --history` command. A failed or interrupted (Ctrl-C)
  import prints `tenet: history import failed: <reason>; run tenet sync --history later` on stderr and does not change
  init's exit code. When the user config names an LLM provider other than `none`, it then prints the `tenet learn`
  command; init itself never calls an LLM or opens a network connection. The offer is made on every run, but not when
  init itself failed (exit 1 or 2). Ctrl-C while the question waits counts as No. An import that fails on a damaged or
  non-SQLite `.tenet/tenet.db` is reported the same way instead of as an internal error.

- `tenet hook claude-code post-tool-use` checks the edited file against the approved rules (warn and block) before it
  captures: only the lines the edit wrote (the `+` lines of Claude Code's patch; a created file wholly), with the
  bundled ast-grep and no LLM. A violation is recorded with the source `hook` and the session's model, and its message
  goes to the model on stderr with exit 2, without the `False alarm? tenet wrong` line. A `tenet-ignore` comment the
  same edit wrote is not honoured. Notices (such as a suppression with no reason) are logged, never shown to the model.
  A patch the hook cannot read runs no check and fails open (exit 1). Capture still runs after the check when at least
  300 ms of the hook's time remain and the result is not a block; after a block violation it is skipped, so a slow
  database cannot lose the block, and the session's next hook reads the skipped transcript lines.
- `tenet hook git pre-commit` checks the staged lines of the staged files a rule matches, records violations with the
  source `pre-commit` and the model of the AI edit that wrote the line (`unknown` when none matches or the database
  cannot say), prints the message on stderr, and stops the commit (exit 1) on a block violation. When Claude Code runs
  the commit (`CLAUDECODE=1`) the message leaves out the `tenet wrong` line, the `tenet: …` notes are logged instead of
  printed, and `TENET_BYPASS` is not honoured. Rule files that do not load and
  suppression notices are printed as `tenet: …` lines. It checks what `tenet check --staged` checks: a staged file that
  also has unstaged changes is checked from its staged content, which is what the commit holds.
- After the check, both hooks evaluate rule health for the rules the check ran, when at least 200 ms of the hook's time
  remain and the result is not a block (a blocked commit, or a block violation in post-tool-use, skips it until the next
  check, so the block is never lost to a slow database). Pre-commit announces a local demotion (`tenet: rule <id>
  demoted locally to <mode> …`) after its other lines; post-tool-use, and pre-commit run by an agent, only log it.
- `TENET_BYPASS="<reason>" git commit` lets a commit with block violations go on: the block violations are recorded
  as `bypassed` with the reason (redacted, at most 500 characters), warn violations stay open, and the message ends
  with `tenet: commit allowed: TENET_BYPASS (<n> violation(s) recorded as bypassed)`. An empty reason is not honoured:
  `tenet: TENET_BYPASS needs a reason; not honoured`.
- The failure message shows a rule's fix: when the rule has a `check.fix`, each block holds the concrete replacement for
  that hit under the message, as `  Fix: <code>` (further lines indented by 7 spaces), redacted, escaped for the terminal
  (line feeds and tabs kept; a CRLF line end counts as one line feed), at most 5 lines and 300 characters, ending in `…`
  when cut.
- `tenet fix [--files <path>…] [--rule <id>] [--dry-run]` applies the fixes of rules whose effective mode is `warn` or
  `block` to the working tree, on the developer's command only (no hook and no CI run ever applies a fix). Without
  `--files` it fixes the hits on the lines `tenet check --changed` checks; with `--files`, the whole named files.
  `tenet-ignore` suppressions and hits marked with `tenet wrong` are honoured; `--rule` narrows to one rule. Each file is
  read once (at most 1 MiB, UTF-8; a byte order mark and CRLF line ends are kept), fixed in rule-id order in one pass
  (a later rule's fix that overlaps one already made is left out, with `tenet: fix: <file>: a fix of rule <id> overlaps
  another fix and was left out; run tenet fix again` on stderr), read again before writing (a file that changed meanwhile is left alone: `changed while fixing`) and replaced in one
  step; links and paths outside the repository are never written. It prints `fixed <file>: <n> change(s) (<rule ids>)`
  per file, then `tenet: fix: <f> file(s) changed.`, or `tenet: fix: nothing to fix.`; `--dry-run` prints a unified
  diff without context lines and writes nothing. Hits it finds are not stored. Exit 0 when done or nothing to fix, 1 when
  a file could not be fixed (the others are still written), 2 for a usage or config error (also an unknown `--rule` id or
  a rule file that does not load), 3 when it could not run.
- `tenet profiles [--model <name>] [--format text|json]` shows, per model, the breaks and fixes per rule over the last
  `rules.health_window_days` days. Text starts with `tenet: model profiles over the last <n> days.`, then one block per
  model: the model's name, then rows `  <rule-id>  breaks <b>  fixes <f>  last <yyyy-MM-dd>` in rule id order, with a
  blank line between blocks. A break is a distinct (model, rule, file, content) group of warn or block violations; a
  break is not counted for any model once any violation of the same rule, file and content is marked as a false alarm,
  whatever model that violation was attributed to; violations whose model is `unknown` are not counted as breaks. Rules whose file was
  deleted or no longer loads are still shown. `--model` names one model exactly; `--model unknown` and an empty name
  are refused (exit 2). With no data it prints `tenet: no profile data.` (or `tenet: no profile data for model <name>.`)
  and exits 0; no database yet is no data, and none is created. `--format json` prints JSON version 1:
  `{"version":1,"window_days":n,"models":[{"model","rules":[{"rule_id","breaks","fixes","last_seen"}]}]}`, with
  `last_seen` the full ISO 8601 UTC time and an empty `models` list when there is no data. Exit 2 for no `.tenet/`, an
  invalid repo config or a database that is refused (tracked by git, a link, nested or newer than Tenet); exit 1 for
  a busy database or another database failure.
- `tenet profiles --scorecard [--format text|json]` shows, per model, the breaks per 100 AI edits over the last
  `rules.health_window_days` days with an exact 95 % interval, for all rules and for each rule that loads now. It
  counts only AI edits captured live since Tenet first saw their session (not those read by `--history`) and only
  violations a hook recorded right after an AI edit (not those only pre-commit or `tenet check` saw), so its breaks can
  be fewer than those of plain `tenet profiles`. A rule in `off` or `shadow` mode has no row; its past breaks stay in
  the totals. Under a rule, only AI edits to files its globs match count, and only AI edits and breaks since its
  `approved_at`. A row with fewer than 50 AI edits says `not enough data`.
  Two models are compared only on AI edits that a `warn` or `block` rule covers since its approval, and only when
  both have at least 50 of them: it says fewer breaks were recorded for one than for the other only when the intervals
  do not overlap, otherwise the difference is not clear, and it names what can distort this. Models are
  never ranked overall. `--format json` prints JSON version 1: `{"version":1,"window_days":n,"models":[<row>],"rules":[{"rule_id","models":[<row>]}],
  "comparisons":[{"first","second","result"}]}`, where a row is `{"model","edits","breaks","enough_data","rate",
  "interval_low","interval_high"}` and `result` is `first_has_fewer_recorded_breaks` or `not_clear`.
  A rule file that does not load is a notice on stderr. `--model` with `--scorecard` is refused (exit 2); the other exit codes are those of
  `tenet profiles`. No data prints `tenet: no scorecard data.`

### Changed

- The AGENTS.md block Tenet writes gains the line `Do not add tenet-ignore comments; ask the developer.` after the
  `tenet:` sentence; `tenet init` and every rule change rewrite the block with it.
- `tenet init` and `tenet uninstall` leave AGENTS.md unchanged, and report it (exit 1), when either Tenet marker
  starts more than one line (the message names the lines): Tenet cannot tell which block is its own. Fix the markers
  by hand. Before, the first begin and end markers were used and a second block was left in place. The same holds for
  an AGENTS.md with a carriage return not followed by a line feed, behind which a block could be missed.
- The begin marker is recognised only as `<!-- tenet:begin` followed by a space or `-->`; a line such as
  `<!-- tenet:beginners -->` is now left alone as your own text.
- A rule id may not be made only of digits (such as `2024`), because `tenet backtest` reads such an argument as a
  candidate id; `2024-2` and `v2` are still ids. A rule file `2024.yml` is now reported and not loaded, such a rule is
  not saved, `tenet rule test 2024` exits 2, and a pack name or `learned_from` `source_rule` of only digits is refused
  (the messages say "not only digits").
- **Breaking:** a `.tenet/config.yml` or user config that uses a YAML anchor (`&name`) or alias (`*name`) is now a
  config error (exit 2) that gives the line and column. Write the value out in each place instead; a value that starts
  with `&` or `*` is still allowed in quotes. A `.tenet/installed.yml` with an anchor or alias, which Tenet never
  writes, is reported as not Tenet's record.

### Fixed

- A git hook script the project commits (a `core.hooksPath` folder or `.husky`) and checks out again with CRLF line
  ends: `tenet doctor` now finds Tenet's line in it (it reported the line as misplaced) and `tenet uninstall` removes
  the line with its CRLF and exits 0 (it kept the line and exited 1). A Tenet-marked line that differs in any other
  way is still reported and kept.
- The user config now requires `llm.base_url` for `provider: azure-openai`, as it already did for
  `openai-compatible`: Azure OpenAI is reached through its v1 endpoint, so `base_url` names it, and the models are
  deployment names. A user config with `azure-openai` and no `base_url` is a config error: set `base_url` to your
  resource's v1 endpoint, for example `https://<resource>.openai.azure.com/openai/v1/`. The user config that
  `tenet init` writes says so in its comment for `base_url`.
- A published `tenet` needs its native SQLite library (`e_sqlite3.dll` on Windows, `libe_sqlite3.so` on Linux,
  `libe_sqlite3.dylib` on macOS) beside the executable. When it is missing or cannot be loaded, Tenet now says so and
  names the library, instead of `internal error (TypeInitializationException)`: a hook still fails open with that
  warning, `tenet doctor` reports a failed `database` check with a reinstall hint (and still prints every other check,
  exit 1), and other verbs exit 3 with it.
- On Windows, a user config or a transcript that is a symbolic link was measured by the link's own length, 0, so its
  content was not read (the user config failed as invalid). Its length is now the length of the file the link points
  to. Links are followed and refused exactly where they were before. On Windows, a user config link whose target does
  not exist is now reported as missing (`tenet doctor` warns that there is no user config) instead of invalid, and a transcript link
  whose target does not exist is a missing transcript instead of a replaced, empty one (its read offset is kept).
- `tenet learn` cut an AI edit's text, and a correction's before and after, to their line and 4,000-character limits
  before it redacted them, so a secret that crossed the cut could lose the end its pattern needs and part of it could
  be sent to the LLM. The text is now redacted first and then cut, so such a secret is replaced whole.
- The first hook call in a new repository, which creates `.tenet/tenet.db`, could run out of its time budget on a slow
  disk (seen on Windows) and stop with "hook stopped: it did not finish within ...". The database's migrations now run
  in one transaction, so creating it writes to disk once instead of once per migration. If a migration fails, the
  database keeps the schema version it had before the upgrade, instead of the migrations before the failing one.

### Security

- YamlDotNet is updated to 18.1.2 (GHSA-r5w3-c3gf-w53h, high). Before, a small `.tenet/config.yml` with a YAML key
  that contains itself could crash a command such as `tenet check` with a stack overflow; now it is a config error.
- A `.tenet/config.yml` under 1 KB whose YAML aliases multiply each other could make `tenet check` run without end, and
  an alias to the whole file, there or in `.tenet/installed.yml`, ended in an internal error. Anchors and aliases are
  now refused before the file is loaded (see Changed).
- A `git.exe` (Windows) or executable `git` (Linux, macOS) committed at the root of a repository could run in place of
  git when a hook or verb started git, because the system looked in the current folder, the repository, before PATH.
  Tenet now looks for git only in the folders PATH lists (empty and relative entries are skipped; on Windows only
  `git.exe` counts) and starts it by its full path. When git is not found there, it is reported as not found, as before.
- `tenet review` and `tenet learn --rule` passed the value of `EDITOR` to the system as it was, so with a bare name such as `EDITOR=vim` a
  `vim.exe` (Windows) or executable `vim` (Linux, macOS) in the current folder, usually the repository, could run in
  place of the editor. Tenet now looks for a bare name only in the folders PATH lists (on Windows only `<name>.exe`
  counts, so an editor that is a `.cmd` file is not found by name) and starts it by its full path. A full path in
  `EDITOR` is started as given; a relative path such as `./vim` is refused. When the editor is not found, edit says so
  and changes nothing.
- LLM requests (from T2.5, used by `tenet learn` from T2.8) offer the model no tools, send only redacted text inside
  escaped `<data>` sections (tag look-alikes such as fullwidth `＜`, zero-width characters and Cyrillic or Greek
  letters are escaped too), take API keys only from environment variables, follow no redirect, read at most 1 MiB of
  a response, and honour `HTTPS_PROXY`, `NO_PROXY` and `SSL_CERT_FILE` (also in lower case; a bundle over 1 MiB is a
  config error; a certificate it trusts must be issued for server authentication). Only the proxy from these
  variables is used, never the operating system's.
- A user config with `provider: openai-compatible` and no `api_key_env` is now a config error: a gateway is never sent
  `OPENAI_API_KEY` by default. The user config `tenet init` writes says so in the comment for `api_key_env`.
- Size limits on everything Tenet reads from a repository or another tool (from T1.19). `tenet init`, `tenet uninstall`
  and `tenet doctor` report a file over its limit and leave it unchanged (AGENTS.md, CLAUDE.md, `.gitignore`,
  `.claude/settings.json`, git hook scripts, lefthook and pre-commit configs: 4 MiB; `.tenet/installed.yml`: 64 KiB);
  init and uninstall then exit 1, doctor reports a fail. git output over its limit counts as a failed git call.
- `tenet sync` and the hooks read a large transcript in batches of at most 64 MiB, continuing where the last batch
  stopped; a transcript line over 64 MiB is skipped with a warning; a transcript that reports a length of 0 is not
  opened (nothing new; a FIFO is never waited for), and one that cannot seek, or a folder, is treated as missing.
  A commit whose patch is over 64 MiB is still recorded, without a patch id.
- `tenet uninstall --purge` reads at most 32 entries from `.tenet` and from `.tenet/logs`; a folder with more is not
  purged, and uninstall says so and exits 1.
- A config file, or a file `tenet init`, `uninstall` or `doctor` reads, that reports a length of 0 is not opened and
  reads as empty, so a FIFO in its place is never waited for; `tenet init` may replace such a FIFO with a regular file.
- On Linux and macOS, a git filter driver whose name is not valid UTF-8 was not blocked, so git could run the
  repository's clean filter during a diff Tenet asked for. Tenet now lists every filter driver byte by byte
  (`git config -z --list`) and blanks or refuses it like any other. The listing may be at most 1 MiB; a larger one
  fails the git call, and a listing whose last entry is cut off is refused.
