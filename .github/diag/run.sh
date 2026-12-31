# TEMPORARY diagnostic (fix/macos-hook-start), second and last: what the test's own way of starting a process costs.
set -u
W=$RUNNER_TEMP/diag; mkdir -p "$W/empty" "$W/shim" "$W/harness"; T=$W/tenet/tenet; M=$W/marks/tenet
OPT="-c Release -r osx-arm64 --nologo -v q"
clang -O2 -o "$W/shim/shim" .github/diag/shim.c || exit 1
clang -O2 -o "$W/spawnbench" .github/diag/spawnbench.c || exit 1
dotnet publish src/Tenet.Cli $OPT -o "$W/tenet" || exit 1
printf '{"session_id":"8506cba0-dc2b-4887-9581-6f49ac931a35","transcript_path":"%s/t.jsonl","cwd":"%s","hook_event_name":"PostToolUse","tool_name":"Write"}' "$W/empty" "$W/empty" > "$W/payload"
printf 'shim||%s\nhook||%s\n' "$W/shim/shim hook claude-code post-tool-use" "$T hook claude-code post-tool-use" > "$W/variants"
load() { echo "load $(sysctl -n vm.loadavg)"; ps -Aro pcpu,comm 2>/dev/null | head -5; }
spawn() { (cd "$W/empty" && "$W/spawnbench" 20 "$W/payload" "$W/variants" | grep -v first); }
real() { TENET_HOOK_TEST_EXE=$2 SHIM_REAL=$T dotnet test tests/Tenet.Cli.Tests -c Release --no-build --filter "Category=Benchmark" --logger "console;verbosity=detailed" > "$W/out" 2>&1; echo "== $1"; grep -E "^ *benchmark: " "$W/out" | sort -u; grep -E "exit [0-9]+|Exception" "$W/out" | head -5; }
echo "### F: the whole Benchmark category, unmodified; 'shim' does nothing in the hook-start test and is tenet elsewhere"
load
for i in 1 2 3 4; do real tenet "$T"; spawn; load; real shim "$W/shim/shim"; spawn; load; done
echo "### G: the harness steps"
git apply .github/diag/marks.patch && dotnet publish src/Tenet.Cli $OPT -o "$W/marks" || exit 1
git checkout -- src; rm -f src/Tenet.Cli/DiagMarks.cs
cp .github/diag/harness/Program.cs global.json "$W/harness/"; cp .github/diag/harness/harness.csproj.txt "$W/harness/harness.csproj"
(cd "$W/harness" && dotnet build -c Release -o "$W/hb" --nologo -v q) || exit 1
load
for mb in 0 600 0 600; do echo "== $mb MB held by the harness"; dotnet "$W/hb/harness.dll" "$W/payload" "$W/empty" $mb "$W/shim/shim" "$M"; done
load
exit 0
