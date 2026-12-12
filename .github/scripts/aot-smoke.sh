# Smoke test of a published tenet: it must really open its database, not only print its version.
# Usage: sh .github/scripts/aot-smoke.sh <publish folder>
# POSIX sh, so it runs the same in bash on the runners and in the Alpine container's sh.
set -eu

publish=$(cd "$1" && pwd)
exe=tenet
if [ -f "$publish/tenet.exe" ]; then
  exe=tenet.exe
fi

work=$(mktemp -d)
trap 'cd / && rm -rf "$work"' EXIT

fail() {
  echo "aot-smoke: $*" >&2
  exit 1
}

# Native form of the working folder: Git Bash on Windows gives /tmp/..., which tenet does not accept as a hook cwd.
native_pwd() {
  pwd -W 2>/dev/null || pwd
}

# A fresh git repository with `tenet init`, then a Claude Code SessionStart hook with a minimal payload on stdin.
# Prints the hook's exit code; its stderr goes to hook.err in the repository.
run_session_start() {
  tenet_path=$1
  repo=$2
  mkdir -p "$repo"
  cd "$repo"
  git init -q
  "$tenet_path" init > /dev/null
  here=$(native_pwd)
  payload=$(printf '{"session_id":"0123456789abcdef0123456789abcdef","transcript_path":"%s/none.jsonl","cwd":"%s","hook_event_name":"SessionStart","source":"startup"}' "$here" "$here")
  status=0
  printf '%s' "$payload" | "$tenet_path" hook claude-code session-start 2> hook.err || status=$?
  echo "$status"
}

# 1. The publish folder as it is: the hook stores the session, so .tenet/tenet.db exists, and doctor opens it.
"$publish/$exe" --version
status=$(run_session_start "$publish/$exe" "$work/repo")
cd "$work/repo"
cat hook.err >&2
[ "$status" = 0 ] || fail "session-start hook exited $status from the publish folder"
[ -f .tenet/tenet.db ] || fail ".tenet/tenet.db was not created"
"$publish/$exe" doctor
"$publish/$exe" doctor | grep -q '^ok   database:' || fail "doctor did not open the database"

# 1b. The ast-grep copied beside tenet really runs from the publish folder (DECISIONS P3-3 d): one rule and its test
# file pass `tenet rule test` (exit 3 would mean ast-grep is missing or cannot start, for example without its execute bit).
mkdir -p "$work/rules-repo/.tenet/rules/tests"
cd "$work/rules-repo"
git init -q
printf '%s\n' 'id: no-db' 'summary: No direct database calls.' 'rationale: Keeps queries in one place.' 'mode: warn' \
  'learned_from:' '  - kind: words' '    by: smoke' 'backtest:' '  past_catches: 0' '  current_hits: 0' \
  'approved_by: smoke' 'approved_at: 2026-12-11' 'check:' '  engine: ast-grep' '  language: typescript' \
  '  files: ["src/**/*.ts"]' '  rule:' '    pattern: db.$METHOD($$$)' 'message: Use the repository.' > .tenet/rules/no-db.yml
printf '%s\n' 'id: no-db' 'valid: ["orders.list();"]' 'invalid: ["db.query(1);"]' > .tenet/rules/tests/no-db.test.yml
status=0
"$publish/$exe" rule test || status=$?
[ "$status" = 0 ] || fail "tenet rule test exited $status from the publish folder"

# 2. The executable alone, without the native SQLite library beside it (SPEC.md §2, §4.2, §7.14). The hook still fails
# open (Claude Code: exit 1) with a warning naming the library. Doctor, run where a database exists, reports a failed
# database check naming the library, still prints the other checks, and exits 1.
mkdir "$work/alone"
cp "$publish/$exe" "$work/alone/$exe"
status=$(run_session_start "$work/alone/$exe" "$work/alone-repo")
cd "$work/alone-repo"
cat hook.err >&2
[ "$status" = 1 ] || fail "session-start hook without e_sqlite3 exited $status, not 1 (fail open)"
grep -q '^tenet: hook stopped: the native SQLite library e_sqlite3 could not be loaded' hook.err \
  || fail "the hook warning without e_sqlite3 does not name the library"

cd "$work/repo"
status=0
"$work/alone/$exe" doctor > doctor.out 2>&1 || status=$?
cat doctor.out
[ "$status" = 1 ] || fail "doctor without e_sqlite3 exited $status, not 1"
grep -q '^fail database: .*e_sqlite3' doctor.out || fail "doctor without e_sqlite3 has no failed database check naming it"
grep -q '^ok   git:' doctor.out || fail "doctor without e_sqlite3 did not print its other checks"

echo "aot-smoke: ok"
