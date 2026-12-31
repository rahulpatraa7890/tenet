# First step of the GitHub Action (action.yml, SPEC.md §7.23): stops when the clone does not hold the commit before
# HEAD, which `tenet check --ci` compares with. It never fetches; the network belongs to actions/checkout.
set -euo pipefail

fail() {
  echo "::error title=tenet::$1"
  exit 3
}

shallow=$(git rev-parse --is-shallow-repository) ||
  fail "this folder is not a git repository git can read; run actions/checkout first"
if [ "$shallow" != false ] && ! git rev-parse --verify --quiet 'HEAD^1^{commit}' > /dev/null; then
  fail "CI checkout is shallow; fetch at least 2 commits (fetch-depth: 2)"
fi
