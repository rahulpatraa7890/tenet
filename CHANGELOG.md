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
  entries for Tenet's local files, the AGENTS.md block (no rules yet), the `@AGENTS.md` line in CLAUDE.md, the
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
  tracks it, also under an 8.3 short name on Windows, or that short name cannot be read; it is a link, or `.tenet` is a submodule or nested repository), 3 on an internal failure. `--history` is
  not available yet.
