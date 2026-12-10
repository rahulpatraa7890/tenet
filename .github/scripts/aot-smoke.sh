# Smoke test of a published tenet: it must really open its database, not only print its version.
# Usage: sh .github/scripts/aot-smoke.sh <publish folder>
# POSIX sh, so it runs the same in bash on the runners and in the Alpine container's sh.
set -eu

publish=$(cd "$1" && pwd)
exe=tenet
if [ -f "$publish/tenet.exe" ]; then
  exe=tenet.exe
fi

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

work=$(mktemp -d)

# 1. The publish folder as it is: the hook stores the session, so .tenet/tenet.db exists, and doctor opens it.
"$publish/$exe" --version
status=$(run_session_start "$publish/$exe" "$work/repo")
cd "$work/repo"
cat hook.err >&2
[ "$status" = 0 ] || fail "session-start hook exited $status from the publish folder"
[ -f .tenet/tenet.db ] || fail ".tenet/tenet.db was not created"
"$publish/$exe" doctor
"$publish/$exe" doctor | grep -q '^ok   database:' || fail "doctor did not open the database"

# 2. The executable alone, without the native SQLite library beside it (SPEC.md §4.2): the hook still fails open
# (Claude Code: exit 1) and its warning names the missing library.
mkdir "$work/alone"
cp "$publish/$exe" "$work/alone/$exe"
status=$(run_session_start "$work/alone/$exe" "$work/alone-repo")
cd "$work/alone-repo"
cat hook.err >&2
[ "$status" = 1 ] || fail "session-start hook without e_sqlite3 exited $status, not 1 (fail open)"
grep -q 'e_sqlite3' hook.err || fail "the warning without e_sqlite3 does not name the library"

echo "aot-smoke: ok"
