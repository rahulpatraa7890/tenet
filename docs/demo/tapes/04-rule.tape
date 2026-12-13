# Scene 6: the rule is a file (docs/demo/STORYBOARD.md). Needs: an approved rule (T3.9); T3.3 and T3.10 (merged).
# Start state: the rule approved in tapes/03-review.tape. Set RULE_ID below, in the hidden part, to the id of
# that rule (the file name in .tenet/rules/ without .yml) before recording.

Output artifacts/demo/04-rule.mp4
Source docs/demo/tapes/settings.tape
Require tenet

Hide
Type 'cd "$TENET_DEMO_REPO" && RULE_ID=db-via-repository && clear'
Enter
Sleep 500ms
Show

Type 'cat ".tenet/rules/$RULE_ID.yml"'
Enter
Sleep 6s

Type "tenet rule test"
Enter
Sleep 4s

Type "sed -n '/tenet:begin/,/tenet:end/p' AGENTS.md"
Enter
Sleep 5s
