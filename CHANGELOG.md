# Changelog

All notable changes to Tenet that a user can see are listed here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and Tenet uses
[semantic versioning](https://semver.org/spec/v2.0.0.html). Before version 1.0, a minor version may contain a
breaking change; a patch version never does.

Each version lists its changes under Added, Changed, Deprecated, Removed, Fixed and Security.

## Unreleased

### Added

- `tenet --version` prints the version, `0.1.0`.
- `tenet hook claude-code session-start|model-switch|post-tool-use|stop` and `tenet hook git pre-commit|post-commit`
  read the hook call and do no work yet. A hook never breaks the AI tool or blocks a commit by failing: an unreadable
  payload (including one over 64 MiB or with a `cwd` that is not a full path), an unknown event, an error, or a call
  that runs past Tenet's own budget ends with a one-line `tenet:` warning on stderr and exit 1 for Claude Code (a
  non-blocking error) or exit 0 for git. The budget counts from program start and the work stops about 200 ms before
  2 seconds, so the hook exits under 2 seconds on its own. An unknown tool, an empty `tenet hook` or `--help` exits 0
  with a one-line usage message.
- The hooks now capture, in a git repository that has a `.tenet/` folder (any other folder is left alone):
  `session-start` registers the session and its model and syncs the repository; `post-tool-use` reads the
  transcript's new lines (redacted before storage); `model-switch` stores the new model; `stop` reads the rest and
  marks the session ended (a later call of the same session marks it active again); `git post-commit` records the
  commit. The session's model is taken from the model-switch or session-start payload, else the newest model in the
  transcript, else the one stored, else `unknown`. `checks.timeout_ms` lowers the hook budget. A locked database, an
  invalid `.tenet/config.yml` or a link at `.tenet/` or the database fails the hook open with a one-line warning.
  Git calls use an empty attributes file Tenet keeps at `.tenet/empty-attributes`.
- `tenet sync` reads the unread transcript lines of every recorded session and the commits made since the last one
  recorded (at most 500, newest back to the first recorded one; only HEAD when none is recorded yet), and prints how
  many it stored. Exit 0 on success, 1 when it could not be done (a locked database, a git error), 2 outside a Tenet
  repository or on a config error. `--history` is not available yet.
