#!/usr/bin/env bash
# T0.7 spike: run the pinned ast-grep on the fixture the way Tenet will. Throw-away (PLAN.md Phase 0).
# Usage: spikes/AstGrepSpike/run.sh <path-to-ast-grep>
set -euo pipefail
ag="$1"
here="$(cd "$(dirname "$0")" && pwd)"
own="$(mktemp -d)"
printf 'ruleDirs: []\n' > "$own/sgconfig.yml"      # Tenet-owned config: the repository's sgconfig.yml is never read
cd "$here/fixture"
"$ag" scan --config "$own/sgconfig.yml" --inline-rules "$(cat "$here/rules.yml")" --json=stream src
