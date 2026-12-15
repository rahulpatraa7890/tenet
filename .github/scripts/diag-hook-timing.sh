#!/bin/bash
# TEMPORARY CI diagnostic (fix/hook-timeout-windows): times hook calls of the published exe in fresh repositories.
exe="$1"; rounds="$2"
for i in $(seq 1 "$rounds"); do
  base=$(mktemp -d); repo="$base/repo"; mkdir -p "$repo/.tenet" "$base/claude/projects/repo"
  git -C "$repo" init -q; printf 'version: 1\nlearning:\n  auto: false\n' > "$repo/.tenet/config.yml"
  echo "# demo" > "$repo/README.md"; git -C "$repo" add README.md; git -C "$repo" -c user.name=t -c user.email=t@t commit -qm first
  sid=8506cba0-dc2b-4887-9581-6f49ac931a35; tr="$base/claude/projects/repo/$sid.jsonl"
  wr=$(cygpath -w "$repo" | sed 's/\\/\\\\/g'); wt=$(cygpath -w "$tr" | sed 's/\\/\\\\/g')
  echo '{"type":"user","message":{"role":"user","content":"hi"},"timestamp":"2026-01-01T00:00:01Z"}' > "$tr"
  payload='{"session_id":"'$sid'","transcript_path":"'$wt'","cwd":"'$wr'","hook_event_name":"PostToolUse","tool_name":"Edit"}'
  for call in 1 2; do
    s=$(date +%s%N); out=$(cd "$repo" && echo "$payload" | "$exe" hook claude-code post-tool-use 2>&1); rc=$?
    echo "round $i call $call: rc=$rc wall=$(( ($(date +%s%N)-s)/1000000 )) ms $out"
  done
  rm -rf "$base"
done
