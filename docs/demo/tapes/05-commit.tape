# Scene 8: block at commit and in CI (docs/demo/STORYBOARD.md).
# Needs: T4.5 (tenet check), T4.6 (pre-commit checks), T4.9 (tenet rule mode). Do not record before.
# Start state: the rule from tapes/04-rule.tape in warn mode, a clean working tree, and the two prepared files of
# the demo repository: demo-files/refunds.bad.ts (calls the database client in the route) and
# demo-files/refunds.good.ts (calls the repository instead), see docs/demo/assets/README.md.
# Set RULE_ID in the hidden part to the approved rule's id.

Output artifacts/demo/05-commit.mp4
Source docs/demo/tapes/settings.tape
Require git
Require tenet

Hide
Type 'cd "$TENET_DEMO_REPO" && RULE_ID=db-via-repository && clear'
Enter
Sleep 500ms
Show

Type 'tenet rule mode "$RULE_ID" block'
Enter
Sleep 3s

Hide
Type "cp demo-files/refunds.bad.ts src/routes/refunds.ts && git add src/routes/refunds.ts && clear"
Enter
Sleep 500ms
Show

Type "git diff --staged"
Enter
Sleep 4s

Type 'git commit -m "Add refunds route"'
Enter
Sleep 5s

Type "tenet check --changed --ci --format github"
Enter
Sleep 5s

Hide
Type "cp demo-files/refunds.good.ts src/routes/refunds.ts && git add src/routes/refunds.ts && clear"
Enter
Sleep 500ms
Show

Type 'git commit -m "Add refunds route"'
Enter
Sleep 4s
