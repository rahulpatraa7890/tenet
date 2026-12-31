# TEMPORARY diagnostic (fix/macos-hook-start): where does the hook start spend its time on the macOS runner?
set -u
W=$RUNNER_TEMP/diag; mkdir -p "$W/empty" "$W/cfg"; T=$W/tenet/tenet; I=$W/inv/tenet; M=$W/marks/tenet
OPT="-c Release -r osx-arm64 --nologo -v q"
load() { echo "--- load: $(sysctl -n vm.loadavg)"; ps -Aro pcpu,time,comm | head -8; }
echo "### machine"; sw_vers; sysctl hw.ncpu hw.memsize machdep.cpu.brand_string kern.hv_vmm_present; csrutil status; spctl --status
clang -O2 -o "$W/spawnbench" .github/diag/spawnbench.c || exit 1
echo "### publish"
dotnet publish src/Tenet.Cli $OPT -o "$W/tenet" || exit 1
dotnet publish src/Tenet.Cli $OPT -p:InvariantGlobalization=true -o "$W/inv" || exit 1
git apply .github/diag/marks.patch && dotnet publish src/Tenet.Cli $OPT -o "$W/marks" || exit 1
git checkout -- src; rm -f src/Tenet.Cli/DiagMarks.cs
mkdir "$W/triv"; cp .github/diag/trivial/Program.cs "$W/triv/"; cp .github/diag/trivial/trivial.csproj.txt "$W/triv/trivial.csproj"; cp global.json "$W/triv/"
(cd "$W/triv" && dotnet publish $OPT -o "$W/t1" && rm -rf obj bin && dotnet publish $OPT -p:InvariantGlobalization=true -o "$W/t2") || exit 1
printf 'int main(void){return 0;}' > "$W/c.c"; clang -O2 "$W/c.c" -o "$W/ctrivial"
cp -R "$W/tenet" "$W/resigned"; codesign -s - --force "$W/resigned/tenet"; R=$W/resigned/tenet
echo "### binary"; ls -l "$W/tenet" "$W/t1"; otool -L "$T"; codesign -dv "$T" 2>&1; size -m "$T" | grep -E "^Segment|initializers|mod_init"
printf '{"session_id":"8506cba0-dc2b-4887-9581-6f49ac931a35","transcript_path":"%s/t.jsonl","cwd":"%s","hook_event_name":"PostToolUse","tool_name":"Write"}' "$W/empty" "$W/empty" > "$W/payload"
export XDG_CONFIG_HOME=$W/cfg
H="hook claude-code post-tool-use"
cat > "$W/variants" <<V
true||/usr/bin/true
c-trivial||$W/ctrivial
aot-trivial||$W/t1/trivial
aot-trivial-invariant||$W/t2/trivial
aot-trivial-task||$W/t1/trivial task
aot-trivial-console||$W/t1/trivial console
aot-trivial-icu||$W/t1/trivial icu
tenet-version||$T --version
hook-usage-only||$T hook
hook||$T $H
hook-invariant-build||$I $H
hook-invariant-env|DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1|$T $H
hook-no-concurrent-gc|DOTNET_gcConcurrent=0|$T $H
hook-gc-limit-128m|DOTNET_GCHeapHardLimit=0x8000000|$T $H
hook-resigned||$R $H
hook-marks||$M $H
V
bench() { (cd "$W/empty" && "$W/spawnbench" "$1" "$W/payload" "$W/variants"); }
hooktest() { echo "test harness, $1:"; TENET_HOOK_TEST_EXE=$2 dotnet test tests/Tenet.Cli.Tests -c Release --no-build --filter "FullyQualifiedName~HookStart_InAFolder" --logger "console;verbosity=detailed" 2>&1 | grep "benchmark: hook" | sort -u; }
echo "### A: right after the publishes"; load; bench 40; load
echo "### first run of a fresh copy, then the second"
for i in 1 2 3 4 5; do cp -R "$W/tenet" "$W/copy$i"; printf 'x||%s\n' "$W/copy$i/tenet $H" > "$W/v1"; (cd "$W/empty" && "$W/spawnbench" 3 "$W/payload" "$W/v1" | grep -v variant); done
echo "### B: the benchmark test itself, with other programs in place of tenet"
for i in 1 2 3; do hooktest true /usr/bin/true; hooktest aot-trivial "$W/t1/trivial"; hooktest tenet "$T"; hooktest tenet-invariant "$I"; done; load
echo "### C: after a build-server shutdown and 60 s of rest"
dotnet build-server shutdown > /dev/null 2>&1; pkill -f nodemode; sleep 60; load; bench 100; load
echo "### D: libraries loaded by the hook"
cd "$W/empty"
DYLD_PRINT_LIBRARIES=1 "$T" $H < "$W/payload" 2>&1 | grep -c dyld
DYLD_PRINT_LIBRARIES=1 "$T" $H < "$W/payload" 2>&1 | grep -iE "icu|sqlite|tenet|Security|Network|Foundation" | head -20
DYLD_PRINT_STATISTICS=1 "$T" $H < "$W/payload" 2>&1 | head -30
echo "### E: file system calls of one hook run"
sudo fs_usage -w -f filesys,exec tenet > "$W/fs" 2>&1 & sleep 3; "$T" $H < "$W/payload"; sleep 2; sudo pkill fs_usage; wc -l "$W/fs"; head -150 "$W/fs"
exit 0
