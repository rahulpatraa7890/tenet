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
  and `tenet-*.log` in `.tenet/logs/`; such a file that git tracks (or whose state git cannot report) is kept and
  reported, and nothing is purged when `.tenet` or `.tenet/logs` is a submodule or nested repository. Running it twice
  changes nothing the second time. Exit 0 when done, 1 when something was refused or kept for you to handle (reported
  on stderr), 2 for a usage error, 3 for an internal failure.
- Git is run with `core.attributesFile=/dev/null`; Tenet no longer creates a temporary empty attributes file.
- A command-line usage error (an unknown verb or option) exits 2.
- `tenet hook claude-code session-start|model-switch|post-tool-use|stop` and `tenet hook git pre-commit|post-commit`
  read the hook call and do no work yet. A hook never breaks the AI tool or blocks a commit by failing: an unreadable
  payload (including one over 64 MiB or with a `cwd` that is not a full path), an unknown event, an error, or a call
  that runs past Tenet's own budget ends with a one-line `tenet:` warning on stderr and exit 1 for Claude Code (a
  non-blocking error) or exit 0 for git. The budget counts from program start and the work stops about 200 ms before
  2 seconds, so the hook exits under 2 seconds on its own. An unknown tool, an empty `tenet hook` or `--help` exits 0
  with a one-line usage message.
